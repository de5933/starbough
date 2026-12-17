using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Integration;

/// <summary>Acceleration as a function of time, position and velocity.</summary>
public delegate Vector3d AccelerationFunction(double time, Vector3d position, Vector3d velocity);

/// <summary>Classic fourth-order Runge–Kutta for second-order motion. Reference integrator for tests and free bodies.</summary>
public static class Rk4
{
    public static KinematicState Step(KinematicState s, double time, double dt, AccelerationFunction a)
    {
        var (x, v) = (s.Position, s.Velocity);
        var h = dt * 0.5;

        var k1v = a(time, x, v);
        var k1x = v;
        var k2v = a(time + h, x + k1x * h, v + k1v * h);
        var k2x = v + k1v * h;
        var k3v = a(time + h, x + k2x * h, v + k2v * h);
        var k3x = v + k2v * h;
        var k4v = a(time + dt, x + k3x * dt, v + k3v * dt);
        var k4x = v + k3v * dt;

        return new KinematicState(
            x + (k1x + 2 * k2x + 2 * k3x + k4x) * (dt / 6),
            v + (k1v + 2 * k2v + 2 * k3v + k4v) * (dt / 6));
    }
}
