using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Integration;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Gravity;

/// <summary>
/// A ball released at rest (relative to the ring) at radius r0 flies in a straight line inertially,
/// tangent at speed ω r0. It reaches the floor at radius R after t = √(R² − r0²) / (ω r0), having
/// swept angle atan(ω t) while the floor swept ω t. So it lands R (ω t − atan(ω t)) antispinward
/// of the point directly below the release point.
/// </summary>
public class CoriolisDropTests
{
    public static (double Time, double Arc) AnalyticLanding(double radius, double releaseRadius, double omega)
    {
        var t = Math.Sqrt(radius * radius - releaseRadius * releaseRadius) / (omega * releaseRadius);
        return (t, radius * (omega * t - Math.Atan(omega * t)));
    }

    [Theory]
    [InlineData(100.0, 0.31321, 1.5)]
    [InlineData(100.0, 0.31321, 5.0)]
    [InlineData(100.0, 0.31321, 50.0)]
    [InlineData(250.0, 0.2, 2.0)]
    public void Dropped_object_deflection_matches_analytic_prediction(double radius, double omega, double height)
    {
        var root = new ReferenceFrame("system", null);
        var ring = new ReferenceFrame("ring", root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, omega)));
        var field = GravityField.For(new FrameTree(root), ring, 0); // constant spin: field is time-invariant
        Vector3d Accel(double _, Vector3d x, Vector3d v) => field.Evaluate(x, v).Total;

        var r0 = radius - height;
        var state = new KinematicState(new Vector3d(r0, 0, 0), Vector3d.Zero);
        var (landTime, landState) = IntegrateToRadius(state, radius, 1e-3, Accel);

        var (expectedTime, expectedArc) = AnalyticLanding(radius, r0, omega);
        var landAngle = Math.Atan2(landState.Position.Y, landState.Position.X);

        Assert.Equal(expectedTime, landTime, 8);
        Assert.Equal(-expectedArc, landAngle * radius, 6); // negative angle: antispinward
        Assert.Equal(0, landState.Position.Z, 12);
    }

    [Fact]
    public void Small_drop_deflection_approaches_the_textbook_first_order_formula()
    {
        // For h ≪ R the exact result tends to the familiar d ≈ ⅓ ω g t³ with g = ω² R and t = √(2h/g).
        const double radius = 100, omega = 0.31321, h = 0.5;
        var g = omega * omega * radius;
        var t = Math.Sqrt(2 * h / g);
        var (_, arc) = AnalyticLanding(radius, radius - h, omega);

        var firstOrder = omega * g * t * t * t / 3;
        Assert.InRange(arc / firstOrder, 0.99, 1.01);
    }

    private static (double Time, KinematicState State) IntegrateToRadius(KinematicState s, double radius, double dt, AccelerationFunction a)
    {
        var t = 0.0;
        while (true)
        {
            var next = Rk4.Step(s, t, dt, a);
            if (Planar(next.Position) >= radius)
            {
                // Bisect the final step for the exact crossing.
                double lo = 0, hi = dt;
                for (var i = 0; i < 60; i++)
                {
                    var mid = 0.5 * (lo + hi);
                    if (Planar(Rk4.Step(s, t, mid, a).Position) >= radius) hi = mid; else lo = mid;
                }

                return (t + hi, Rk4.Step(s, t, hi, a));
            }

            s = next;
            t += dt;
        }
    }

    private static double Planar(Vector3d p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);
}
