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
    private readonly Dictionary<(string Frame, string Airlock), (string? Door, double At)> _lastClosed = [];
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
            var space = new FrameSpace(system.Frames[id], layout, new FramePhysicsSpace(layout.Colliders, layout.MeshColliders));
            foreach (var closed in layout.Doors)
            {
                var size = closed.HalfExtents * 2;
                space.Doors.Add(new Door(space.Frame, closed, space.Physics.AddKinematicBox(closed.Centre, closed.Orientation, size)));
            }

            _spaces[id] = space;
        }

        var spawn = system.Spawn ?? throw new InvalidDataException("System has no spawn");
        if (!_spaces.TryGetValue(spawn.Frame, out var spawnSpace))
        {
            throw new InvalidDataException($"Spawn frame '{spawn.Frame}' is not walkable");
        }

        SpawnFrame = spawnSpace.Frame;
        SpawnPoint = spawnSpace.Layout.FindMarker(spawn.Marker) ?? throw new InvalidDataException($"No marker '{spawn.Marker}' in spawn frame");
        TravelPoints = system.TravelPoints.Select(Resolve).ToList();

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

    /// <summary>The system's display name.</summary>
    public string Name => System.Name;

    /// <summary>Fast travel points, in the system file's order.</summary>
    public IReadOnlyList<TravelPoint> TravelPoints { get; }

    /// <summary>How many players are in the world.</summary>
    public int PlayerCount => _entities.Values.Count(e => e is Player);
    public CharacterSettings Settings { get; }
    public ReferenceFrame SpawnFrame { get; }
    public Marker SpawnPoint { get; }
    public double Time { get; private set; }
    public int MaxCrates { get; init; } = 40;
    public IEnumerable<Entity> Entities => _entities.Values;

    /// <summary>Every frame's doors, all shut to begin with.</summary>
    public IEnumerable<Door> Doors => _spaces.Values.SelectMany(s => s.Doors);

    /// <summary>
    /// Adds a player at the spawn point, or with its body centre at <paramref name="centre"/> in
    /// <paramref name="frame"/> (default: the spawn frame), standing up against the local gravity.
    /// </summary>
    public Player AddPlayer(string id, Vector3d? centre = null, string? frame = null)
    {
        var space = frame is null ? _spaces[SpawnFrame.Id] : _spaces.TryGetValue(frame, out var s) ? s : throw new ArgumentException($"Frame '{frame}' is not walkable", nameof(frame));
        var (at, up) = centre is { } c
            ? (c, UpAt(space, c) ?? (ReferenceEquals(space.Frame, SpawnFrame) ? SpawnPoint.Up : Vector3d.UnitY))
            : StandingOn(SpawnPoint);
        var player = new Player(id, space.Frame, AddCharacter(space, at, up), up) { Input = CharacterInput.None with { View = SpawnPoint.Forward } };
        _entities.Add(id, player);
        return player;
    }

    /// <summary>
    /// Fast travel: moves the player to the travel point <paramref name="travelPointId"/>, into its frame, at rest
    /// relative to that frame, standing up against the local gravity (on a marker: the marker's up) and looking along
    /// the point's facing. Lets go of anything carried and of any ladder. Returns false for an unknown player or point.
    /// </summary>
    public bool Teleport(string playerId, string travelPointId)
    {
        if (!_entities.TryGetValue(playerId, out var e) || e is not Player player || TravelPoints.FirstOrDefault(t => t.Id == travelPointId) is not { } point)
        {
            return false;
        }

        Teleport(player, point);
        return true;
    }

    private void Teleport(Player player, TravelPoint point)
    {
        var from = _spaces[player.Frame.Id];
        if (player.Carrying is { } held)
        {
            Release(held, from);
        }

        from.Physics.Remove(player.Body);

        var to = _spaces[point.Frame.Id];
        Vector3d centre, up, facing;
        if (point.Marker is { } marker)
        {
            (centre, up) = StandingOn(marker);
            facing = Level(Toward(point, to, centre) ?? point.Facing ?? marker.Forward, up) ?? Orthogonal(up);
        }
        else
        {
            centre = point.Position!.Value;
            var wanted = Toward(point, to, centre) ?? point.Facing ?? -Vector3d.UnitZ;
            up = UpAt(to, centre) ?? Orthogonal(wanted);
            facing = Level(wanted, up) ?? Orthogonal(up);
        }

        Place(player, to, centre, up, facing);
    }

    /// <summary>Sets a player (its body already removed from its old space) down in <paramref name="to"/>: upright, at rest, facing that way, its view snapped to it.</summary>
    private void Place(Player player, FrameSpace to, Vector3d centre, Vector3d up, Vector3d facing)
    {
        player.Crouching = false;
        player.Body = AddCharacter(to, centre, up);
        player.Frame = to.Frame;
        player.Up = up;
        player.Mode = CharacterMode.Walking;
        player.Ladder = null;
        player.Seat = null;
        player.Grounded = false;
        player.Input = CharacterInput.None with { View = facing, ViewUp = up };
        player.InputFrame = null;
        player.Look = player.Facing = facing;
        player.LastTeleport = new TeleportView((player.LastTeleport?.Seq ?? 0) + 1, facing);
    }

    /// <summary>Farthest a resumed player may be from its frame's origin (m): beyond, single-precision physics is too coarse.</summary>
    public const double ResumeReach = 100_000;

    /// <summary>
    /// Puts the player back where a client saved it: its body centre at <paramref name="centre"/> in
    /// <paramref name="frame"/>, at rest there, standing up against the local gravity (in none, upright as
    /// <paramref name="orientation"/> had it) and facing along <paramref name="facing"/> levelled. Like fast travel it lets
    /// go of what it holds and of any ladder or seat. Refused (false) for an unknown player, a frame that is not
    /// walkable, a point too far out, outside the frame's bounds or inside something solid.
    /// </summary>
    public bool Resume(string playerId, string frame, Vector3d centre, Quaterniond orientation, Vector3d facing)
    {
        if (!_entities.TryGetValue(playerId, out var e) || e is not Player player || !_spaces.TryGetValue(frame, out var to)
            || !IsFinite(centre) || centre.Length > ResumeReach || !to.Layout.Owns(centre) || InsideSolid(to, centre, player))
        {
            return false;
        }

        var savedUp = orientation.LengthSquared is > 0.5 and < 2 ? orientation.Normalized().Rotate(Vector3d.UnitY) : Vector3d.UnitY;
        var up = UpAt(to, centre) ?? savedUp;
        var heading = (IsFinite(facing) ? Level(facing, up) : null) ?? Orthogonal(up);
        var from = _spaces[player.Frame.Id];
        if (player.Carrying is { } held)
        {
            Release(held, from);
        }

        from.Physics.Remove(player.Body);
        Place(player, to, centre, up, heading);
        return true;
    }

    private static bool IsFinite(Vector3d v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    /// <summary>Whether a standing body centred at <paramref name="centre"/> would start inside a collider: any short probe from it hits at once.</summary>
    private bool InsideSolid(FrameSpace space, Vector3d centre, Player player)
    {
        Vector3d[] probes = [Vector3d.UnitX, -Vector3d.UnitX, Vector3d.UnitY, -Vector3d.UnitY, Vector3d.UnitZ, -Vector3d.UnitZ];
        var reach = Settings.Radius;
        var ignore = ReferenceEquals(space.Frame, player.Frame) ? new[] { player.Body } : [];
        return probes.Any(d => space.Physics.RayCast(centre, d, reach, ignore) is { Distance: < 1e-3 });
    }

    /// <summary>From <paramref name="centre"/> toward the point's <c>faceToward</c> frame's origin now, or null.</summary>
    private Vector3d? Toward(TravelPoint point, FrameSpace to, Vector3d centre)
    {
        if (point.FaceToward is not { } target)
        {
            return null;
        }

        var there = FrameTree.Convert(new KinematicState(Vector3d.Zero, Vector3d.Zero), target, to.Frame, Time).Position - centre;
        return there.Length > 1e-9 ? there.Normalized() : null;
    }

    private TravelPoint Resolve(TravelPointEntry entry)
    {
        var space = _spaces.TryGetValue(entry.Frame, out var s) ? s : throw new InvalidDataException($"{System.Name}: travel point '{entry.Id}': frame '{entry.Frame}' is not walkable");
        Marker? marker = null;
        if (entry.Marker is { } name)
        {
            marker = space.Layout.FindMarker(name) ?? throw new InvalidDataException($"{System.Name}: travel point '{entry.Id}': no marker '{name}' in frame '{entry.Frame}'");
        }

        static Vector3d? Vec(double[]? v) => v is { Length: 3 } ? new Vector3d(v[0], v[1], v[2]) : null;
        return new TravelPoint(entry.Id, entry.Name, space.Frame, marker, Vec(entry.Position), Vec(entry.Facing)?.Normalized())
        {
            FaceToward = entry.FaceToward is { } toward ? System.Frames[toward] : null,
        };
    }

    /// <summary>Body centre and up for a player standing on <paramref name="marker"/>.</summary>
    private (Vector3d Centre, Vector3d Up) StandingOn(Marker marker) => (marker.Position + marker.Up * (Settings.Height / 2 + 0.02), marker.Up);

    /// <summary>Up against the static apparent gravity at <paramref name="at"/>, or null where there is none.</summary>
    private Vector3d? UpAt(FrameSpace space, Vector3d at)
    {
        var weight = GravityField.For(System.Frames, space.Frame, Time).Evaluate(at, Vector3d.Zero).Static;
        return weight.Length > 1e-6 ? -weight.Normalized() : null;
    }

    private BepuPhysics.BodyHandle AddCharacter(FrameSpace space, Vector3d centre, Vector3d up) =>
        space.Physics.AddCharacter(centre, Quaterniond.FromTo(Vector3d.UnitY, up), Settings.Radius, Settings.SegmentLength, Settings.Mass);

    /// <summary><paramref name="v"/> made perpendicular to <paramref name="up"/> and unit length, or null if it is (nearly) along it.</summary>
    public static Vector3d? Level(Vector3d v, Vector3d up, double minimum = 1e-3)
    {
        var level = v - up * Vector3d.Dot(v, up);
        return level.Length < minimum * v.Length || v.Length == 0 ? null : level.Normalized();
    }

    /// <summary>A unit vector perpendicular to <paramref name="v"/>: the frame's +Z levelled against it if it can be, else +Y, else +X.</summary>
    public static Vector3d Orthogonal(Vector3d v)
    {
        var axis = v.Normalized();
        return Level(Vector3d.UnitZ, axis, 0.1) ?? Level(Vector3d.UnitY, axis, 0.1) ?? Level(Vector3d.UnitX, axis, 0.1)!.Value;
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
    /// <param name="teleportsSeen">
    /// The last teleport (<see cref="TeleportView.Seq"/>) the client had applied when it sent the input, if it says. While it is
    /// behind, the input's view is from before the teleport: it is ignored and the view the teleport set kept.
    /// </param>
    public void SetInput(string playerId, CharacterInput input, string? viewFrame = null, int? teleportsSeen = null)
    {
        if (_entities.TryGetValue(playerId, out var e) && e is Player p)
        {
            if (teleportsSeen is { } seen && p.LastTeleport is { } last && seen < last.Seq)
            {
                p.Input = p.Input.MergeNewer(input with { View = p.Input.View, ViewUp = p.Input.ViewUp });
                return;
            }

            p.Input = p.Input.MergeNewer(input);
            p.InputFrame = viewFrame;
        }
    }

    /// <summary>
    /// Advances the clock without stepping physics: for a world nobody is in. Frames on rails move on with the
    /// clock; bodies stay where they are in their frames until the world is stepped again.
    /// </summary>
    public void Idle(double dt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dt);
        Time += dt;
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
            MoveDoors(space, dt);
            space.Physics.Step(dt);
            SettleDoors(space);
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

    /// <summary>
    /// Puts a door at <paramref name="open"/> (0 shut to 1 open) at once, heading that way, whatever its airlock says:
    /// for setting a scene. Returns false for an unknown frame or door.
    /// </summary>
    public bool SetDoor(string frame, string id, double open)
    {
        if (!_spaces.TryGetValue(frame, out var space) || space.Doors.FirstOrDefault(d => d.Id == id) is not { } door)
        {
            return false;
        }

        door.Open = Math.Clamp(open, 0, 1);
        door.Opening = door.Open > 0;
        space.Physics.SetPosition(door.Body, door.CentreAt(door.Open));
        return true;
    }

    /// <summary>The self-flying ship the player commands from its pilot's seat, with its autopilot, or null.</summary>
    private static (string Frame, AutopilotMotion Motion)? Autopilot(Player player) =>
        player is { Mode: CharacterMode.Seated, Seat: { } seat } && seat.Name.StartsWith(ModelLayout.PilotSeatPrefix, StringComparison.Ordinal)
            && player.Frame.Motion is AutopilotMotion motion ? (player.Frame.Id, motion) : null;

    /// <summary>
    /// Orders the ship whose pilot's seat the player sits in to fly to <paramref name="station"/> (see
    /// <see cref="AutopilotMotion.SetCourse"/>). Returns why not, or null when it is under way.
    /// </summary>
    public string? SetCourse(string playerId, string station)
    {
        if (!_entities.TryGetValue(playerId, out var e) || e is not Player player)
        {
            return "No such player";
        }

        return Autopilot(player) is { } ship ? ship.Motion.SetCourse(station, Time) : "Sit in a ship's pilot's seat to set a course";
    }

    /// <summary>Every self-flying ship's autopilot, now.</summary>
    public IReadOnlyList<AutopilotState> Autopilots() =>
        System.Frames.Frames.Where(f => f.Motion is AutopilotMotion).Select(f => new AutopilotState(f.Id, ((AutopilotMotion)f.Motion).Status(Time))).ToList();

    /// <summary>Every door's opening, for snapshots.</summary>
    public IReadOnlyList<DoorState> DoorStates() => Doors.Select(d => new DoorState(d.Id, d.Frame.Id, d.Open)).ToList();

    /// <summary>
    /// Sets each moving door's leaf sliding toward where it will be at the end of the step (the physics moves it there,
    /// pushing what it meets). A closing door waits while anyone or anything stands in its doorway; a door that
    /// shuts in an airlock starts the airlock's cycle.
    /// </summary>
    private void MoveDoors(FrameSpace space, double dt)
    {
        foreach (var door in space.Doors)
        {
            var target = DoorRules.Advance(door.Open, door.Opening, dt);
            if (!door.Opening && target < door.Open && Obstructed(space, door))
            {
                target = door.Open;
            }

            space.Physics.SetVelocity(door.Body, (door.CentreAt(target) - door.CentreAt(door.Open)) / dt);
            if (door.Open > 0 && target == 0 && door.Airlock is { } airlock)
            {
                _lastClosed[(space.Frame.Id, airlock)] = (door.Id, Time + dt);
            }

            door.Open = target;
        }
    }

    /// <summary>Puts each door's leaf exactly where its opening says (no drift), at rest.</summary>
    private static void SettleDoors(FrameSpace space)
    {
        foreach (var door in space.Doors)
        {
            space.Physics.SetPosition(door.Body, door.CentreAt(door.Open));
            space.Physics.SetOrientation(door.Body, door.Closed.Orientation);
            space.Physics.SetVelocity(door.Body, Vector3d.Zero);
        }
    }

    /// <summary>Whether a player or crate in the door's frame stands in its doorway.</summary>
    private bool Obstructed(FrameSpace space, Door door)
    {
        foreach (var e in _entities.Values)
        {
            if (!ReferenceEquals(e.Frame, space.Frame))
            {
                continue;
            }

            var (p, _, _) = space.Physics.GetState(e.Body);
            var radius = e is Crate crate ? crate.Size.Length / 2 : Settings.Radius;
            if (DoorRules.Obstructs(door.Closed, p, radius))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What interact would do at <paramref name="door"/> now.</summary>
    private DoorAction ActionAt(FrameSpace space, Door door)
    {
        var othersShut = door.Airlock is null || space.Doors.All(d => ReferenceEquals(d, door) || d.Airlock != door.Airlock || d.Shut);
        var (last, at) = door.Airlock is { } airlock && _lastClosed.TryGetValue((space.Frame.Id, airlock), out var closed) ? closed : (null, 0);
        return DoorRules.Action(door.Opening, door.Open, othersShut, last, at, door.Id, Time);
    }

    /// <summary>The prompt for interact at <paramref name="door"/>.</summary>
    private string DoorPrompt(FrameSpace space, Door door, DoorAction action)
    {
        var left = door.Airlock is { } airlock && _lastClosed.TryGetValue((space.Frame.Id, airlock), out var closed) ? closed.At + DoorRules.CycleTime - Time : 0;
        return DoorRules.Prompt(action, door.Airlock is not null, left);
    }

    /// <summary>
    /// The door whose doorway the player looks into nearest, within reach and not behind a wall: in any walkable frame
    /// (a docked ship's airlock, seen from the station), with the space it is in.
    /// </summary>
    private (Door Door, FrameSpace Space)? DoorInView(Player player, FrameSpace space, Vector3d eye, Vector3d view)
    {
        (Door, FrameSpace)? best = null;
        var nearest = double.MaxValue;
        foreach (var other in _spaces.Values)
        {
            if (other.Doors.Count == 0)
            {
                continue;
            }

            var (o, d) = (eye, view);
            if (!ReferenceEquals(other, space))
            {
                o = other.Kinematics.FromRoot(space.Kinematics.ToRoot(new KinematicState(eye, Vector3d.Zero))).Position;
                d = FrameTree.Rotation(space.Kinematics, other.Kinematics).Rotate(view);
            }

            foreach (var door in other.Doors)
            {
                if (DoorRules.RayHit(door.Closed, o, d, DoorRules.Reach) is not { } t || t >= nearest)
                {
                    continue;
                }

                // Not through a wall: nothing solid well before the doorway (the leaf itself is at it).
                var ignore = ReferenceEquals(other, space) ? new[] { player.Body } : [];
                if (t > 0.05 && other.Physics.RayCast(o, d, t - 0.05, ignore) is not null)
                {
                    continue;
                }

                best = (door, other);
                nearest = t;
            }
        }

        return best;
    }

    public IReadOnlyList<EntityState> Snapshot()
    {
        var states = new List<EntityState>(_entities.Count);
        foreach (var e in _entities.Values)
        {
            var (p, v, q) = _spaces[e.Frame.Id].Physics.GetState(e.Body);
            states.Add(new EntityState(e.Id, e.Kind, e.Frame.Id, p, v, q,
                e is Player pl ? new PlayerView(pl.Up, pl.Mode, pl.Grounded, pl.Interaction, pl.Felt, pl.Crouching, Settings.HeightFor(pl.Crouching), Settings.EyeOffsetFor(pl.Crouching), pl.LastTeleport, pl.Facing, pl.Look, Autopilot(pl)?.Frame) : null,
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
                if (player.Mode is CharacterMode.Climbing or CharacterMode.Seated)
                {
                    // Ladders and seats stay behind in their frame (a seat outside its frame's bounds, say).
                    player.Mode = CharacterMode.Floating;
                    player.Ladder = null;
                    player.Seat = null;
                    gravity = GravityMode.Full;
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
        player.Look = view;
        if (player.Mode == CharacterMode.Seated)
        {
            UpdateSeated(player, space, input, view);
            return;
        }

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
        player.Facing = Level(view, up) ?? Level(player.Facing, up) ?? Orthogonal(up);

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
        var seatInView = player.Carrying is null && player.Mode != CharacterMode.Climbing && crateInView is null ? SeatInView(player, space, eye, view) : null;
        var doorInView = player.Carrying is null && crateInView is null && seatInView is null ? DoorInView(player, space, eye, view) : null;
        var doorAction = doorInView is { } seen ? ActionAt(seen.Space, seen.Door) : (DoorAction?)null;
        if (crateInView is not null || seatInView is not null || doorInView is not null)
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
        else if (input.Interact && seatInView is { } seat)
        {
            SitDown(player, space, seat);
            return;
        }
        else if (input.Interact && doorInView is { } worked)
        {
            if (doorAction is DoorAction.Open or DoorAction.Close)
            {
                worked.Door.Opening = doorAction == DoorAction.Open;
                doorAction = ActionAt(worked.Space, worked.Door);
            }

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
        if (player.Mode == CharacterMode.Climbing && (ladder is null || input.Interact))
        {
            // Climbed off an end or let go (interact: jump is up, which climbs): stop on the ladder, then step off it the way you are looking.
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
                newVelocity = CharacterMotor.Walk(velocity + pushOff, up, wish, player.Grounded, dt, s, player.Crouching ? s.CrouchSpeed : input.Sprint ? s.SprintSpeed : null);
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
            : seatInView is { } offered ? Seating.Prompt(offered.Name)
            : doorInView is { } door ? DoorPrompt(door.Space, door.Door, doorAction!.Value)
            : canGrab ? "Climb ladder"
            : null;

        if (input.Drop)
        {
            DropCrate(player, space, eye + view * 0.6, velocity);
        }
    }

    /// <summary>
    /// A seated player: held on the seat, at rest in its frame, up along the seat's up, gravity off (the seat bears it).
    /// The view is free. Interact or jump gets up; a dropped crate still falls from the eye.
    /// </summary>
    private void UpdateSeated(Player player, FrameSpace space, CharacterInput input, Vector3d view)
    {
        var seat = player.Seat!.Value;
        if (input.Interact || input.Jump)
        {
            StandUp(player, space);
            return;
        }

        HoldOnSeat(player, space.Physics, seat);
        player.Interaction = "Stand up";
        if (input.Drop)
        {
            DropCrate(player, space, Seating.SeatedCentre(seat.Position, seat.Up, Settings) + seat.Up * Settings.EyeOffsetFor(true) + view * 0.6, Vector3d.Zero);
        }
    }

    /// <summary>Puts the player's (crouched) body on the seat, at rest and upright on it, out of gravity's reach.</summary>
    private void HoldOnSeat(Player player, FramePhysicsSpace physics, Marker seat)
    {
        player.Up = seat.Up;
        player.Facing = Level(seat.Forward, seat.Up) ?? Orthogonal(seat.Up);
        player.Grounded = true;
        physics.SetOrientation(player.Body, Quaterniond.FromTo(Vector3d.UnitY, seat.Up));
        physics.SetPosition(player.Body, Seating.SeatedCentre(seat.Position, seat.Up, Settings));
        physics.SetVelocity(player.Body, Vector3d.Zero);
        physics.SetGravityMode(player.Body, GravityMode.None);
    }

    /// <summary>Sits the player in <paramref name="seat"/>, crouched, turned to face the way the seat faces.</summary>
    private void SitDown(Player player, FrameSpace space, Marker seat)
    {
        player.Mode = CharacterMode.Seated;
        player.Seat = seat;
        player.Ladder = null;
        if (!player.Crouching)
        {
            player.Crouching = true;
            space.Physics.SetCapsule(player.Body, Settings.Radius, Settings.SegmentLengthFor(true));
        }

        HoldOnSeat(player, space.Physics, seat);
        var facing = Level(seat.Forward, seat.Up) ?? Orthogonal(seat.Up);
        player.Input = player.Input with { View = facing, ViewUp = seat.Up };
        player.InputFrame = null;
        player.LastTeleport = new TeleportView((player.LastTeleport?.Seq ?? 0) + 1, facing);
        player.Interaction = "Stand up";
    }

    /// <summary>
    /// Gets the player up: still crouched, in front of the seat, feet on the floor below it if there is one (they
    /// stand up straight on the next step if there is headroom and they are not holding crouch).
    /// </summary>
    private void StandUp(Player player, FrameSpace space)
    {
        var seat = player.Seat!.Value;
        var physics = space.Physics;
        var spot = seat.Position + seat.Forward * Seating.StepOut;
        const double above = 0.1; // start the floor probe a little above the cushion's height
        double? floor = physics.RayCast(spot + seat.Up * above, -seat.Up, 1.5, player.Body) is { } hit ? hit.Distance - above : null;
        physics.SetPosition(player.Body, Seating.StandUpCentre(seat.Position, seat.Up, seat.Forward, floor, Settings));
        physics.SetVelocity(player.Body, Vector3d.Zero);
        physics.SetGravityMode(player.Body, GravityMode.Full);
        player.Mode = CharacterMode.Walking;
        player.Seat = null;
        player.Grounded = false;
        player.Interaction = null;
    }

    /// <summary>The free seat the player looks at most squarely, within reach, or null.</summary>
    private Marker? SeatInView(Player player, FrameSpace space, Vector3d eye, Vector3d view)
    {
        Marker? best = null;
        var bestAim = double.MinValue;
        foreach (var seat in space.Layout.Seats)
        {
            var taken = _entities.Values.Any(e => e is Player other && !ReferenceEquals(other, player) && ReferenceEquals(other.Frame, space.Frame) && other.Seat == seat);
            if (!taken && CharacterMotor.Aim(eye, view, Seating.AimPoint(seat.Position, seat.Up), Settings.SeatReach) is { } aim && aim > bestAim)
            {
                best = seat;
                bestAim = aim;
            }
        }

        return best;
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
        if (space.Field is not { } field)
        {
            return null; // not stepped yet
        }

        var down = field.Evaluate(at, Vector3d.Zero).Static;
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

        /// <summary>The frame's doors (its model's <c>-door</c> nodes).</summary>
        public List<Door> Doors { get; } = [];

        /// <summary>Apparent gravity for this tick.</summary>
        public GravityField? Field { get; set; }

        /// <summary>Where the frame is: at the start of the tick, then (after stepping) at its end.</summary>
        public FrameKinematics Kinematics { get; set; } = FrameKinematics.Inertial;

        /// <summary>The frame's acceleration, spin and spin rate last tick, in its axes.</summary>
        public (Vector3d, Vector3d, Vector3d)? Drive { get; set; }
    }
}
