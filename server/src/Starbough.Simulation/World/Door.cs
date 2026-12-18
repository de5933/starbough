using BepuPhysics;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.World;

/// <summary>
/// A sliding door in a frame's model (a <c>-door</c> node): a solid leaf that slides along its local +X by its own
/// width to open, operated by hand (interact). Doors named <c>Airlock.&lt;name&gt;.…</c> belong to one airlock: only one
/// of its doors may be open at a time, and after one closes the chamber cycles for <see cref="DoorRules.CycleTime"/> before
/// another of them opens.
/// </summary>
public sealed class Door(ReferenceFrame frame, OrientedBox closed, BodyHandle body)
{
    /// <summary>The node's name without its suffix: unique in its frame.</summary>
    public string Id => Closed.Name;

    public ReferenceFrame Frame { get; } = frame;

    /// <summary>The leaf where it is shut, in its frame's coordinates. The doorway it fills is this box.</summary>
    public OrientedBox Closed { get; } = closed;

    /// <summary>The airlock this door belongs to (<c>Airlock.&lt;name&gt;</c>), or null for a plain door.</summary>
    public string? Airlock { get; } = DoorRules.AirlockOf(closed.Name);

    /// <summary>How far open, 0 (shut) to 1 (fully open).</summary>
    public double Open { get; internal set; }

    /// <summary>Whether the door is opening (or open), rather than closing (or shut).</summary>
    public bool Opening { get; internal set; }

    /// <summary>Whether the door is wholly shut and staying so.</summary>
    public bool Shut => Open == 0 && !Opening;

    internal BodyHandle Body { get; } = body;

    /// <summary>Where the leaf's centre is when <see cref="Open"/> is <paramref name="open"/>.</summary>
    public Vector3d CentreAt(double open) => Closed.Centre + DoorRules.Slide(Closed) * open;
}

/// <summary>What pressing interact at a door does.</summary>
public enum DoorAction
{
    Open,
    Close,

    /// <summary>Nothing: another door of its airlock is open.</summary>
    OtherDoorOpen,

    /// <summary>Nothing yet: its airlock is still cycling after another of its doors closed.</summary>
    Cycling,
}

/// <summary>A door's state for snapshots: how far open it is, 0 to 1.</summary>
public sealed record DoorState(string Id, string Frame, double Open);

/// <summary>Rules for doors and airlocks. Pure functions.</summary>
public static class DoorRules
{
    /// <summary>Seconds a door takes to open or close fully.</summary>
    public const double TravelTime = 1.5;

    /// <summary>Seconds an airlock takes to cycle (pump down or fill) after one of its doors closes, before another opens.</summary>
    public const double CycleTime = 4;

    /// <summary>How far from the eye a door can be worked (m), measured to where the view meets its doorway.</summary>
    public const double Reach = 2.5;

    /// <summary>Extra room (m) round a doorway in which a body stops a closing door.</summary>
    public const double ObstructionMargin = 0.05;

    /// <summary>Name prefix of an airlock's doors: <c>Airlock.&lt;name&gt;.&lt;door&gt;</c>.</summary>
    public const string AirlockPrefix = "Airlock.";

    /// <summary>The airlock (<c>Airlock.&lt;name&gt;</c>) a door named <paramref name="doorName"/> belongs to, or null.</summary>
    public static string? AirlockOf(string doorName)
    {
        if (!doorName.StartsWith(AirlockPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var end = doorName.IndexOf('.', AirlockPrefix.Length);
        return end > AirlockPrefix.Length ? doorName[..end] : null;
    }

    /// <summary>How far, and which way, a door's leaf moves from shut to open: along its local +X, its full width.</summary>
    public static Vector3d Slide(OrientedBox closed) => closed.AxisX * (2 * closed.HalfExtents.X);

    /// <summary>The door's opening after <paramref name="dt"/> seconds of moving toward open (or shut), at a steady pace.</summary>
    public static double Advance(double open, bool opening, double dt, double travelTime = TravelTime) =>
        Math.Clamp(open + (opening ? dt : -dt) / travelTime, 0, 1);

    /// <summary>
    /// What interact does at a door: close it if it is open or opening; else open it, unless it is an airlock's and
    /// another of that airlock's doors is not shut, or the airlock is still cycling after another door closed
    /// (<paramref name="lastClosed"/>, at <paramref name="closedAt"/>). Reopening the door that closed last needs no cycle.
    /// </summary>
    public static DoorAction Action(bool opening, double open, bool othersShut, string? lastClosed, double closedAt, string door, double now, double cycleTime = CycleTime)
    {
        if (opening || open > 0)
        {
            return opening ? DoorAction.Close : DoorAction.Open; // closing: interact opens it again
        }

        if (!othersShut)
        {
            return DoorAction.OtherDoorOpen;
        }

        return lastClosed is not null && lastClosed != door && now < closedAt + cycleTime ? DoorAction.Cycling : DoorAction.Open;
    }

    /// <summary>The prompt for <paramref name="action"/>; <paramref name="cycleLeft"/> is the seconds the airlock has to go.</summary>
    public static string Prompt(DoorAction action, bool airlock, double cycleLeft = 0) => action switch
    {
        DoorAction.Open => airlock ? "Open airlock door" : "Open door",
        DoorAction.Close => airlock ? "Close airlock door" : "Close door",
        DoorAction.OtherDoorOpen => "Airlock: close the other door first",
        _ => $"Airlock cycling: {Math.Ceiling(cycleLeft):0} s",
    };

    /// <summary>
    /// Distance along the ray from <paramref name="origin"/> (unit <paramref name="direction"/>) to where it enters
    /// <paramref name="box"/>, if it does within <paramref name="reach"/>; 0 if the origin is inside.
    /// </summary>
    public static double? RayHit(OrientedBox box, Vector3d origin, Vector3d direction, double reach)
    {
        var o = box.Orientation.InverseRotate(origin - box.Centre);
        var d = box.Orientation.InverseRotate(direction);
        double near = 0, far = reach;
        for (var axis = 0; axis < 3; axis++)
        {
            var (oa, da, half) = axis switch
            {
                0 => (o.X, d.X, box.HalfExtents.X),
                1 => (o.Y, d.Y, box.HalfExtents.Y),
                _ => (o.Z, d.Z, box.HalfExtents.Z),
            };
            if (Math.Abs(da) < 1e-12)
            {
                if (Math.Abs(oa) > half)
                {
                    return null;
                }

                continue;
            }

            var t1 = (-half - oa) / da;
            var t2 = (half - oa) / da;
            near = Math.Max(near, Math.Min(t1, t2));
            far = Math.Min(far, Math.Max(t1, t2));
            if (near > far)
            {
                return null;
            }
        }

        return near;
    }

    /// <summary>Whether a body of radius <paramref name="radius"/> centred at <paramref name="centre"/> stands in the doorway.</summary>
    public static bool Obstructs(OrientedBox doorway, Vector3d centre, double radius)
    {
        var p = doorway.Orientation.InverseRotate(centre - doorway.Centre);
        var m = radius + ObstructionMargin;
        var h = doorway.HalfExtents;
        return Math.Abs(p.X) <= h.X + m && Math.Abs(p.Y) <= h.Y + m && Math.Abs(p.Z) <= h.Z + m;
    }
}
