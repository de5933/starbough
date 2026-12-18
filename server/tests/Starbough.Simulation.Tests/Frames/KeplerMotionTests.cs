using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Frames;

public class KeplerMotionTests
{
    private const double Gm = 3.986004418e14; // Earth
    private static readonly Vector3d Start = new(7.0e6, 0, 0);

    private static KeplerMotion Circular(Vector3d position, double gm = Gm) =>
        new(position, KeplerMotion.CircularVelocity(position, gm), gm, Quaterniond.Identity, Vector3d.Zero);

    /// <summary>An inclined, eccentric orbit: 20% faster than circular, tipped out of the XY plane.</summary>
    private static KeplerMotion Eccentric()
    {
        var v = KeplerMotion.CircularVelocity(Start, Gm) * 1.2 + new Vector3d(0, 0, 900);
        return new KeplerMotion(Start, v, Gm, Quaterniond.Identity, Vector3d.Zero);
    }

    [Fact]
    public void Starts_at_its_state_vector()
    {
        var orbit = Eccentric();
        var s = orbit.Sample(0);

        TestMath.Close(orbit.Position, s.Position, 1e-6);
        TestMath.Close(orbit.Velocity, s.Velocity, 1e-9);
    }

    [Fact]
    public void Circular_orbit_returns_after_two_pi_root_r_cubed_over_gm()
    {
        var orbit = Circular(Start);
        var period = 2 * Math.PI * Math.Sqrt(Math.Pow(Start.Length, 3) / Gm);

        Assert.Equal(period, orbit.Period, 1e-9 * period);
        Assert.Equal(0, orbit.Eccentricity, 1e-12);
        TestMath.Close(Start, orbit.Sample(period).Position, 1e-5);
        TestMath.Close(Start, orbit.Sample(-3 * period).Position, 1e-5);

        // A quarter turn clockwise seen from +Z: +X goes to −Y.
        TestMath.Close(new Vector3d(0, -Start.Length, 0), orbit.Sample(period / 4).Position, 1e-5);
    }

    [Fact]
    public void Default_circular_orbit_is_clockwise_seen_from_plus_z()
    {
        var orbit = Circular(new Vector3d(3e7, 4e7, 2e6));

        Assert.True(orbit.MeanMotion.Z < 0);
        Assert.Equal(0, Vector3d.Dot(orbit.Velocity, Vector3d.UnitZ), 1e-12);
        Assert.Equal(Math.Sqrt(Gm / orbit.Position.Length), orbit.Velocity.Length, 1e-9);
    }

    [Fact]
    public void Circular_orbit_over_the_pole_needs_an_explicit_velocity()
    {
        Assert.Throws<ArgumentException>(() => KeplerMotion.CircularVelocity(new Vector3d(0, 0, 7e6), Gm));
    }

    [Fact]
    public void Escape_trajectories_are_refused()
    {
        var v = KeplerMotion.CircularVelocity(Start, Gm) * 1.5; // over √2: unbound
        Assert.Throws<ArgumentException>(() => new KeplerMotion(Start, v, Gm, Quaterniond.Identity, Vector3d.Zero));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1234.5)]
    [InlineData(5e5)]
    [InlineData(-7e7)]
    public void Eccentric_orbit_conserves_energy_and_angular_momentum(double time)
    {
        var orbit = Eccentric();
        var s = orbit.Sample(time);
        var energy0 = orbit.Velocity.LengthSquared / 2 - Gm / orbit.Position.Length;
        var h0 = Vector3d.Cross(orbit.Position, orbit.Velocity);

        var energy = s.Velocity.LengthSquared / 2 - Gm / s.Position.Length;
        Assert.Equal(energy0, energy, Math.Abs(energy0) * 1e-10);
        TestMath.Close(h0, Vector3d.Cross(s.Position, s.Velocity), h0.Length * 1e-10);
    }

    [Fact]
    public void Eccentric_orbit_has_vis_viva_semi_major_axis_and_returns_after_its_period()
    {
        var orbit = Eccentric();
        var energy = orbit.Velocity.LengthSquared / 2 - Gm / orbit.Position.Length;

        Assert.Equal(-Gm / (2 * energy), orbit.SemiMajorAxis, 1e-3);
        Assert.InRange(orbit.Eccentricity, 0.3, 0.6);
        TestMath.Close(Start, orbit.Sample(orbit.Period).Position, 1e-3);
    }

    [Theory]
    [InlineData(100.0)]
    [InlineData(4000.0)]
    [InlineData(9000.0)]
    public void Velocity_and_acceleration_are_the_derivatives_of_position(double time)
    {
        var orbit = Eccentric();
        const double dt = 0.05;
        var before = orbit.Sample(time - dt);
        var s = orbit.Sample(time);
        var after = orbit.Sample(time + dt);

        TestMath.Close((after.Position - before.Position) / (2 * dt), s.Velocity, 1e-3);
        TestMath.Close((after.Velocity - before.Velocity) / (2 * dt), s.Acceleration, 1e-6);

        var r = s.Position.Length;
        TestMath.Close(s.Position * (-Gm / (r * r * r)), s.Acceleration, 1e-15);
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(1.0, 0.5)]
    [InlineData(3.0, 0.95)]
    [InlineData(6.0, 0.99)]
    public void Kepler_equation_is_solved(double meanAnomaly, double eccentricity)
    {
        var e = KeplerMotion.SolveKepler(meanAnomaly, eccentricity);
        Assert.Equal(meanAnomaly, e - eccentricity * Math.Sin(e), 1e-13);
    }

    [Fact]
    public void Spin_is_carried_alongside_the_orbit()
    {
        var omega = new Vector3d(0, 0, 7.29e-5);
        var orbit = new KeplerMotion(Start, KeplerMotion.CircularVelocity(Start, Gm), Gm, Quaterniond.Identity, omega);

        var s = orbit.Sample(1000);

        TestMath.Close(omega, s.AngularVelocity, 0);
        TestMath.Close(new Vector3d(0, 0, 0.0729), RotationVector(s.Orientation), 1e-12);
    }

    [Fact]
    public void A_body_at_an_orbiting_frames_origin_is_in_free_fall()
    {
        var root = new ReferenceFrame("system", null);
        var planet = new ReferenceFrame("planet", root, UniformMotion.Fixed(Vector3d.Zero), [new PointMass(Vector3d.Zero, Gm)]);
        var station = new ReferenceFrame("station", planet, Circular(Start));
        var tree = new FrameTree(root);

        var field = GravityField.For(tree, station, 2345);
        var g = field.Evaluate(Vector3d.Zero, Vector3d.Zero);

        TestMath.Close(Vector3d.Zero, g.Total, 1e-12);
        Assert.True(g.Gravitational.Length > 8);
    }

    [Fact]
    public void Tidally_locked_frame_keeps_its_parent_in_the_same_place()
    {
        var root = new ReferenceFrame("system", null);
        var orbit = Circular(new Vector3d(1.5e11, 0, 0), 1.32712440018e20);
        var planet = new ReferenceFrame("planet", root, orbit);
        var surface = new ReferenceFrame("surface", planet, UniformMotion.Spinning(Vector3d.Zero, orbit.MeanMotion));

        foreach (var t in new[] { 0.0, 1e6, 1.2e7, 3e7 })
        {
            var k = FrameKinematics.Of(surface, t);
            var towardStar = k.Orientation.InverseRotate(-k.Position).Normalized();
            TestMath.Close(new Vector3d(-1, 0, 0), towardStar, 1e-9);
        }
    }

    private static Vector3d RotationVector(Quaterniond q)
    {
        var s = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z);
        if (s < 1e-15)
        {
            return Vector3d.Zero;
        }

        var angle = 2 * Math.Atan2(s, q.W);
        return new Vector3d(q.X, q.Y, q.Z) * (angle / s);
    }
}
