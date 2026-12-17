using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Gravity;

/// <summary>
/// What an entity feels, broken into terms, all in its frame's axes (m/s²).
/// <see cref="Total"/> is the apparent acceleration of a free body relative to the frame; "down" is its direction.
/// </summary>
public readonly record struct ApparentGravity(
    Vector3d Gravitational,
    Vector3d Centrifugal,
    Vector3d Coriolis,
    Vector3d Euler,
    Vector3d Translational)
{
    public Vector3d Total => Gravitational + Centrifugal + Coriolis + Euler + Translational;

    /// <summary>Position-only part (everything except Coriolis): what a body at rest in the frame feels.</summary>
    public Vector3d Static => Total - Coriolis;
}

/// <summary>
/// Apparent gravity in one frame at one instant. Build once per tick per frame with <see cref="For"/>,
/// then evaluate per entity. Pure and allocation-free per call.
/// </summary>
public sealed class GravityField
{
    private readonly FrameKinematics _frame;
    private readonly Vector3d _omega;
    private readonly Vector3d _omegaDot;
    private readonly Vector3d _acceleration;
    private readonly (GravitySource Source, FrameKinematics Owner)[] _sources;

    private GravityField(FrameKinematics frame, (GravitySource, FrameKinematics)[] sources)
    {
        _frame = frame;
        _sources = sources;
        _omega = frame.Orientation.InverseRotate(frame.AngularVelocity);
        _omegaDot = frame.Orientation.InverseRotate(frame.AngularAcceleration);
        _acceleration = frame.Orientation.InverseRotate(frame.Acceleration);
    }

    /// <summary>Angular velocity of the frame relative to inertial space, in the frame's axes.</summary>
    public Vector3d AngularVelocity => _omega;

    /// <summary>Angular acceleration of the frame relative to inertial space, in the frame's axes.</summary>
    public Vector3d AngularAcceleration => _omegaDot;

    /// <summary>Linear acceleration of the frame's origin relative to inertial space, in the frame's axes.</summary>
    public Vector3d Acceleration => _acceleration;

    /// <summary>Gravity field for entities in <paramref name="frame"/>, using every source in <paramref name="tree"/>.</summary>
    public static GravityField For(FrameTree tree, ReferenceFrame frame, double time)
    {
        var sources = new List<(GravitySource, FrameKinematics)>();
        foreach (var f in tree.Frames)
        {
            if (f.GravitySources.Count == 0)
            {
                continue;
            }

            var owner = FrameKinematics.Of(f, time);
            foreach (var s in f.GravitySources)
            {
                sources.Add((s, owner));
            }
        }

        return new GravityField(FrameKinematics.Of(frame, time), [.. sources]);
    }

    public ApparentGravity Evaluate(Vector3d position, Vector3d velocity)
    {
        var gravitational = Vector3d.Zero;
        if (_sources.Length > 0)
        {
            var rootPosition = _frame.Position + _frame.Orientation.Rotate(position);
            var sumRoot = Vector3d.Zero;
            foreach (var (source, owner) in _sources)
            {
                var local = owner.Orientation.InverseRotate(rootPosition - owner.Position);
                if (source.Influences(local))
                {
                    sumRoot += owner.Orientation.Rotate(source.AccelerationAt(local));
                }
            }

            gravitational = _frame.Orientation.InverseRotate(sumRoot);
        }

        return new ApparentGravity(
            gravitational,
            Centrifugal(_omega, position),
            Coriolis(_omega, velocity),
            -Vector3d.Cross(_omegaDot, position),
            -_acceleration);
    }

    /// <summary>-ω × (ω × r).</summary>
    public static Vector3d Centrifugal(Vector3d omega, Vector3d r) => -Vector3d.Cross(omega, Vector3d.Cross(omega, r));

    /// <summary>-2 ω × v.</summary>
    public static Vector3d Coriolis(Vector3d omega, Vector3d v) => -2 * Vector3d.Cross(omega, v);
}
