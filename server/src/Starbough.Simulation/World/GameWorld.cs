using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.Physics;

namespace Starbough.Simulation.World;

/// <summary>
/// The authoritative world: frame tree, one physics space per walkable frame, and the entities in them.
/// Entities that leave a frame's bounds are reparented (see <see cref="FrameMembership"/>), their state
/// converted exactly. Single-threaded: call everything from the simulation tick.
/// </summary>
public sealed class GameWorld : IDisposable
{
    private const double CargoCrateSize = 0.6, CargoCrateMass = 20, DroppedCrateSize = 0.2, DroppedCrateMass = 2;

    private readonly Dictionary<string, FrameSpace> _spaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entity> _entities = new(StringComparer.Ordinal);
    private readonly Queue<Crate> _crates = new();
    private readonly Random _random;
    private int _nextCrate;

    /// <param name="startTime">Simulation time to start at (frames on rails are sampled at it).</param>
    /// <param name="seed">Seed for the world's chance (which way up on a ladder in zero g); null for a random one.</param>
    public GameWorld(SystemDefinition system, Func<string, ModelLayout> loadModel, CharacterSettings? settings = null, double startTime = 0, int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
        System = system;
        Settings = settings ?? new CharacterSettings();
        Time = startTime;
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

        foreach (var space in _spaces.Values)
        {
            foreach (var marker in space.Layout.Markers.Where(m => m.Name.StartsWith(ModelLayout.CrateMarkerPrefix, StringComparison.Ordinal)))
            {
                var size = new Vector3d(CargoCrateSize, CargoCrateSize, CargoCrateSize);
                var body = space.Physics.AddBox(marker.Position, marker.Orientation, Vector3d.Zero, size, CargoCrateMass);
                var crate = new Crate($"{space.Frame.Id}-{marker.Name}", space.Frame, body, size, CargoCrateMass, null);
                _entities.Add(crate.Id, crate);
            }
        }
    }

    public SystemDefinition System { get; }
    public CharacterSettings Settings { get; }
    public ReferenceFrame SpawnFrame { get; }
    public Marker SpawnPoint { get; }
    public double Time { get; private set; }
    public int MaxCrates { get; init; } = 40;
    public IEnumerable<Entity> Entities => _entities.Values;

    /// <summary>
    /// Adds a player at the spawn point, or with its body centre at <paramref name="centre"/> in
    /// <paramref name="frame"/> (default: the spawn frame), standing up against the local gravity.
    /// </summary>
    public Player AddPlayer(string id, Vector3d? centre = null, string? frame = null)
    {
        var space = frame is null ? _spaces[SpawnFrame.Id] : _spaces.TryGetValue(frame, out var s) ? s : throw new ArgumentException($"Frame '{frame}' is not walkable", nameof(frame));
        var up = SpawnPoint.Up;
        if (centre is { } at)
        {
            var weight = GravityField.For(System.Frames, space.Frame, Time).Evaluate(at, Vector3d.Zero).Static;
            up = weight.Length > 1e-6 ? -weight.Normalized() : ReferenceEquals(space.Frame, SpawnFrame) ? up : Vector3d.UnitY;
        }

        centre ??= SpawnPoint.Position + up * (Settings.Height / 2 + 0.02);
        var body = space.Physics.AddCharacter(centre.Value, Quaterniond.FromTo(Vector3d.UnitY, up), Settings.Radius, Settings.SegmentLength, Settings.Mass);
        var player = new Player(id, space.Frame, body, up) { Input = CharacterInput.None with { View = SpawnPoint.Forward } };
        _entities.Add(id, player);
        return player;
    }

    public bool Remove(string id)
    {
        if (!_entities.Remove(id, out var entity))
        {
            return false;
        }

        if (entity is Player { Carrying: { } held })
        {
            Release(held, _spaces[entity.Frame.Id]);
        }
        else if (entity is Crate { CarriedBy: { } carrier })
        {
            carrier.Carrying = null;
        }

        _spaces[entity.Frame.Id].Physics.Remove(entity.Body);
        return true;
    }

    /// <summary>
    /// Queues a player's input. <paramref name="viewFrame"/> names the frame its view vectors are in
    /// (default: the player's own); they are turned into the player's frame when used.
    /// </summary>
    public void SetInput(string playerId, CharacterInput input, string? viewFrame = null)
    {
        if (_entities.TryGetValue(playerId, out var e) && e is Player p)
        {
            p.Input = p.Input.MergeNewer(input);
            p.InputFrame = viewFrame;
        }
    }

    public void Step(double dt)
    {
        foreach (var space in _spaces.Values)
        {
            space.Kinematics = FrameKinematics.Of(space.Frame, Time);
            space.Field = GravityField.For(System.Frames, space.Frame, Time);
            space.Physics.Gravity = space.Field;
            WakeIfDriveChanged(space);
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
        Rehome();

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
                e is Player pl ? new PlayerView(pl.Up, pl.Mode, pl.Grounded, pl.Interaction, pl.Felt, pl.Crouching, Settings.HeightFor(pl.Crouching), Settings.EyeOffsetFor(pl.Crouching)) : null,
                e is Crate c ? new CrateView(c.Size, c.Plumb) : null));
        }

        return states;
    }

    /// <summary>Every frame's pose relative to its parent, now (root first, parents before children).</summary>
    public IReadOnlyList<FramePose> FramePoses() =>
        System.Frames.Frames.OrderBy(f => f.Depth).Select(f =>
        {
            var s = f.SampleMotion(Time);
            return new FramePose(f.Id, s.Position, s.Orientation);
        }).ToList();

    /// <summary>
    /// Bodies asleep on a deck stay asleep when the frame's motion changes under them (a burn ends, a flip
    /// starts) unless woken: compare the frame's acceleration and spin with last tick's.
    /// </summary>
    private void WakeIfDriveChanged(FrameSpace space)
    {
        var field = space.Field!;
        var drive = (field.Acceleration, field.AngularVelocity, field.AngularAcceleration);
        if (space.Drive is { } last
            && (last.Item1 - drive.Acceleration).Length < 1e-9
            && (last.Item2 - drive.AngularVelocity).Length < 1e-12
            && (last.Item3 - drive.AngularAcceleration).Length < 1e-12)
        {
            return;
        }

        space.Drive = drive;
        foreach (var e in _entities.Values)
        {
            if (ReferenceEquals(e.Frame, space.Frame))
            {
                space.Physics.Wake(e.Body);
            }
        }
    }

    /// <summary>Moves every entity that has left its frame into the frame that now owns it.</summary>
    private void Rehome()
    {
        var regions = new List<FrameRegion>(_spaces.Count);
        foreach (var space in _spaces.Values)
        {
            space.Kinematics = FrameKinematics.Of(space.Frame, Time);
            regions.Add(new FrameRegion(space.Frame, space.Layout, space.Kinematics));
        }

        foreach (var entity in _entities.Values.ToList())
        {
            if (entity is Crate { CarriedBy: not null })
            {
                continue; // goes where its carrier goes
            }

            var space = _spaces[entity.Frame.Id];
            var (p, _, _) = space.Physics.GetState(entity.Body);
            var root = space.Kinematics.ToRoot(new KinematicState(p, Vector3d.Zero)).Position;
            var current = regions.First(r => ReferenceEquals(r.Frame, space.Frame));
            var target = FrameMembership.Choose(current, root, regions);
            if (!ReferenceEquals(target, entity.Frame))
            {
                Transfer(entity, _spaces[target.Id]);
            }
        }
    }

    /// <summary>
    /// Reparents an entity: converts its full rigid state exactly into the new frame and moves its body to that
    /// frame's physics space. A player takes what it carries along; a ladder or plumb point stays behind.
    /// </summary>
    private void Transfer(Entity entity, FrameSpace to)
    {
        var from = _spaces[entity.Frame.Id];
        var physics = from.Physics;
        var (p, v, q) = physics.GetState(entity.Body);
        var state = FrameTree.Convert(new RigidState(p, v, q, physics.GetAngularVelocity(entity.Body)), from.Kinematics, to.Kinematics);
        var gravity = physics.GetGravityMode(entity.Body);
        physics.Remove(entity.Body);

        switch (entity)
        {
            case Player player:
                entity.Body = to.Physics.AddCharacter(state.Position, state.Orientation, Settings.Radius, Settings.SegmentLengthFor(player.Crouching), Settings.Mass);
                to.Physics.SetVelocity(entity.Body, state.Velocity);
                player.Up = FrameTree.Rotation(from.Kinematics, to.Kinematics).Rotate(player.Up).Normalized();
                if (player.Mode == CharacterMode.Climbing)
                {
                    player.Mode = CharacterMode.Floating;
                    player.Ladder = null;
                }

                break;
            case Crate crate:
                entity.Body = to.Physics.AddBox(state.Position, state.Orientation, state.Velocity, crate.Size, crate.Mass, state.AngularVelocity);
                crate.Plumb = null;
                break;
        }

        to.Physics.SetGravityMode(entity.Body, gravity);
        entity.Frame = to.Frame;

        if (entity is Player { Carrying: { } held })
        {
            Transfer(held, to);
        }
    }

    private void UpdatePlayer(Player player, FrameSpace space, double dt)
    {
        var s = Settings;
        var physics = space.Physics;
        var input = InPlayerFrame(player, space, player.Input);
        player.Input = player.Input.WithoutActions();

        var (position, velocity, _) = physics.GetState(player.Body);
        var felt = space.Field!.Evaluate(position, velocity);
        var weight = felt.Static;

        var view = input.View == Vector3d.Zero ? SpawnPoint.Forward : input.View.Normalized();

        // Up follows the local gravity, turning smoothly. Floating, there is no "down" worth the name:
        // up is wherever the player has rolled the camera to. On a ladder, up turns to lie along it.
        if (player.Mode == CharacterMode.Climbing)
        {
            player.Up = CharacterMotor.SteerUp(player.Up, player.LadderUp, s.LadderTurnRate * dt);
        }
        else if (player.Mode == CharacterMode.Floating && CharacterMotor.CameraUp(view, input.ViewUp) is { } cameraUp)
        {
            player.Up = cameraUp;
        }
        else if (weight.Length > 0.05)
        {
            player.Up = CharacterMotor.SteerUp(player.Up, -weight, s.UpTurnRate * dt);
        }

        var up = player.Up;
        physics.SetOrientation(player.Body, Quaterniond.FromTo(Vector3d.UnitY, up));

        var footReach = s.HeightFor(player.Crouching) / 2 + 0.08;
        var hit = physics.RayCast(position, -up, footReach + 0.5, player.Body);
        player.Grounded = hit is { } h && h.Distance <= footReach && Vector3d.Dot(h.Normal, up) > 0.6;
        position = UpdateCrouch(player, physics, position, up, input.Crouch);

        var ladder = space.Layout.Ladders.Select(l => (OrientedBox?)l).FirstOrDefault(l => l!.Value.Contains(position));
        var eye = position + up * s.EyeOffsetFor(player.Crouching);
        var canGrab = ladder is { } l && CharacterMotor.FacesLadder(eye, view, up, l);

        // Interact picks the most specific thing: drop what you hold, else pick up the crate you look at,
        // else grab the ladder.
        var crateInView = player.Carrying is null && player.Mode != CharacterMode.Climbing ? CrateInView(space, eye, view) : null;
        if (crateInView is not null)
        {
            canGrab = false;
        }

        if (input.Interact && player.Carrying is { } held)
        {
            Release(held, space);
            input = input with { Interact = false };
        }
        else if (input.Interact && crateInView is not null)
        {
            player.Carrying = crateInView;
            crateInView.CarriedBy = player;
            crateInView.Plumb = null;
            physics.SetGravityMode(crateInView.Body, GravityMode.None);
            input = input with { Interact = false };
        }

        if (player.Carrying is not null)
        {
            canGrab = false;
        }

        if (input.Interact && player.Mode != CharacterMode.Climbing && canGrab)
        {
            player.Mode = CharacterMode.Climbing;
            player.Ladder = ladder;
            player.LadderUp = CharacterMotor.LadderUp(ladder!.Value.AxisY, weight, s.LadderGravityThreshold, () => _random.Next(2) == 0);
            input = input with { Interact = false };
        }

        var pushOff = Vector3d.Zero;
        if (player.Mode == CharacterMode.Climbing && (ladder is null || input.Jump || input.Interact))
        {
            // Climbed off an end or let go: stop on the ladder, then step off it the way you are looking.
            // Stopping first matters at the port ladder's top, where the climb would carry you into the
            // edge of the port rather than through it.
            player.Mode = CharacterMode.Walking;
            velocity = Vector3d.Zero;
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
            newVelocity = player.LadderUp * (climb * s.ClimbSpeed) - lateral * 2; // held to the ladder's centreline
        }
        else
        {
            physics.SetGravityMode(player.Body, GravityMode.Full);
            player.Ladder = null;
            player.Mode = !player.Grounded && weight.Length < s.FloatThreshold ? CharacterMode.Floating : CharacterMode.Walking;
            if (player.Mode == CharacterMode.Floating)
            {
                newVelocity = velocity + pushOff;
            }
            else
            {
                var wish = CharacterMotor.WishDirection(view, up, input.Forward, input.Right);
                newVelocity = CharacterMotor.Walk(velocity + pushOff, up, wish, player.Grounded, dt, s, player.Crouching ? s.CrouchSpeed : null);
                if (input.Jump && player.Grounded)
                {
                    newVelocity += up * s.JumpSpeed;
                }
            }

            // Braking, the thrusters work against whatever motion is left (relative to this frame), at the
            // player's thrust setting, so stopping takes time; otherwise they push along the held axes.
            newVelocity += input.Brake
                ? CharacterMotor.Brake(newVelocity, dt, CharacterMotor.RcsStrength(input, s)) * dt
                : CharacterMotor.Rcs(input, view, up, player.Mode == CharacterMode.Floating, s) * dt;
        }

        if (input.Throw && player.Carrying is { } thrown)
        {
            var (push, recoil) = CharacterMotor.Throw(view, thrown.Mass, s.Mass, s);
            Release(thrown, space);
            thrown.Plumb = null; // the straight-down marker is for drops, not throws
            physics.SetVelocity(thrown.Body, newVelocity + push);
            newVelocity += recoil;
        }

        physics.SetVelocity(player.Body, newVelocity);
        if (player.Carrying is { } carried)
        {
            var (cp, _, _) = physics.GetState(carried.Body);
            physics.SetVelocity(carried.Body, CharacterMotor.HoldVelocity(cp, eye + view * s.HoldDistance, newVelocity));
        }

        player.Interaction = player.Carrying is not null ? "Drop crate"
            : player.Mode == CharacterMode.Climbing ? "Let go of ladder"
            : crateInView is not null ? "Pick up crate"
            : canGrab ? "Climb ladder"
            : null;

        if (input.Drop)
        {
            DropCrate(player, space, eye + view * 0.6, velocity);
        }
    }

    /// <summary>Turns the input's view vectors from the frame the client sent them in into the player's frame.</summary>
    private CharacterInput InPlayerFrame(Player player, FrameSpace space, CharacterInput input)
    {
        if (player.InputFrame is not { } id || id == player.Frame.Id || !System.Frames.TryGet(id, out var frame))
        {
            return input;
        }

        var rotation = FrameTree.Rotation(FrameKinematics.Of(frame, Time), space.Kinematics);
        return input with { View = rotation.Rotate(input.View), ViewUp = rotation.Rotate(input.ViewUp) };
    }

    /// <summary>
    /// Crouches or stands to match <paramref name="wantCrouch"/>. On the ground the feet stay put (the body
    /// centre moves); standing up waits until there is headroom. Returns the (possibly moved) body centre.
    /// </summary>
    private Vector3d UpdateCrouch(Player player, FramePhysicsSpace physics, Vector3d position, Vector3d up, bool wantCrouch)
    {
        var s = Settings;
        if (wantCrouch == player.Crouching)
        {
            return position;
        }

        var shift = (s.Height - s.CrouchHeight) / 2;
        if (!wantCrouch)
        {
            var needed = s.CrouchHeight / 2 + 2 * shift + 0.05;
            if (physics.RayCast(position, up, needed, player.Body) is not null)
            {
                return position; // no room to stand
            }
        }

        player.Crouching = wantCrouch;
        physics.SetCapsule(player.Body, s.Radius, s.SegmentLengthFor(wantCrouch));
        if (player.Grounded)
        {
            position += up * (wantCrouch ? -shift : shift);
            physics.SetPosition(player.Body, position);
        }

        return position;
    }

    /// <summary>The crate the player looks at most squarely, within reach, or null.</summary>
    private Crate? CrateInView(FrameSpace space, Vector3d eye, Vector3d view)
    {
        Crate? best = null;
        var bestAim = double.MinValue;
        foreach (var crate in _entities.Values.OfType<Crate>())
        {
            if (crate.CarriedBy is not null || !ReferenceEquals(crate.Frame, space.Frame))
            {
                continue;
            }

            var (p, _, _) = space.Physics.GetState(crate.Body);
            if (CharacterMotor.Aim(eye, view, p, Settings.PickUpReach) is { } aim && aim > bestAim)
            {
                best = crate;
                bestAim = aim;
            }
        }

        return best;
    }

    /// <summary>Lets go of a held crate where it is, moving as it was, and marks its new plumb point.</summary>
    private static void Release(Crate crate, FrameSpace space)
    {
        var (p, _, _) = space.Physics.GetState(crate.Body);
        crate.Plumb = PlumbFrom(space, p, crate.Body, crate.CarriedBy!.Body);
        crate.CarriedBy.Carrying = null;
        crate.CarriedBy = null;
        space.Physics.SetGravityMode(crate.Body, GravityMode.Full);
    }

    /// <summary>The surface point straight "down" (along static apparent gravity) from <paramref name="at"/>, with its normal.</summary>
    private static Plumb? PlumbFrom(FrameSpace space, Vector3d at, params BepuPhysics.BodyHandle[] ignore)
    {
        var down = space.Field!.Evaluate(at, Vector3d.Zero).Static;
        if (down.Length <= 1e-6 || space.Physics.RayCast(at, down, 200, ignore) is not { } hit)
        {
            return null;
        }

        var normal = Vector3d.Dot(hit.Normal, down) > 0 ? -hit.Normal : hit.Normal;
        return new Plumb(at + down.Normalized() * hit.Distance, normal);
    }

    private void DropCrate(Player player, FrameSpace space, Vector3d at, Vector3d velocity)
    {
        var size = new Vector3d(DroppedCrateSize, DroppedCrateSize, DroppedCrateSize);
        var plumb = PlumbFrom(space, at, player.Body);
        var body = space.Physics.AddBox(at, Quaterniond.FromTo(Vector3d.UnitY, player.Up), velocity, size, DroppedCrateMass);
        var crate = new Crate($"crate-{_nextCrate++}", space.Frame, body, size, DroppedCrateMass, plumb);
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

        /// <summary>Apparent gravity for this tick.</summary>
        public GravityField? Field { get; set; }

        /// <summary>Where the frame is: at the start of the tick, then (after stepping) at its end.</summary>
        public FrameKinematics Kinematics { get; set; } = FrameKinematics.Inertial;

        /// <summary>The frame's acceleration, spin and spin rate last tick, in its axes.</summary>
        public (Vector3d, Vector3d, Vector3d)? Drive { get; set; }
    }
}
