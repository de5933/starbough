using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>
/// A frame on rails along a Kepler ellipse about its parent's origin, plus constant spin. The orbit is the one through
/// <see cref="Position"/> with <see cref="Velocity"/> at time 0 about a body of gravitational parameter
/// <see cref="Gm"/>, both in the parent's axes; position, velocity and acceleration (−GM r / r³) are exact at any time
/// (Kepler's equation, solved by Newton's method), so nothing drifts. Bound orbits only.
/// </summary>
public sealed record KeplerMotion : FrameMotion
{
    private readonly double _a, _e, _n, _m0, _b;
    private readonly Vector3d _p, _q;

    public KeplerMotion(Vector3d position, Vector3d velocity, double gm, Quaterniond orientation, Vector3d angularVelocity)
    {
        if (!(gm > 0) || double.IsInfinity(gm))
        {
            throw new ArgumentException("An orbit needs a positive, finite GM about its parent");
        }

        Position = position;
        Velocity = velocity;
        Gm = gm;
        Orientation = orientation;
        AngularVelocity = angularVelocity;

        var r = position.Length;
        var h = Vector3d.Cross(position, velocity);
        if (!(r > 0) || h.Length < 1e-12 * r * velocity.Length || h.Length == 0)
        {
            throw new ArgumentException("An orbit needs a position off the parent's centre and a velocity not along it");
        }

        var energy = velocity.LengthSquared / 2 - gm / r;
        if (!(energy < 0))
        {
            throw new ArgumentException("Only bound (elliptical) orbits are supported: this one escapes");
        }

        _a = -gm / (2 * energy);
        var eccentricity = Vector3d.Cross(velocity, h) * (1 / gm) - position * (1 / r);
        _e = eccentricity.Length;
        var normal = h.Normalized();
        // Periapsis direction; for a circle, where the orbit starts.
        _p = _e > 1e-12 ? eccentricity * (1 / _e) : position * (1 / r);
        _q = Vector3d.Cross(normal, _p);
        _n = Math.Sqrt(gm / (_a * _a * _a));
        _b = _a * Math.Sqrt(1 - _e * _e);
        MeanMotion = normal * _n;

        var nu = Math.Atan2(Vector3d.Dot(position, _q), Vector3d.Dot(position, _p));
        var e0 = Math.Atan2(Math.Sqrt(1 - _e * _e) * Math.Sin(nu), _e + Math.Cos(nu));
        _m0 = e0 - _e * Math.Sin(e0);
    }

    /// <summary>
    /// A circular, prograde orbit through <paramref name="position"/>: clockwise seen from the parent's +Z (the
    /// system's convention: orbital angular momentum along −Z), at speed √(GM/r), level with the parent's XY plane.
    /// </summary>
    public static Vector3d CircularVelocity(Vector3d position, double gm)
    {
        var along = Vector3d.Cross(position, Vector3d.UnitZ);
        if (along.Length < 1e-9 * position.Length)
        {
            throw new ArgumentException("A circular orbit over the parent's pole needs an explicit velocity");
        }

        return along.Normalized() * Math.Sqrt(gm / position.Length);
    }

    public Vector3d Position { get; }
    public Vector3d Velocity { get; }
    public double Gm { get; }
    public Quaterniond Orientation { get; }
    public Vector3d AngularVelocity { get; }

    public double SemiMajorAxis => _a;
    public double Eccentricity => _e;
    public double Period => 2 * Math.PI / _n;

    /// <summary>The orbit's mean angular velocity (along its angular momentum, 2π / period): a tidally locked spin.</summary>
    public Vector3d MeanMotion { get; }

    public override FrameMotionSample Sample(double time)
    {
        var m = _m0 + _n * time;
        m -= 2 * Math.PI * Math.Floor(m / (2 * Math.PI));
        var bigE = SolveKepler(m, _e);
        var (sin, cos) = Math.SinCos(bigE);
        var position = _p * (_a * (cos - _e)) + _q * (_b * sin);
        var rate = _n / (1 - _e * cos); // dE/dt
        var velocity = _p * (-_a * sin * rate) + _q * (_b * cos * rate);
        var r = position.Length;
        var acceleration = position * (-Gm / (r * r * r));
        return new FrameMotionSample(
            position,
            velocity,
            acceleration,
            (Quaterniond.FromRotationVector(AngularVelocity * time) * Orientation).Normalized(),
            AngularVelocity,
            Vector3d.Zero);
    }

    /// <summary>E − e sin E = M, for E (Newton's method from a good start; converges in a few steps for e &lt; 1).</summary>
    public static double SolveKepler(double meanAnomaly, double eccentricity)
    {
        var e = eccentricity;
        var bigE = e < 0.8 ? meanAnomaly : Math.PI;
        for (var i = 0; i < 50; i++)
        {
            var step = (bigE - e * Math.Sin(bigE) - meanAnomaly) / (1 - e * Math.Cos(bigE));
            bigE -= step;
            if (Math.Abs(step) < 1e-15)
            {
                break;
            }
        }

        return bigE;
    }
}
