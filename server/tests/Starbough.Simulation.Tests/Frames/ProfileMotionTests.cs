using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Integration;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Frames;

public class ProfileMotionTests
{
    private const double A = 4.9;
    private static readonly Quaterniond Docked = Quaterniond.FromAxisAngle(Vector3d.UnitX, Math.PI / 2);
    private static readonly Vector3d DockPosition = new(0, 0, 12.6);

    /// <summary>The sample ship's plan: dock, burn out, flip, burn back through zero, flip, burn to a stop at the dock.</summary>
    private static ProfileMotion FlipAndBurn() => new(DockPosition, Vector3d.Zero, Docked, Vector3d.Zero,
    [
        MotionSegment.Coast(120),
        MotionSegment.Burn(20, new Vector3d(0, 0, A)),
        .. MotionSegment.Turn(10, new Vector3d(Math.PI, 0, 0)),
        MotionSegment.Burn(40, new Vector3d(0, 0, -A)),
        .. MotionSegment.Turn(10, new Vector3d(-Math.PI, 0, 0)),
        MotionSegment.Burn(20, new Vector3d(0, 0, A)),
    ], repeat: true);

    [Fact]
    public void Burn_follows_half_a_t_squared()
    {
        var plan = FlipAndBurn();
        var s = plan.Sample(120 + 7);

        TestMath.Close(DockPosition + new Vector3d(0, 0, 0.5 * A * 49), s.Position, 1e-9);
        TestMath.Close(new Vector3d(0, 0, A * 7), s.Velocity, 1e-12);
        TestMath.Close(new Vector3d(0, 0, A), s.Acceleration, 0);
    }

    [Fact]
    public void Turn_rotates_by_the_rotation_vector_from_rest_to_rest_peaking_at_twice_the_mean_rate()
    {
        var plan = FlipAndBurn();
        const double start = 140;

        var mid = plan.Sample(start + 5);
        Assert.Equal(2 * Math.PI / 10, mid.AngularVelocity.Length, 12);
        Assert.Equal(Math.PI / 2, 2 * Math.Acos(Math.Abs((mid.Orientation * Docked.Conjugate()).W)), 9);

        var end = plan.Sample(start + 10);
        TestMath.Close(Vector3d.Zero, end.AngularVelocity, 1e-12);
        var nose = end.Orientation.Rotate(Vector3d.UnitY);
        TestMath.Close(new Vector3d(0, 0, -1), nose, 1e-12); // flipped: the nose now points back at the station
    }

    [Fact]
    public void Repeating_plan_returns_to_the_dock_at_rest_and_loops()
    {
        var plan = FlipAndBurn();
        Assert.Equal(220, plan.Period, 12);

        foreach (var t in new[] { 0.0, 33.3, 131.0, 145.2, 199.9 })
        {
            var a = plan.Sample(t);
            var b = plan.Sample(t + plan.Period);
            TestMath.Close(a.Position, b.Position, 1e-9);
            TestMath.Close(a.Velocity, b.Velocity, 1e-9);
            Assert.Equal(1, Math.Abs(Dot(a.Orientation, b.Orientation)), 12);
        }

        var docked = plan.Sample(plan.Period - 1e-9);
        TestMath.Close(DockPosition, docked.Position, 1e-6);
        TestMath.Close(Vector3d.Zero, docked.Velocity, 1e-6);
    }

    [Fact]
    public void Farthest_point_is_v_squared_over_a_beyond_the_coast()
    {
        // Out: ½aT² burning, vT coasting through the flip, then v²/2a braking; v = aT, T = 20 s.
        var plan = FlipAndBurn();
        var v = A * 20;
        var farthest = 0.5 * A * 400 + v * 10 + v * v / (2 * A);
        var s = plan.Sample(120 + 20 + 10 + 20); // halfway through the 40 s burn back
        Assert.Equal(DockPosition.Z + farthest, s.Position.Z, 9);
        Assert.Equal(0, s.Velocity.Length, 9);
    }

    [Fact]
    public void Velocity_acceleration_and_spin_match_numerical_derivatives_everywhere()
    {
        var plan = FlipAndBurn();
        const double h = 1e-4;
        for (var t = 0.37; t < 2 * plan.Period; t += 3.1)
        {
            var before = plan.Sample(t - h);
            var s = plan.Sample(t);
            var after = plan.Sample(t + h);
            if (plan.SegmentAt(t - h) != plan.SegmentAt(t + h))
            {
                continue; // straddles a segment boundary, where acceleration jumps
            }

            TestMath.Close((after.Position - before.Position) / (2 * h), s.Velocity, 1e-6);
            TestMath.Close((after.Velocity - before.Velocity) / (2 * h), s.Acceleration, 1e-6);
            TestMath.Close((after.AngularVelocity - before.AngularVelocity) / (2 * h), s.AngularAcceleration, 1e-6);

            // ω from dq/dt: ω = 2 (dq/dt) q*, vector part.
            var dq = Scale(Subtract(after.Orientation, before.Orientation), 1 / (2 * h));
            var w = dq * s.Orientation.Conjugate();
            TestMath.Close(s.AngularVelocity, new Vector3d(2 * w.X, 2 * w.Y, 2 * w.Z), 1e-6);
        }
    }

    [Fact]
    public void Motion_is_continuous_across_segment_boundaries()
    {
        var plan = FlipAndBurn();
        foreach (var boundary in new[] { 120.0, 140, 145, 150, 190, 195, 200 })
        {
            var a = plan.Sample(boundary - 1e-9);
            var b = plan.Sample(boundary + 1e-9);
            TestMath.Close(a.Position, b.Position, 1e-6);
            TestMath.Close(a.Velocity, b.Velocity, 1e-6);
            TestMath.Close(a.AngularVelocity, b.AngularVelocity, 1e-6);
        }
    }

    [Fact]
    public void Free_body_in_a_flipping_thrusting_frame_moves_in_a_straight_line_inertially()
    {
        // Translational, centrifugal, Euler and Coriolis terms together must make the frame's view of a
        // free body agree with inertial straight-line motion: the analytic answer, whatever the frame does.
        var root = new ReferenceFrame("system", null);
        var station = new ReferenceFrame("station", root);
        var ship = new ReferenceFrame("ship", station, FlipAndBurn());
        var tree = new FrameTree(root);

        // Integrate segment by segment: the frame's acceleration jumps at the boundaries (burn cut-off,
        // turn midpoint), and an RK4 step must not straddle a jump.
        double[] pieces = [135, 140, 145, 150, 156];
        var local = new KinematicState(new Vector3d(1.5, -3, 2), new Vector3d(0.2, 0.1, -0.3));
        var inertial0 = FrameTree.Convert(local, ship, root, pieces[0]);

        for (var i = 0; i + 1 < pieces.Length; i++)
        {
            var (from, to) = (pieces[i], pieces[i + 1]);
            var steps = (int)Math.Round((to - from) * 240);
            var dt = (to - from) / steps;
            for (var k = 0; k < steps; k++)
            {
                local = Rk4.Step(local, from + k * dt, dt, (time, p, v) =>
                    GravityField.For(tree, ship, Math.Clamp(time, from + 1e-9, to - 1e-9)).Evaluate(p, v).Total);
            }
        }

        var t1 = pieces[^1];
        var inertial1 = FrameTree.Convert(local, ship, root, t1);
        TestMath.Close(inertial0.Velocity, inertial1.Velocity, 1e-6);
        TestMath.Close(inertial0.Position + inertial0.Velocity * (t1 - pieces[0]), inertial1.Position, 1e-5);
    }

    [Fact]
    public void Rejects_a_repeating_plan_that_does_not_close()
    {
        Assert.Throws<ArgumentException>(() => new ProfileMotion(Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero,
            [MotionSegment.Burn(10, new Vector3d(1, 0, 0))], repeat: true));
    }

    [Fact]
    public void Rejects_changing_spin_axis_mid_turn()
    {
        Assert.Throws<ArgumentException>(() => new ProfileMotion(Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero,
            [new MotionSegment(1, Vector3d.Zero, new Vector3d(1, 0, 0)), new MotionSegment(1, Vector3d.Zero, new Vector3d(0, 1, 0))], repeat: false));
    }

    [Fact]
    public void Non_repeating_plan_coasts_after_it_ends()
    {
        var plan = new ProfileMotion(Vector3d.Zero, Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero,
            [MotionSegment.Burn(10, new Vector3d(1, 0, 0))], repeat: false);
        var s = plan.Sample(15);
        TestMath.Close(new Vector3d(50 + 10 * 5, 0, 0), s.Position, 1e-12);
        TestMath.Close(Vector3d.Zero, s.Acceleration, 0);
    }

    private static double Dot(Quaterniond a, Quaterniond b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
    private static Quaterniond Subtract(Quaterniond a, Quaterniond b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
    private static Quaterniond Scale(Quaterniond q, double s) => new(q.X * s, q.Y * s, q.Z * s, q.W * s);
}
