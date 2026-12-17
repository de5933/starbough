using Starbough.Simulation.Gravity;

namespace Starbough.Simulation.Frames;

/// <summary>
/// A node in the frame tree. Entities store state relative to the frame they are in.
/// The root (no parent) is the inertial system frame; its motion is ignored.
/// Gravity sources are data on the frame, expressed in its local coordinates.
/// </summary>
public sealed class ReferenceFrame
{
    private readonly List<ReferenceFrame> _children = [];

    public ReferenceFrame(string id, ReferenceFrame? parent, FrameMotion? motion = null, IReadOnlyList<GravitySource>? gravitySources = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Parent = parent;
        Motion = motion ?? UniformMotion.Fixed(Mathematics.Vector3d.Zero);
        GravitySources = gravitySources ?? [];
        parent?._children.Add(this);
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    public string Id { get; }
    public ReferenceFrame? Parent { get; }
    public FrameMotion Motion { get; }
    public IReadOnlyList<GravitySource> GravitySources { get; }
    public IReadOnlyList<ReferenceFrame> Children => _children;
    public int Depth { get; }

    public FrameMotionSample SampleMotion(double time) =>
        Parent is null ? FrameMotionSample.Identity : Motion.Sample(time);

    public override string ToString() => Id;
}
