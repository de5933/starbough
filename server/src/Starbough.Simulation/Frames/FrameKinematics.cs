using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>
/// A frame's motion relative to the inertial root, all vectors in root axes.
/// <see cref="Orientation"/> maps the frame's axes into root axes.
/// </summary>
public readonly record struct FrameKinematics(
    Vector3d Position,
    Vector3d Velocity,
    Vector3d Acceleration,
    Quaterniond Orientation,
    Vector3d AngularVelocity,
    Vector3d AngularAcceleration)
{
    public static readonly FrameKinematics Inertial =
        new(Vector3d.Zero, Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero, Vector3d.Zero);

    /// <summary>Absolute kinematics of <paramref name="frame"/> at <paramref name="time"/>, composed up the chain.</summary>
    public static FrameKinematics Of(ReferenceFrame frame, double time) =>
        frame.Parent is null ? Inertial : Compose(Of(frame.Parent, time), frame.SampleMotion(time));

    /// <summary>
    /// Composes a parent's absolute kinematics with a child's motion relative to that parent.
    /// Standard rigid-body relations: transport, centripetal, Euler and Coriolis terms on the child origin,
    /// and Ω̇ = Ω̇p + ω̇ + Ωp × ω for the angular part.
    /// </summary>
    public static FrameKinematics Compose(FrameKinematics parent, FrameMotionSample child)
    {
        var q = parent.Orientation;
        var p = q.Rotate(child.Position);
        var pDot = q.Rotate(child.Velocity);
        var pDDot = q.Rotate(child.Acceleration);
        var w = q.Rotate(child.AngularVelocity);
        var wDot = q.Rotate(child.AngularAcceleration);
        var omega = parent.AngularVelocity;
        var omegaDot = parent.AngularAcceleration;

        return new FrameKinematics(
            parent.Position + p,
            parent.Velocity + Vector3d.Cross(omega, p) + pDot,
            parent.Acceleration
                + Vector3d.Cross(omegaDot, p)
                + Vector3d.Cross(omega, Vector3d.Cross(omega, p))
                + 2 * Vector3d.Cross(omega, pDot)
                + pDDot,
            (q * child.Orientation).Normalized(),
            omega + w,
            omegaDot + wDot + Vector3d.Cross(omega, w));
    }

    /// <summary>Converts a local state (frame axes) to the inertial root.</summary>
    public KinematicState ToRoot(KinematicState local)
    {
        var r = Orientation.Rotate(local.Position);
        var v = Orientation.Rotate(local.Velocity);
        return new KinematicState(Position + r, Velocity + v + Vector3d.Cross(AngularVelocity, r));
    }

    /// <summary>Converts an inertial root state to this frame's local state (frame axes).</summary>
    public KinematicState FromRoot(KinematicState root)
    {
        var r = root.Position - Position;
        var v = root.Velocity - Velocity - Vector3d.Cross(AngularVelocity, r);
        return new KinematicState(Orientation.InverseRotate(r), Orientation.InverseRotate(v));
    }

    /// <summary>Converts a rigid body's local state (frame axes) to the inertial root.</summary>
    public RigidState ToRoot(RigidState local)
    {
        var point = ToRoot(local.Point);
        return new RigidState(point.Position, point.Velocity,
            (Orientation * local.Orientation).Normalized(),
            AngularVelocity + Orientation.Rotate(local.AngularVelocity));
    }

    /// <summary>Converts a rigid body's inertial root state to this frame's local state (frame axes).</summary>
    public RigidState FromRoot(RigidState root)
    {
        var point = FromRoot(root.Point);
        return new RigidState(point.Position, point.Velocity,
            (Orientation.Conjugate() * root.Orientation).Normalized(),
            Orientation.InverseRotate(root.AngularVelocity - AngularVelocity));
    }
}
