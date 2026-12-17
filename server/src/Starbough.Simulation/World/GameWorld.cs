using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.Physics;

namespace Starbough.Simulation.World;

/// <summary>
/// The authoritative world: frame tree, one physics space per walkable frame, and the entities in them.
/// Single-threaded: call everything from the simulation tick.
/// </summary>
public sealed class GameWorld : IDisposable
{
    private readonly Dictionary<string, FrameSpace> _spaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entity> _entities = new(StringComparer.Ordinal);
    private readonly Queue<Crate> _crates = new();
    private int _nextCrate;

    public GameWorld(SystemDefinition system, Func<string, ModelLayout> loadModel, CharacterSettings? settings = null)
    {
        System = system;
        Settings = settings ?? new CharacterSettings();
        foreach (var (id, entry) in system.Entries)
        {
            if (!entry.Walkable)
            {
                continue;
            }

            var layout = entry.Model is null ? ModelLayout.Empty : loadModel(entry.Model);
            _spaces[id] = new FrameSpace(system.Frames[id], layout, new FramePhysicsSpace(layout.Colliders));
        }

        var spawn = system.Spawn ?? throw new InvalidDataException("System has no spawn");
        if (!_spaces.TryGetValue(spawn.Frame, out var spawnSpace))
        {
            throw new InvalidDataException($"Spawn frame '{spawn.Frame}' is not walkable");
        }

        SpawnFrame = spawnSpace.Frame;
        SpawnPoint = spawnSpace.Layout.FindMarker(spawn.Marker) ?? throw new InvalidDataException($"No marker '{spawn.Marker}' in spawn frame");
    }

    public SystemDefinition System { get; }
    public CharacterSettings Settings { get; }
    public ReferenceFrame SpawnFrame { get; }
    public Marker SpawnPoint { get; }
    public double Time { get; private set; }
    public int MaxCrates { get; init; } = 40;
    public IEnumerable<Entity> Entities => _entities.Values;

    /// <summary>Adds a player at the spawn point, or with its body centre at <paramref name="centre"/> in the spawn frame.</summary>
    public Player AddPlayer(string id, Vector3d? centre = null)
    {
        var space = _spaces[SpawnFrame.Id];
        var up = SpawnPoint.Up;
        if (centre is { } at)
        {
            var weight = GravityField.For(System.Frames, SpawnFrame, Time).Evaluate(at, Vector3d.Zero).Static;
            up = weight.Length > 1e-6 ? -weight.Normalized() : up;
        }

        centre ??= SpawnPoint.Position + up * (Settings.Height / 2 + 0.02);
        var body = space.Physics.AddCharacter(centre.Value, Quaterniond.FromTo(Vector3d.UnitY, up), Settings.Radius, Settings.SegmentLength, Settings.Mass);
        var player = new Player(id, SpawnFrame, body, up) { Input = CharacterInput.None with { View = SpawnPoint.Forward } };
        _entities.Add(id, player);
        return player;
    }

    public bool Remove(string id)
    {
        if (!_entities.Remove(id, out var entity))
        {
            return false;
        }

        _spaces[entity.Frame.Id].Physics.Remove(entity.Body);
        return true;
    }

    public void SetInput(string playerId, CharacterInput input)
    {
        if (_entities.TryGetValue(playerId, out var e) && e is Player p)
        {
            p.Input = p.Input.MergeNewer(input);
        }
    }

    public void Step(double dt)
    {
        foreach (var space in _spaces.Values)
        {
            space.Field = GravityField.For(System.Frames, space.Frame, Time);
            space.Physics.Gravity = space.Field;
        }

        foreach (var player in _entities.Values.OfType<Player>().ToList())
        {
            UpdatePlayer(player, _spaces[player.Frame.Id], dt);
        }

        foreach (var space in _spaces.Values)
        {
            space.Physics.Step(dt);
        }

        Time += dt;

        foreach (var player in _entities.Values.OfType<Player>())
        {
            var space = _spaces[player.Frame.Id];
            var (p, v, _) = space.Physics.GetState(player.Body);
            player.Felt = space.Field!.Evaluate(p, v);
        }
    }

    public IReadOnlyList<EntityState> Snapshot()
    {
        var states = new List<EntityState>(_entities.Count);
        foreach (var e in _entities.Values)
        {
            var (p, v, q) = _spaces[e.Frame.Id].Physics.GetState(e.Body);
            states.Add(new EntityState(e.Id, e.Kind, e.Frame.Id, p, v, q,
                e is Player pl ? new PlayerView(pl.Up, pl.Mode, pl.Grounded, pl.Interaction, pl.Felt) : null,
                e is Crate c ? new CrateView(c.Size, c.Plumb) : null));
        }

        return states;
    }

    private void UpdatePlayer(Player player, FrameSpace space, double dt)
    {
        var s = Settings;
        var physics = space.Physics;
        var input = player.Input;
        player.Input = input.WithoutActions();

        var (position, velocity, _) = physics.GetState(player.Body);
        var felt = space.Field!.Evaluate(position, velocity);
        var weight = felt.Static;

        var view = input.View == Vector3d.Zero ? SpawnPoint.Forward : input.View.Normalized();

        // Up follows the local gravity, turning smoothly. Floating, there is no "down" worth the name:
        // up is wherever the player has rolled the camera to.
        if (player.Mode == CharacterMode.Floating && CharacterMotor.CameraUp(view, input.ViewUp) is { } cameraUp)
        {
            player.Up = cameraUp;
        }
        else if (weight.Length > 0.05)
        {
            player.Up = CharacterMotor.SteerUp(player.Up, -weight, s.UpTurnRate * dt);
        }

        var up = player.Up;
        physics.SetOrientation(player.Body, Quaterniond.FromTo(Vector3d.UnitY, up));

        var footReach = s.Height / 2 + 0.08;
        var hit = physics.RayCast(position, -up, footReach + 0.5, player.Body);
        player.Grounded = hit is { } h && h.Distance <= footReach && Vector3d.Dot(h.Normal, up) > 0.6;

        var ladder = space.Layout.Ladders.Select(l => (OrientedBox?)l).FirstOrDefault(l => l!.Value.Contains(position));
        var canGrab = ladder is { } l && CharacterMotor.FacesLadder(position + up * s.EyeOffset, view, up, l);
        if (input.Interact && player.Mode != CharacterMode.Climbing && canGrab)
        {
            player.Mode = CharacterMode.Climbing;
            player.Ladder = ladder;
            input = input with { Interact = false };
        }

        var pushOff = Vector3d.Zero;
        if (player.Mode == CharacterMode.Climbing && (ladder is null || input.Jump || input.Interact))
        {
            // Climbed off an end or let go: step off the ladder the way you are looking.
            player.Mode = CharacterMode.Walking;
            pushOff = CharacterMotor.Horizontal(view, up).Normalized() * 2 + up * 0.5;
        }

        Vector3d newVelocity;
        if (player.Mode == CharacterMode.Climbing)
        {
            physics.SetGravityMode(player.Body, GravityMode.None);
            var rail = player.Ladder!.Value;
            var climb = Math.Clamp(input.Forward + input.Up, -1, 1);
            var offset = position - rail.Centre;
            var lateral = offset - rail.AxisY * Vector3d.Dot(offset, rail.AxisY);
            newVelocity = rail.AxisY * (climb * s.ClimbSpeed) - lateral * 2; // held to the ladder's centreline
        }
        else
        {
            physics.SetGravityMode(player.Body, GravityMode.Full);
            player.Ladder = null;
            player.Mode = !player.Grounded && weight.Length < s.FloatThreshold ? CharacterMode.Floating : CharacterMode.Walking;
            var rcs = CharacterMotor.Rcs(input, view, up, player.Mode == CharacterMode.Floating, s) * dt;
            if (player.Mode == CharacterMode.Floating)
            {
                newVelocity = velocity + pushOff + rcs;
            }
            else
            {
                var wish = CharacterMotor.WishDirection(view, up, input.Forward, input.Right);
                newVelocity = CharacterMotor.Walk(velocity + pushOff, up, wish, player.Grounded, dt, s);
                if (input.Jump && player.Grounded)
                {
                    newVelocity += up * s.JumpSpeed;
                }

                newVelocity += rcs;
            }
        }

        physics.SetVelocity(player.Body, newVelocity);
        player.Interaction = player.Mode == CharacterMode.Climbing ? "Let go of ladder" : canGrab ? "Climb ladder" : null;

        if (input.Drop)
        {
            DropCrate(player, space, position + up * s.EyeOffset + view * 0.6, velocity);
        }
    }

    private void DropCrate(Player player, FrameSpace space, Vector3d at, Vector3d velocity)
    {
        const double size = 0.2;
        var down = space.Field!.Evaluate(at, Vector3d.Zero).Static;
        Vector3d? plumb = null;
        if (down.Length > 1e-6 && space.Physics.RayCast(at, down, 200, player.Body) is { } hit)
        {
            plumb = at + down.Normalized() * hit.Distance;
        }

        var body = space.Physics.AddBox(at, Quaterniond.FromTo(Vector3d.UnitY, player.Up), velocity, new Vector3d(size, size, size), 2);
        var crate = new Crate($"crate-{_nextCrate++}", space.Frame, body, new Vector3d(size, size, size), plumb);
        _entities.Add(crate.Id, crate);
        _crates.Enqueue(crate);
        while (_crates.Count > MaxCrates)
        {
            Remove(_crates.Dequeue().Id);
        }
    }

    public void Dispose()
    {
        foreach (var space in _spaces.Values)
        {
            space.Physics.Dispose();
        }
    }

    private sealed class FrameSpace(ReferenceFrame frame, ModelLayout layout, FramePhysicsSpace physics)
    {
        public ReferenceFrame Frame { get; } = frame;
        public ModelLayout Layout { get; } = layout;
        public FramePhysicsSpace Physics { get; } = physics;
        public GravityField? Field { get; set; }
    }
}
