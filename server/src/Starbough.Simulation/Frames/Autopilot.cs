using Starbough.Simulation.Integration;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>What a ship on autopilot is doing.</summary>
public enum FlightPhase
{
    Docked,
    Undocking,
    Waiting,
    Turning,
    Burning,
    Coasting,
    Approaching,
    Docking,
}

/// <summary>
/// A ship's autopilot at one instant: its <see cref="Phase"/>, the station it is docked at or bound for, when the phase
/// ends and when it will dock (world time, s; infinity while docked).
/// </summary>
public readonly record struct FlightStatus(FlightPhase Phase, string Station, double PhaseEnds, double Arrival);

/// <summary>
/// How a ship docks and flies: its pose docked (<see cref="DockPosition"/> and <see cref="DockOrientation"/>, in any
/// station's axes: every station it serves has the same port), its main engine's <see cref="Thrust"/> (m/s², along
/// its +Y), how far off the port it backs (<see cref="Standoff"/>, along the station's +Z) and the times it takes.
/// </summary>
public sealed record AutopilotSettings(Vector3d DockPosition, Quaterniond DockOrientation)
{
    public double Thrust { get; init; } = 4.9;
    public double Standoff { get; init; } = 150;
    public double UndockTime { get; init; } = 40;
    public double TurnTime { get; init; } = 30;

    /// <summary>Largest acceleration (m/s², roughly) the thrusters use to close on the target after the second burn.</summary>
    public double ApproachAcceleration { get; init; } = 1.0;

    /// <summary>Integration step for the burns and the coast (s).</summary>
    public double Step { get; init; } = 0.5;
}

/// <summary>
/// The motion of a ship that flies itself between stations on circular, coplanar orbits about one body, by Hohmann
/// transfer: back off the port, wait for the window, turn, burn, coast half an orbit (flipping end for end), burn,
/// close on the target and dock. Docked, it rides its station. Relative to its parent, which must be one of the
/// stations; every station is a non-spinning frame on a circular <see cref="KeplerMotion"/> about the same parent
/// (the body). A flight is planned whole when it is ordered (<see cref="SetCourse"/>): the burns and the coast are
/// integrated then, under the body's gravity and the thrust, and sampled smoothly after, so the frame is a pure
/// function of time between orders.
/// </summary>
public sealed record AutopilotMotion : FrameMotion
{
    private readonly ReferenceFrame _home;
    private readonly IReadOnlyDictionary<string, ReferenceFrame> _stations;
    private FlightPlan _plan;

    /// <param name="home">The ship's parent: the station it starts docked at.</param>
    /// <param name="stations">The stations it can fly to (the home station among them).</param>
    /// <param name="gm">The body's gravitational parameter (m³/s²).</param>
    public AutopilotMotion(ReferenceFrame home, IReadOnlyList<ReferenceFrame> stations, double gm, AutopilotSettings settings)
    {
        if (!stations.Contains(home))
        {
            throw new ArgumentException("The ship's parent must be one of its stations");
        }

        foreach (var station in stations)
        {
            if (station.Motion is not KeplerMotion orbit || orbit.AngularVelocity != Vector3d.Zero || !ReferenceEquals(station.Parent, home.Parent) || orbit.Eccentricity > 1e-6)
            {
                throw new ArgumentException($"Station '{station.Id}' must be a non-spinning frame on a circular orbit about the ship's parent's parent");
            }

            if (Math.Abs(orbit.Gm - gm) > 1e-9 * gm)
            {
                throw new ArgumentException($"Station '{station.Id}' orbits a different GM");
            }
        }

        _home = home;
        _stations = stations.ToDictionary(s => s.Id, StringComparer.Ordinal);
        Gm = gm;
        Settings = settings;
        _plan = FlightPlan.DockedAt(home, settings);
    }

    public double Gm { get; }
    public AutopilotSettings Settings { get; }

    /// <summary>The stations it can fly to.</summary>
    public IEnumerable<string> Stations => _stations.Keys;

    public FlightStatus Status(double time) => _plan.Status(time);

    /// <summary>
    /// Plans and starts a flight from where it is docked at <paramref name="now"/> to <paramref name="station"/>.
    /// Returns why not, or null: it must be docked, somewhere else, and the station one of its own.
    /// </summary>
    public string? SetCourse(string station, double now)
    {
        var status = Status(now);
        if (!_stations.TryGetValue(station, out var to))
        {
            return $"No station '{station}'";
        }

        if (status.Phase != FlightPhase.Docked)
        {
            return "Already under way";
        }

        if (status.Station == station)
        {
            return "Already docked there";
        }

        _plan = FlightPlan.Transfer(_stations[status.Station], to, now, Gm, Settings);
        return null;
    }

    public override FrameMotionSample Sample(double time)
    {
        var s = _plan.At(time);
        var home = _home.Motion.Sample(time);
        var q = home.Orientation;
        return new FrameMotionSample(
            q.InverseRotate(s.Position - home.Position),
            q.InverseRotate(s.Velocity - home.Velocity),
            q.InverseRotate(s.Acceleration - home.Acceleration),
            (q.Conjugate() * s.Orientation).Normalized(),
            q.InverseRotate(s.AngularVelocity),
            q.InverseRotate(s.AngularAcceleration));
    }

    /// <summary>The ship's motion in the body's frame (the stations' parent).</summary>
    internal readonly record struct ShipState(Vector3d Position, Vector3d Velocity, Vector3d Acceleration, Quaterniond Orientation, Vector3d AngularVelocity, Vector3d AngularAcceleration);

    private readonly record struct Translation(Vector3d Position, Vector3d Velocity, Vector3d Acceleration);

    /// <summary>One stretch of a flight: where the ship is from <see cref="Start"/> to <see cref="End"/>, in the body's frame.</summary>
    private abstract class Leg(double start, double end, FlightPhase phase)
    {
        public double Start { get; } = start;
        public double End { get; } = end;
        public FlightPhase Phase { get; } = phase;
        public abstract Translation At(double time);
    }

    /// <summary>Docked: riding the station at the port.</summary>
    private sealed class DockedLeg(ReferenceFrame station, Vector3d dock, double start) : Leg(start, double.PositiveInfinity, FlightPhase.Docked)
    {
        public override Translation At(double time)
        {
            var s = station.Motion.Sample(time);
            return new(s.Position + s.Orientation.Rotate(dock), s.Velocity, s.Acceleration);
        }
    }

    /// <summary>
    /// Moving relative to a station (station axes) from one position and velocity to another: a cubic Hermite curve,
    /// on top of the station's own free fall. Holding station when both ends are the same point at rest.
    /// </summary>
    private sealed class RelativeLeg(ReferenceFrame station, double start, double end, FlightPhase phase, Vector3d p0, Vector3d v0, Vector3d p1, Vector3d v1)
        : Leg(start, end, phase)
    {
        public override Translation At(double time)
        {
            var s = station.Motion.Sample(time);
            var (p, v, a) = Hermite(p0, v0, p1, v1, End - Start, time - Start);
            var q = s.Orientation;
            return new(s.Position + q.Rotate(p), s.Velocity + q.Rotate(v), s.Acceleration + q.Rotate(a));
        }
    }

    /// <summary>A stretch of the integrated burns-and-coast arc.</summary>
    private sealed class ArcLeg(Arc arc, double start, double end, FlightPhase phase) : Leg(start, end, phase)
    {
        public override Translation At(double time) => arc.At(time);
    }

    /// <summary>
    /// The ship's path under the body's gravity and its burns, integrated (RK4) at a fixed step from the first burn to
    /// the end of the second; between steps, a cubic Hermite curve through the integrated positions and velocities.
    /// </summary>
    private sealed class Arc
    {
        private readonly double _start, _step, _gm;
        private readonly Func<double, Vector3d> _thrust;
        private readonly Vector3d[] _positions, _velocities;

        public Arc(double start, double end, Vector3d position, Vector3d velocity, double gm, double step, Func<double, Vector3d> thrust)
        {
            _start = start;
            _gm = gm;
            _thrust = thrust;
            var count = (int)Math.Ceiling((end - start) / step);
            _step = (end - start) / count;
            _positions = new Vector3d[count + 1];
            _velocities = new Vector3d[count + 1];
            var state = new KinematicState(position, velocity);
            _positions[0] = position;
            _velocities[0] = velocity;
            for (var i = 0; i < count; i++)
            {
                state = Rk4.Step(state, start + i * _step, _step, (t, x, _) => Gravity(x) + thrust(t));
                _positions[i + 1] = state.Position;
                _velocities[i + 1] = state.Velocity;
            }
        }

        public KinematicState End => new(_positions[^1], _velocities[^1]);

        private Vector3d Gravity(Vector3d x)
        {
            var r = x.Length;
            return x * (-_gm / (r * r * r));
        }

        public Translation At(double time)
        {
            var i = Math.Clamp((int)Math.Floor((time - _start) / _step), 0, _positions.Length - 2);
            var t0 = _start + i * _step;
            var (p, v, _) = Hermite(_positions[i], _velocities[i], _positions[i + 1], _velocities[i + 1], _step, Math.Clamp(time - t0, 0, _step));
            return new(p, v, Gravity(p) + _thrust(time));
        }
    }

    /// <summary>A rest-to-rest turn about a fixed axis (smooth start and stop), or holding an attitude (no angle).</summary>
    private readonly record struct Turn(double Start, double Duration, Quaterniond From, Vector3d Rotation)
    {
        public Quaterniond To => (Quaterniond.FromRotationVector(Rotation) * From).Normalized();
    }

    /// <summary>Position, velocity and acceleration along a cubic Hermite curve over <paramref name="span"/> s, <paramref name="t"/> s in.</summary>
    private static (Vector3d P, Vector3d V, Vector3d A) Hermite(Vector3d p0, Vector3d v0, Vector3d p1, Vector3d v1, double span, double t)
    {
        if (span <= 0)
        {
            return (p1, v1, Vector3d.Zero);
        }

        var u = Math.Clamp(t / span, 0, 1);
        var (u2, u3) = (u * u, u * u * u);
        var m0 = v0 * span;
        var m1 = v1 * span;
        var p = p0 * (2 * u3 - 3 * u2 + 1) + m0 * (u3 - 2 * u2 + u) + p1 * (-2 * u3 + 3 * u2) + m1 * (u3 - u2);
        var v = (p0 * (6 * u2 - 6 * u) + m0 * (3 * u2 - 4 * u + 1) + p1 * (-6 * u2 + 6 * u) + m1 * (3 * u2 - 2 * u)) / span;
        var a = (p0 * (12 * u - 6) + m0 * (6 * u - 4) + p1 * (-12 * u + 6) + m1 * (6 * u - 2)) / (span * span);
        return (p, v, a);
    }

    /// <summary>The rotation vector (axis × angle, angle in [0, π]) of a rotation.</summary>
    private static Vector3d RotationVector(Quaterniond q)
    {
        q = q.Normalized();
        if (q.W < 0)
        {
            q = new Quaterniond(-q.X, -q.Y, -q.Z, -q.W);
        }

        var axis = new Vector3d(q.X, q.Y, q.Z);
        var sin = axis.Length;
        return sin < 1e-12 ? axis * 2 : axis * (2 * Math.Atan2(sin, q.W) / sin);
    }

    /// <summary>A whole flight (or a stay at one station): its legs in time order and its attitude turns.</summary>
    private sealed class FlightPlan(string station, IReadOnlyList<Leg> legs, IReadOnlyList<Turn> turns, double arrival)
    {
        public static FlightPlan DockedAt(ReferenceFrame station, AutopilotSettings s)
        {
            var q = station.Motion.Sample(0).Orientation;
            return new FlightPlan(station.Id, [new DockedLeg(station, s.DockPosition, double.NegativeInfinity)], [new Turn(double.NegativeInfinity, 0, (q * s.DockOrientation).Normalized(), Vector3d.Zero)], double.NegativeInfinity);
        }

        public static FlightPlan Transfer(ReferenceFrame from, ReferenceFrame to, double now, double gm, AutopilotSettings s)
        {
            var origin = (KeplerMotion)from.Motion;
            var target = (KeplerMotion)to.Motion;
            var hohmann = Hohmann.Between(gm, origin.SemiMajorAxis, target.SemiMajorAxis);
            var dock = s.DockPosition;
            var hold = dock + Vector3d.UnitZ * s.Standoff;
            var legs = new List<Leg> { new DockedLeg(from, dock, double.NegativeInfinity) };
            var turns = new List<Turn>();

            // Back off the port and hold station there.
            var undocked = now + s.UndockTime;
            legs.Add(new RelativeLeg(from, now, undocked, FlightPhase.Undocking, dock, Vector3d.Zero, hold, Vector3d.Zero));

            // The window: the first burn's middle, when the target leads by the transfer's lead angle.
            var burn1 = Math.Abs(hohmann.DeltaV1) / s.Thrust;
            var burn2 = Math.Abs(hohmann.DeltaV2) / s.Thrust;
            var earliest = undocked + s.TurnTime + burn1 / 2;
            var a = origin.Sample(earliest);
            var b = target.Sample(earliest);
            var normal = Vector3d.Cross(a.Position, a.Velocity).Normalized();
            var wait = Hohmann.WaitForWindow(Hohmann.Phase(a.Position, b.Position, normal), hohmann.Lead,
                Hohmann.MeanMotion(gm, origin.SemiMajorAxis), Hohmann.MeanMotion(gm, target.SemiMajorAxis));
            var centre1 = earliest + wait;
            var start1 = centre1 - burn1 / 2;
            var end1 = centre1 + burn1 / 2;
            var centre2 = centre1 + hohmann.Time;
            var start2 = centre2 - burn2 / 2;
            var end2 = centre2 + burn2 / 2;
            legs.Add(new RelativeLeg(from, undocked, start1 - s.TurnTime, FlightPhase.Waiting, hold, Vector3d.Zero, hold, Vector3d.Zero));
            legs.Add(new RelativeLeg(from, start1 - s.TurnTime, start1, FlightPhase.Turning, hold, Vector3d.Zero, hold, Vector3d.Zero));

            // Burn along the orbit (against it, inward) at the window, flip end for end, burn the same way at the far side.
            var dockedAttitude = (origin.Sample(now).Orientation * s.DockOrientation).Normalized();
            var direction1 = origin.Sample(centre1).Velocity.Normalized() * Math.Sign(hohmann.DeltaV1);
            var direction2 = -direction1;
            var turn1 = Quaterniond.FromTo(dockedAttitude.Rotate(Vector3d.UnitY), direction1);
            turns.Add(new Turn(start1 - s.TurnTime, s.TurnTime, dockedAttitude, RotationVector(turn1)));
            var burnAttitude = turns[^1].To;
            turns.Add(new Turn(end1, s.TurnTime, burnAttitude, normal * Math.PI));
            var flipped = turns[^1].To;

            var setOff = origin.Sample(start1);
            var arc = new Arc(start1, end2, setOff.Position + setOff.Orientation.Rotate(hold), setOff.Velocity, gm, s.Step,
                t => t >= start1 && t < end1 ? direction1 * s.Thrust : t >= start2 && t < end2 ? direction2 * s.Thrust : Vector3d.Zero);
            legs.Add(new ArcLeg(arc, start1, end1, FlightPhase.Burning));
            legs.Add(new ArcLeg(arc, end1, start2, FlightPhase.Coasting));
            legs.Add(new ArcLeg(arc, start2, end2, FlightPhase.Burning));

            // Close on the target's hold point, matching its motion, turning back to the docking attitude; then dock.
            var there = target.Sample(end2);
            var q = there.Orientation;
            var miss = q.InverseRotate(arc.End.Position - there.Position);
            var drift = q.InverseRotate(arc.End.Velocity - there.Velocity);
            var reach = s.ApproachAcceleration;
            var approach = Math.Max(60, Math.Sqrt(6 * (miss - hold).Length / reach) + 4 * drift.Length / reach);
            var arrived = end2 + approach;
            legs.Add(new RelativeLeg(to, end2, arrived, FlightPhase.Approaching, miss, drift, hold, Vector3d.Zero));
            var targetAttitude = (q * s.DockOrientation).Normalized();
            turns.Add(new Turn(end2, Math.Min(s.TurnTime, approach), flipped, RotationVector(targetAttitude * flipped.Conjugate())));
            var docked = arrived + s.UndockTime;
            legs.Add(new RelativeLeg(to, arrived, docked, FlightPhase.Docking, hold, Vector3d.Zero, dock, Vector3d.Zero));
            legs.Add(new DockedLeg(to, dock, docked));
            return new FlightPlan(to.Id, legs, turns, docked) { Origin = from.Id, Departure = now };
        }

        public string Origin { get; private init; } = station;
        public double Departure { get; private init; } = double.NegativeInfinity;

        private Leg LegAt(double time)
        {
            for (var i = legs.Count - 1; i > 0; i--)
            {
                if (time >= legs[i].Start)
                {
                    return legs[i];
                }
            }

            return legs[0];
        }

        public FlightStatus Status(double time)
        {
            var leg = LegAt(time);
            return leg.Phase == FlightPhase.Docked
                ? new FlightStatus(FlightPhase.Docked, time < Departure ? Origin : station, double.PositiveInfinity, double.PositiveInfinity)
                : new FlightStatus(leg.Phase, station, leg.End, arrival);
        }

        public ShipState At(double time)
        {
            var t = LegAt(time).At(time);
            var turn = turns[0];
            foreach (var candidate in turns)
            {
                if (time >= candidate.Start)
                {
                    turn = candidate;
                }
            }

            var u = turn.Duration > 0 ? Math.Clamp((time - turn.Start) / turn.Duration, 0, 1) : 1;
            var s = 3 * u * u - 2 * u * u * u;
            var moving = turn.Duration > 0 && u > 0 && u < 1;
            var orientation = (Quaterniond.FromRotationVector(turn.Rotation * s) * turn.From).Normalized();
            var spin = moving ? turn.Rotation * (6 * u * (1 - u) / turn.Duration) : Vector3d.Zero;
            var spinUp = moving ? turn.Rotation * ((6 - 12 * u) / (turn.Duration * turn.Duration)) : Vector3d.Zero;
            return new ShipState(t.Position, t.Velocity, t.Acceleration, orientation, spin, spinUp);
        }
    }
}
