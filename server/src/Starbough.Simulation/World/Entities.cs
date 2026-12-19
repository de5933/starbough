using BepuPhysics;
using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.World;

public enum EntityKind
{
    Player,
    Crate,
}

/// <summary>Anything simulated in a frame's physics space.</summary>
public abstract class Entity(string id, ReferenceFrame frame, BodyHandle body)
{
    public string Id { get; } = id;
    public ReferenceFrame Frame { get; internal set; } = frame;
    internal BodyHandle Body { get; set; } = body;
    public abstract EntityKind Kind { get; }
}

public sealed class Player(string id, ReferenceFrame frame, BodyHandle body, Vector3d up) : Entity(id, frame, body)
{
    public override EntityKind Kind => EntityKind.Player;
    public Vector3d Up { get; internal set; } = up;
    public CharacterMode Mode { get; internal set; } = CharacterMode.Walking;
    public bool Grounded { get; internal set; }
    public OrientedBox? Ladder { get; internal set; }

    /// <summary>Up while on <see cref="Ladder"/>: one way along it, chosen on grabbing it. Forward climbs this way.</summary>
    public Vector3d LadderUp { get; internal set; }

    public bool Crouching { get; internal set; }

    /// <summary>Where the player looks (unit, frame axes): the view of their last input.</summary>
    public Vector3d Look { get; internal set; } = -Vector3d.UnitZ;

    /// <summary>
    /// Which way the body faces (unit, frame axes, perpendicular to <see cref="Up"/>): the look levelled against up, kept
    /// when looking straight up or down; seated, the seat's forward.
    /// </summary>
    public Vector3d Facing { get; internal set; } = -Vector3d.UnitZ;

    /// <summary>The seat this player sits in (<see cref="CharacterMode.Seated"/>), if any, in its frame's coordinates.</summary>
    public Marker? Seat { get; internal set; }

    /// <summary>The crate this player is holding, if any.</summary>
    public Crate? Carrying { get; internal set; }

    /// <summary>What pressing interact would do right now (e.g. "Climb ladder"), or null if nothing.</summary>
    public string? Interaction { get; internal set; }

    /// <summary>What the player feels, evaluated after the last step.</summary>
    public ApparentGravity Felt { get; internal set; }

    /// <summary>
    /// How many times the server has set this player's view (fast travel, sitting down), and the facing it set last
    /// (frame axes). The client snaps its view to it when the count changes.
    /// </summary>
    public TeleportView? LastTeleport { get; internal set; }

    internal CharacterInput Input { get; set; } = CharacterInput.None;

    /// <summary>The frame whose axes <see cref="Input"/>'s view vectors are in (the client may lag a reparent).</summary>
    internal string? InputFrame { get; set; }
}

public sealed class Crate(string id, ReferenceFrame frame, BodyHandle body, Vector3d size, double mass, Plumb? plumb) : Entity(id, frame, body)
{
    public override EntityKind Kind => EntityKind.Crate;
    public Vector3d Size { get; } = size;
    public double Mass { get; } = mass;

    /// <summary>Where the crate would land if gravity had no Coriolis term: straight "down" from the release point.</summary>
    public Plumb? Plumb { get; internal set; } = plumb;

    /// <summary>The player holding this crate, if any.</summary>
    public Player? CarriedBy { get; internal set; }
}

/// <summary>Transport-neutral view of one entity for snapshots. Vectors are relative to <see cref="Frame"/>.</summary>
public sealed record EntityState(
    string Id,
    EntityKind Kind,
    string Frame,
    Vector3d Position,
    Vector3d Velocity,
    Quaterniond Orientation,
    PlayerView? Player,
    CrateView? Crate);

/// <summary><see cref="Height"/> and <see cref="EyeOffset"/> (eye above body centre) change when crouching.
/// <see cref="Facing"/> is the body's heading and <see cref="Look"/> where the player looks (frame axes).

/// <see cref="Piloting"/> names the ship whose autopilot the player commands from its pilot's seat, if any.</summary>
public sealed record PlayerView(Vector3d Up, CharacterMode Mode, bool Grounded, string? Interaction, ApparentGravity Gravity, bool Crouching, double Height, double EyeOffset, TeleportView? Teleport, Vector3d Facing, Vector3d Look, string? Piloting = null);

/// <summary>A self-flying ship's autopilot (see <see cref="AutopilotMotion"/>) at one instant.</summary>
public sealed record AutopilotState(string Frame, FlightStatus Status);

/// <summary>The player's <see cref="Seq"/>th teleport, which left it looking along <see cref="Facing"/> (its frame's axes).</summary>
public sealed record TeleportView(int Seq, Vector3d Facing);

/// <summary>
/// A fast travel point, resolved against its frame's model: stand on <see cref="Marker"/>, or put the body centre
/// at <see cref="Position"/>; look along <see cref="Facing"/> if given (frame axes).
/// </summary>
public sealed record TravelPoint(string Id, string Name, ReferenceFrame Frame, Marker? Marker, Vector3d? Position, Vector3d? Facing)
{
    /// <summary>A frame whose origin to face on arrival, wherever it then is; wins over <see cref="Facing"/>.</summary>
    public ReferenceFrame? FaceToward { get; init; }
}

/// <summary>A point on a surface and the surface's normal there, in the crate's frame.</summary>
public readonly record struct Plumb(Vector3d Point, Vector3d Normal);

public sealed record CrateView(Vector3d Size, Plumb? Plumb);

/// <summary>A frame's pose relative to its parent, in the parent's axes (identity for the root).</summary>
public sealed record FramePose(string Id, Vector3d Position, Quaterniond Orientation);
