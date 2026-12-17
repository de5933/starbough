using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>
/// One piece of a <see cref="ProfileMotion"/>: constant linear and angular acceleration, in the parent's axes,
/// for <see cref="Duration"/> seconds. Zero accelerations make a coast (or a dock, if also at rest).
/// </summary>
public sealed record MotionSegment(double Duration, Vector3d Acceleration, Vector3d AngularAcceleration)
{
    public static MotionSegment Coast(double duration) => new(duration, Vector3d.Zero, Vector3d.Zero);

    public static MotionSegment Burn(double duration, Vector3d acceleration) => new(duration, acceleration, Vector3d.Zero);

    /// <summary>
    /// A turn from rest to rest by <paramref name="rotation"/> (a rotation vector, radians, parent axes):
    /// constant angular acceleration for the first half, the same deceleration for the second.
    /// <paramref name="acceleration"/> applies throughout.
    /// </summary>
    public static MotionSegment[] Turn(double duration, Vector3d rotation, Vector3d acceleration = default)
    {
        var alpha = rotation * (4 / (duration * duration));
        return [new(duration / 2, acceleration, alpha), new(duration / 2, acceleration, -alpha)];
    }
}

/// <summary>
/// A scripted flight plan made of <see cref="MotionSegment"/>s: thrust, coast and turn, each analytic, so the
/// frame is still a pure function of time (no drift, any client or test can sample any instant).
/// Within a segment the frame turns about a fixed axis, so the angular velocity at a segment's start must
/// be zero or parallel to its angular acceleration. With <see cref="Repeat"/> the plan loops; it must then
/// end where it started (position, velocity, orientation and spin). Before time 0 and after a
/// non-repeating plan ends, the frame coasts.
/// </summary>
public sealed record ProfileMotion : FrameMotion
{
    private readonly State[] _starts;

    public ProfileMotion(Vector3d position, Vector3d velocity, Quaterniond orientation, Vector3d angularVelocity,
        IReadOnlyList<MotionSegment> segments, bool repeat)
    {
        if (segments.Count == 0)
        {
            throw new ArgumentException("A motion profile needs at least one segment");
        }

        Segments = segments;
        Repeat = repeat;
        _starts = new State[segments.Count + 1];
        var state = new State(0, position, velocity, orientation.Normalized(), angularVelocity);
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (!(segment.Duration > 0) || !double.IsFinite(segment.Duration))
            {
                throw new ArgumentException($"Segment {i} must have a positive duration");
            }

            var w = state.AngularVelocity;
            var a = segment.AngularAcceleration;
            if (Vector3d.Cross(w, a).Length > 1e-9 * Math.Max(1, w.Length * a.Length))
            {
                throw new ArgumentException($"Segment {i} starts spinning about a different axis from its angular acceleration");
            }

            _starts[i] = state;
            state = Advance(state, segment, segment.Duration);
        }

        _starts[^1] = state;
        Period = state.Time;

        if (repeat)
        {
            var first = _starts[0];
            var scale = 1 + first.Position.Length + state.Position.Length;
            var closes = (state.Position - first.Position).Length <= 1e-6 * scale
                && (state.Velocity - first.Velocity).Length <= 1e-9 * (1 + first.Velocity.Length)
                && (state.AngularVelocity - first.AngularVelocity).Length <= 1e-9
                && Math.Abs(Dot(state.Orientation, first.Orientation)) >= 1 - 1e-12;
            if (!closes)
            {
                throw new ArgumentException("A repeating motion profile must end where it started (position, velocity, orientation and spin)");
            }
        }
    }

    public IReadOnlyList<MotionSegment> Segments { get; }
    public bool Repeat { get; }

    /// <summary>Total length of the plan in seconds.</summary>
    public double Period { get; }

    /// <summary>Which segment is active at <paramref name="time"/> (−1 before the start, Count after a non-repeating end).</summary>
    public int SegmentAt(double time)
    {
        var t = Local(time);
        if (t < 0)
        {
            return -1;
        }

        for (var i = 0; i < Segments.Count; i++)
        {
            if (t < _starts[i + 1].Time)
            {
                return i;
            }
        }

        return Segments.Count;
    }

    public override FrameMotionSample Sample(double time)
    {
        var t = Local(time);
        if (t < 0)
        {
            return Coasting(_starts[0], t);
        }

        for (var i = 0; i < Segments.Count; i++)
        {
            if (t < _starts[i + 1].Time)
            {
                var start = _starts[i];
                var segment = Segments[i];
                var s = Advance(start, segment, t - start.Time);
                return new FrameMotionSample(s.Position, s.Velocity, segment.Acceleration, s.Orientation, s.AngularVelocity, segment.AngularAcceleration);
            }
        }

        var end = _starts[^1];
        return Coasting(end, t - end.Time);
    }

    private double Local(double time)
    {
        if (!Repeat || time < 0)
        {
            return time;
        }

        var t = time % Period;
        return t < 0 ? t + Period : t;
    }

    private static FrameMotionSample Coasting(State s, double dt)
    {
        var turned = Quaterniond.FromRotationVector(s.AngularVelocity * dt) * s.Orientation;
        return new FrameMotionSample(s.Position + s.Velocity * dt, s.Velocity, Vector3d.Zero, turned.Normalized(), s.AngularVelocity, Vector3d.Zero);
    }

    /// <summary>Exact state <paramref name="dt"/> into <paramref name="segment"/> (dt ≤ its duration).</summary>
    private static State Advance(State s, MotionSegment segment, double dt)
    {
        var a = segment.Acceleration;
        var alpha = segment.AngularAcceleration;
        var turn = s.AngularVelocity * dt + alpha * (0.5 * dt * dt); // about a fixed axis, so it integrates exactly
        return new State(
            s.Time + dt,
            s.Position + s.Velocity * dt + a * (0.5 * dt * dt),
            s.Velocity + a * dt,
            (Quaterniond.FromRotationVector(turn) * s.Orientation).Normalized(),
            s.AngularVelocity + alpha * dt);
    }

    private static double Dot(Quaterniond a, Quaterniond b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

    private readonly record struct State(double Time, Vector3d Position, Vector3d Velocity, Quaterniond Orientation, Vector3d AngularVelocity);
}
