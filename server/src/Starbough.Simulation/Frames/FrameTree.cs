using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>The set of frames in a system, indexed by id, with exact state conversion between any two.</summary>
public sealed class FrameTree
{
    private readonly Dictionary<string, ReferenceFrame> _frames = new(StringComparer.Ordinal);

    public FrameTree(ReferenceFrame root)
    {
        if (root.Parent is not null)
        {
            throw new ArgumentException("Root frame must have no parent", nameof(root));
        }

        Root = root;
        Index(root);
    }

    public ReferenceFrame Root { get; }
    public IEnumerable<ReferenceFrame> Frames => _frames.Values;

    public ReferenceFrame this[string id] =>
        _frames.TryGetValue(id, out var frame) ? frame : throw new KeyNotFoundException($"No frame '{id}'");

    public bool TryGet(string id, out ReferenceFrame frame) => _frames.TryGetValue(id, out frame!);

    /// <summary>Registers frames added under existing ones after construction.</summary>
    public void Refresh() => Index(Root);

    /// <summary>Converts a state from one frame to another (reparenting). Exact up to floating-point rounding.</summary>
    public static KinematicState Convert(KinematicState state, ReferenceFrame from, ReferenceFrame to, double time)
    {
        if (ReferenceEquals(from, to))
        {
            return state;
        }

        // Going through the root keeps this simple and is exact in doubles for the
        // distances involved. A common-ancestor walk can replace it if precision at
        // system scale requires (M3).
        var root = FrameKinematics.Of(from, time).ToRoot(state);
        return FrameKinematics.Of(to, time).FromRoot(root);
    }

    /// <summary>Converts a rigid body's state between frames, given both frames' kinematics at the same instant.</summary>
    public static RigidState Convert(RigidState state, FrameKinematics from, FrameKinematics to) =>
        to.FromRoot(from.ToRoot(state));

    /// <summary>Rotation that maps vectors in <paramref name="from"/>'s axes to <paramref name="to"/>'s axes.</summary>
    public static Quaterniond Rotation(FrameKinematics from, FrameKinematics to) =>
        (to.Orientation.Conjugate() * from.Orientation).Normalized();

    private void Index(ReferenceFrame frame)
    {
        if (_frames.TryGetValue(frame.Id, out var existing) && !ReferenceEquals(existing, frame))
        {
            throw new ArgumentException($"Duplicate frame id '{frame.Id}'");
        }

        _frames[frame.Id] = frame;
        foreach (var child in frame.Children)
        {
            Index(child);
        }
    }
}
