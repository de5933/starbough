using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Gravity;

public class SpinGravityTests
{
    private const double Omega = 0.31321;

    private static (FrameTree Tree, ReferenceFrame Ring) SpinningRing(double omega = Omega)
    {
        var root = new ReferenceFrame("system", null);
        var ring = new ReferenceFrame("ring", root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, omega)));
        return (new FrameTree(root), ring);
    }

    [Theory]
    [InlineData(100.0)]
    [InlineData(50.0)]
    [InlineData(12.0)]
    [InlineData(1.0)]
    [InlineData(0.0)]
    public void Gravity_at_radius_r_equals_omega_squared_r_pointing_away_from_the_axis(double r)
    {
        var (tree, ring) = SpinningRing();
        var field = GravityField.For(tree, ring, 17.3);

        foreach (var angle in new[] { 0.0, 1.0, 2.5, 4.0 })
        {
            // Axial offset must not matter: spin gravity depends only on distance from the axis.
            var position = new Vector3d(r * Math.Cos(angle), r * Math.Sin(angle), 3.7);
            var g = field.Evaluate(position, Vector3d.Zero);

            Assert.Equal(Omega * Omega * r, g.Total.Length, 12);
            TestMath.Close(new Vector3d(Math.Cos(angle), Math.Sin(angle), 0) * (Omega * Omega * r), g.Total, 1e-12);
        }
    }

    [Fact]
    public void Coriolis_is_two_omega_v_perpendicular_to_motion()
    {
        var (tree, ring) = SpinningRing();
        var field = GravityField.For(tree, ring, 0);

        // Climbing a spoke toward the hub at 2 m/s along -x from (90,0,0).
        var g = field.Evaluate(new Vector3d(90, 0, 0), new Vector3d(-2, 0, 0));

        TestMath.Close(new Vector3d(0, 2 * Omega * 2, 0), g.Coriolis, 1e-12);
        Assert.Equal(0, Vector3d.Dot(g.Coriolis, new Vector3d(-2, 0, 0)), 12);
    }

    [Fact]
    public void Motion_along_the_axis_feels_no_coriolis()
    {
        var (tree, ring) = SpinningRing();
        var g = GravityField.For(tree, ring, 0).Evaluate(new Vector3d(90, 0, 0), new Vector3d(0, 0, 5));
        TestMath.Close(Vector3d.Zero, g.Coriolis, 1e-15);
    }

    [Fact]
    public void Apparent_acceleration_matches_free_inertial_motion_seen_from_the_ring()
    {
        // A body coasting in a straight line inertially. Sample it in ring coordinates and
        // differentiate numerically: that must equal the model's apparent acceleration.
        var (tree, ring) = SpinningRing();
        var root = tree.Root;
        var x0 = new Vector3d(80, -20, 1);
        var v0 = new Vector3d(3, 25, -0.5);
        KinematicState Local(double t) => FrameTree.Convert(new KinematicState(x0 + v0 * t, v0), root, ring, t);

        const double t = 4.2, h = 1e-3;
        var a = (Local(t + h).Velocity - Local(t - h).Velocity) / (2 * h);
        var s = Local(t);

        TestMath.Close(a, GravityField.For(tree, ring, t).Evaluate(s.Position, s.Velocity).Total, 1e-5);
    }

    [Fact]
    public void Point_mass_gives_gm_over_r_squared()
    {
        const double gm = 3.986e14;
        var root = new ReferenceFrame("system", null);
        var planet = new ReferenceFrame("planet", root, UniformMotion.Fixed(new Vector3d(1e9, 0, 0)), [new PointMass(Vector3d.Zero, gm)]);
        var tree = new FrameTree(root);

        var g = GravityField.For(tree, planet, 0).Evaluate(new Vector3d(0, 7e6, 0), Vector3d.Zero);

        TestMath.Close(new Vector3d(0, -gm / (7e6 * 7e6), 0), g.Total, 1e-9);
    }

    [Fact]
    public void Planet_gravity_is_rotated_into_a_spinning_child_frame()
    {
        const double gm = 1e12;
        var root = new ReferenceFrame("system", null, null, [new PointMass(Vector3d.Zero, gm)]);
        // Station 1 km out along x, spun by a quarter turn already at t = π/2 / ω.
        const double omega = 0.5;
        var station = new ReferenceFrame("station", root, UniformMotion.Spinning(new Vector3d(1000, 0, 0), new Vector3d(0, 0, omega)));
        var tree = new FrameTree(root);
        var t = Math.PI / 2 / omega;

        var g = GravityField.For(tree, station, t).Evaluate(Vector3d.Zero, Vector3d.Zero);

        // Inertially gravity points along -x. After a quarter turn the station's +y axis points along inertial -x.
        TestMath.Close(new Vector3d(0, 1, 0) * (gm / 1e6), g.Gravitational, 1e-6);
    }

    [Fact]
    public void Influence_radius_bounds_a_gravity_region()
    {
        var root = new ReferenceFrame("system", null, null, [new PointMass(Vector3d.Zero, 1e6, InfluenceRadius: 100)]);
        var tree = new FrameTree(root);
        var field = GravityField.For(tree, root, 0);

        Assert.NotEqual(Vector3d.Zero, field.Evaluate(new Vector3d(99, 0, 0), Vector3d.Zero).Total);
        Assert.Equal(Vector3d.Zero, field.Evaluate(new Vector3d(101, 0, 0), Vector3d.Zero).Total);
    }

    [Fact]
    public void Mascons_sum_and_need_not_point_at_the_centre()
    {
        var cluster = new MasconCluster(Vector3d.Zero, [new PointMass(new Vector3d(-10, 0, 0), 100), new PointMass(new Vector3d(10, 0, 0), 300)]);
        var at = new Vector3d(0, 10, 0);
        var expected = GravitySource.PointAcceleration(new Vector3d(-10, 0, 0), 100, at) + GravitySource.PointAcceleration(new Vector3d(10, 0, 0), 300, at);

        var g = cluster.AccelerationAt(at);

        TestMath.Close(expected, g, 1e-15);
        Assert.True(g.X > 0, "heavier mascon on +x should pull gravity off-centre");
    }
}
