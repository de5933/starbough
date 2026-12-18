using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.World;

/// <summary>A walkable frame's claim on space at one instant: the volume its model owns, and where the frame is.</summary>
public sealed record FrameRegion(ReferenceFrame Frame, ModelLayout Layout, FrameKinematics Kinematics)
{
    public bool Bounded => Layout.IsBounded;

    /// <summary>Whether this frame owns <paramref name="rootPosition"/> (inertial root coordinates).</summary>
    public bool Owns(Vector3d rootPosition) =>
        !Bounded || Layout.Owns(Kinematics.FromRoot(new KinematicState(rootPosition, Vector3d.Zero)).Position);
}

/// <summary>
/// Which frame an entity belongs to. Pure: the world calls it every tick and reparents when the answer changes.
/// </summary>
public static class FrameMembership
{
    /// <summary>
    /// The frame for an entity at <paramref name="rootPosition"/> that is now in <paramref name="current"/>:
    /// <list type="number">
    /// <item>a bounded frame nested inside the current one that contains it (boarding a ship in a hangar);</item>
    /// <item>otherwise the current frame, while its bounds still contain it (overlapping bounds give hysteresis at a dock);</item>
    /// <item>otherwise the deepest bounded frame that contains it;</item>
    /// <item>otherwise the nearest unbounded ancestor frame (open space), or else the unbounded frame whose origin is nearest;</item>
    /// <item>otherwise the current frame.</item>
    /// </list>
    /// So an entity in open space (an unbounded frame) stays there until a bounded frame claims it, however many
    /// other open frames there are.
    /// </summary>
    public static ReferenceFrame Choose(FrameRegion current, Vector3d rootPosition, IReadOnlyList<FrameRegion> regions)
    {
        var nested = Deepest(regions.Where(r => r.Bounded && !ReferenceEquals(r.Frame, current.Frame) && IsWithin(r.Frame, current.Frame) && r.Owns(rootPosition)));
        if (nested is not null)
        {
            return nested.Frame;
        }

        if (current.Bounded ? current.Owns(rootPosition) : !regions.Any(r => r.Bounded && r.Owns(rootPosition)))
        {
            return current.Frame;
        }

        var bounded = Deepest(regions.Where(r => r.Bounded && !ReferenceEquals(r.Frame, current.Frame) && r.Owns(rootPosition)));
        if (bounded is not null)
        {
            return bounded.Frame;
        }

        var open = regions.Where(r => !r.Bounded).ToList();
        for (var f = current.Frame.Parent; f is not null; f = f.Parent)
        {
            if (open.FirstOrDefault(r => ReferenceEquals(r.Frame, f)) is { } ancestor)
            {
                return ancestor.Frame;
            }
        }

        // Never hand a body to some far-off open frame (a viewpoint an AU away): coordinates there would be huge.
        return open.MinBy(r => (r.Kinematics.Position - rootPosition).Length)?.Frame ?? current.Frame;
    }

    /// <summary>Whether <paramref name="frame"/> is a strict descendant of <paramref name="ancestor"/>.</summary>
    private static bool IsWithin(ReferenceFrame frame, ReferenceFrame ancestor)
    {
        for (var f = frame.Parent; f is not null; f = f.Parent)
        {
            if (ReferenceEquals(f, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static FrameRegion? Deepest(IEnumerable<FrameRegion> regions) =>
        regions.OrderByDescending(r => r.Frame.Depth).FirstOrDefault();
}
