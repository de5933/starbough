using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>
/// A frame's motion relative to its parent at one instant. Every vector is in the parent's axes.
/// <see cref="Orientation"/> maps the frame's own axes into the parent's axes.
/// </summary>
public readonly record struct FrameMotionSample(
    Vector3d Position,
    Vector3d Velocity,
    Vector3d Acceleration,
    Quaterniond Orientation,
    Vector3d AngularVelocity,
    Vector3d AngularAcceleration)
{
    public static readonly FrameMotionSample Identity =
        new(Vector3d.Zero, Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero, Vector3d.Zero);
}

/// <summary>How a frame moves relative to its parent. A pure function of time, so frames on rails never drift.</summary>
public abstract record FrameMotion
{
    public abstract FrameMotionSample Sample(double time);
}

/// <summary>
/// Constant linear acceleration plus constant spin, all in the parent's axes:
/// p(t) = p0 + v0 t + ½ a t², orientation(t) = rotate(ω t) · q0.
/// Covers fixed frames, spinning rings and (from M2) thrusting ships. Orbits will be another subtype.
/// </summary>
public sealed record UniformMotion(
    Vector3d Position,
    Vector3d Velocity,
    Vector3d Acceleration,
    Quaterniond Orientation,
    Vector3d AngularVelocity) : FrameMotion
{
    public static UniformMotion Fixed(Vector3d position) =>
        new(position, Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero);

    public static UniformMotion Spinning(Vector3d position, Vector3d angularVelocity) =>
        new(position, Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, angularVelocity);

    public override FrameMotionSample Sample(double time) => new(
        Position + Velocity * time + Acceleration * (0.5 * time * time),
        Velocity + Acceleration * time,
        Acceleration,
        (Quaterniond.FromRotationVector(AngularVelocity * time) * Orientation).Normalized(),
        AngularVelocity,
        Vector3d.Zero);
}
