using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>
/// A Hohmann transfer between two circular, coplanar orbits of radii r₁ and r₂ about a body of gravitational parameter
/// GM: one burn onto the ellipse that touches both, half an orbit's coast, one burn off it. Δv are along the orbit's
/// direction of motion (negative: retrograde, for a transfer inward).
/// </summary>
/// <param name="DeltaV1">Speed change at departure (m/s): √(GM/r₁)(√(2r₂/(r₁+r₂)) − 1).</param>
/// <param name="DeltaV2">Speed change at arrival (m/s): √(GM/r₂)(1 − √(2r₁/(r₁+r₂))).</param>
/// <param name="Time">Coast from burn to burn (s): half the transfer ellipse's period, π√(a³/GM).</param>
/// <param name="SemiMajorAxis">The transfer ellipse's, (r₁ + r₂) / 2.</param>
/// <param name="Lead">How far ahead of the departure point the target must be at departure (rad, in the direction of motion), so as to meet it: π − n₂·Time.</param>
public readonly record struct HohmannTransfer(double DeltaV1, double DeltaV2, double Time, double SemiMajorAxis, double Lead);

/// <summary>Hohmann transfer arithmetic. Pure functions.</summary>
public static class Hohmann
{
    public static HohmannTransfer Between(double gm, double r1, double r2)
    {
        if (!(gm > 0) || !(r1 > 0) || !(r2 > 0))
        {
            throw new ArgumentException("A transfer needs positive GM and radii");
        }

        var a = (r1 + r2) / 2;
        var dv1 = Math.Sqrt(gm / r1) * (Math.Sqrt(r2 / a) - 1);
        var dv2 = Math.Sqrt(gm / r2) * (1 - Math.Sqrt(r1 / a));
        var time = Math.PI * Math.Sqrt(a * a * a / gm);
        return new HohmannTransfer(dv1, dv2, time, a, Math.PI - MeanMotion(gm, r2) * time);
    }

    /// <summary>Angular rate of a circular orbit of radius <paramref name="r"/> (rad/s).</summary>
    public static double MeanMotion(double gm, double r) => Math.Sqrt(gm / (r * r * r));

    /// <summary>
    /// Seconds until the target, now <paramref name="phase"/> ahead (rad, direction of motion), is
    /// <paramref name="lead"/> ahead (mod 2π), the origin and target going round at <paramref name="originRate"/> and
    /// <paramref name="targetRate"/> (rad/s). At most one synodic period, 2π / |n₂ − n₁|.
    /// </summary>
    public static double WaitForWindow(double phase, double lead, double originRate, double targetRate)
    {
        var k = targetRate - originRate;
        if (Math.Abs(k) < 1e-15)
        {
            throw new ArgumentException("The two orbits go round together: no window");
        }

        var gap = k < 0 ? phase - lead : lead - phase;
        return Wrap(gap) / Math.Abs(k);
    }

    /// <summary>
    /// The angle (rad, in [0, 2π)) from <paramref name="from"/> to <paramref name="to"/>, turning about
    /// <paramref name="normal"/> (right-handed: the orbits' angular momentum, so positive is the direction of motion).
    /// </summary>
    public static double Phase(Vector3d from, Vector3d to, Vector3d normal) =>
        Wrap(Math.Atan2(Vector3d.Dot(Vector3d.Cross(from, to), normal.Normalized()), Vector3d.Dot(from, to)));

    private static double Wrap(double angle)
    {
        var twoPi = 2 * Math.PI;
        var w = angle - twoPi * Math.Floor(angle / twoPi);
        return w >= twoPi ? 0 : w;
    }
}
