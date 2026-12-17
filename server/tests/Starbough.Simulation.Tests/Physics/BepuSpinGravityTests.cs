using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.Physics;
using Starbough.Simulation.Tests.Gravity;

namespace Starbough.Simulation.Tests.Physics;

/// <summary>
/// Confirms BepuPhysics fits: per-body apparent gravity (centrifugal + Coriolis) applied in the pose
/// integrator, in single precision inside the ring's local space, reproduces the analytic drop.
/// </summary>
public class BepuSpinGravityTests
{
    private const double Radius = 100, Omega = 0.31321, Dt = 1.0 / 60;

    private static GravityField RingField()
    {
        var root = new ReferenceFrame("system", null);
        var ring = new ReferenceFrame("ring", root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, Omega)));
        return GravityField.For(new FrameTree(root), ring, 0);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(10.0)]
    public void Free_fall_in_bepu_matches_analytic_coriolis_deflection(double height)
    {
        using var space = new FramePhysicsSpace([]) { Gravity = RingField() };
        var r0 = Radius - height;
        var ball = space.AddSphere(new Vector3d(r0, 0, 0), Vector3d.Zero, 0.1, 1);

        var t = 0.0;
        Vector3d previous = new(r0, 0, 0), current = previous;
        while (Planar(current) < Radius)
        {
            previous = current;
            space.Step(Dt);
            t += Dt;
            current = space.GetState(ball).Position;
        }

        // Interpolate the crossing within the last tick.
        var f = (Radius - Planar(previous)) / (Planar(current) - Planar(previous));
        var landing = previous + (current - previous) * f;
        var landTime = t - Dt + f * Dt;
        var (expectedTime, expectedArc) = CoriolisDropTests.AnalyticLanding(Radius, r0, Omega);

        Assert.InRange(landTime, expectedTime - 0.01, expectedTime + 0.01);
        var arc = -Math.Atan2(landing.Y, landing.X) * Radius;
        Assert.InRange(arc, expectedArc * 0.97, expectedArc * 1.03);
    }

    [Fact]
    public void Crate_dropped_in_the_ring_lands_on_the_deck_antispinward_of_the_plumb_line()
    {
        // A crate rather than a ball: the deck is flat box segments, and a ball would roll off the
        // middle of each one. A crate stays near where it lands.
        var layout = ModelLayout.Load(ContentPaths.Model("ring.glb"));
        using var space = new FramePhysicsSpace(layout.Colliders) { Gravity = RingField() };
        const double size = 0.2, height = 2;
        var crate = space.AddBox(new Vector3d(Radius - height, 0, 0), Quaterniond.Identity, Vector3d.Zero, new Vector3d(size, size, size), 1);

        for (var i = 0; i < 180; i++)
        {
            space.Step(Dt);
        }

        var (p, v, _) = space.GetState(crate);
        var (_, expectedArc) = CoriolisDropTests.AnalyticLanding(Radius - size / 2, Radius - height, Omega);
        var arc = -Math.Atan2(p.Y, p.X) * Radius;

        Assert.InRange(Planar(p), Radius - size / 2 - 0.01, Radius - size / 2 + 0.01);
        Assert.InRange(arc, expectedArc * 0.9, expectedArc + 0.15); // lands, then slides a little
        Assert.True(v.Length < 0.05, $"crate should be at rest, speed {v.Length}");
    }

    private static double Planar(Vector3d p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);
}
