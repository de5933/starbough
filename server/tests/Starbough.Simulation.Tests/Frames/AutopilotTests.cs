using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.Frames;

/// <summary>Hohmann transfers: the arithmetic against textbook values, and the sandbox ship flying one by itself.</summary>
public class AutopilotTests
{
    private const double EarthGm = 3.986004418e14;

    [Fact]
    public void Hohmann_from_low_orbit_to_geostationary_matches_the_vis_viva_equation_and_textbook_figures()
    {
        double r1 = 6678e3, r2 = 42164e3;
        var t = Hohmann.Between(EarthGm, r1, r2);
        var a = (r1 + r2) / 2;
        var perigee = Math.Sqrt(EarthGm * (2 / r1 - 1 / a)); // vis-viva on the transfer ellipse
        var apogee = Math.Sqrt(EarthGm * (2 / r2 - 1 / a));
        Assert.Equal(perigee - Math.Sqrt(EarthGm / r1), t.DeltaV1, 6);
        Assert.Equal(Math.Sqrt(EarthGm / r2) - apogee, t.DeltaV2, 6);
        Assert.Equal(2426, t.DeltaV1, 0); // the familiar 2.43 + 1.47 km/s to geostationary orbit
        Assert.Equal(1467, t.DeltaV2, 0);
        Assert.Equal(Math.PI * Math.Sqrt(Math.Pow(24421e3, 3) / EarthGm), t.Time, 6); // half the transfer ellipse's period: 5.28 h
        Assert.Equal(5.28, t.Time / 3600, 2);
        Assert.Equal(a, t.SemiMajorAxis, 6);

        // The target moves on by n₂·T while the ship coasts half an orbit: they meet opposite the departure point.
        Assert.Equal(Math.PI, t.Lead + Hohmann.MeanMotion(EarthGm, r2) * t.Time, 12);
    }

    [Fact]
    public void Going_down_burns_retrograde_twice_with_the_same_coast()
    {
        var up = Hohmann.Between(EarthGm, 7e6, 9e6);
        var down = Hohmann.Between(EarthGm, 9e6, 7e6);
        Assert.Equal(-up.DeltaV2, down.DeltaV1, 9);
        Assert.Equal(-up.DeltaV1, down.DeltaV2, 9);
        Assert.Equal(up.Time, down.Time, 9);
        Assert.True(down.Lead < 0); // the inner target must trail
    }

    [Fact]
    public void The_window_comes_when_the_phase_has_drifted_to_the_lead()
    {
        // Target slower (outer): the phase falls at n₁ − n₂ = 0.01 rad/s.
        Assert.Equal(20, Hohmann.WaitForWindow(0.7, 0.5, 0.03, 0.02), 9);
        Assert.Equal((0.7 + 2 * Math.PI - 0.9) / 0.01, Hohmann.WaitForWindow(0.7, 0.9, 0.03, 0.02), 9); // just missed: a synodic period less a bit
        // Target faster (inner): the phase rises.
        Assert.Equal(30, Hohmann.WaitForWindow(5.0, 5.3, 0.02, 0.03), 9);
        Assert.Equal((0.05 - 6.2 + 2 * Math.PI) / 0.01, Hohmann.WaitForWindow(6.2, 0.05, 0.02, 0.03), 9); // across 2π
        Assert.Throws<ArgumentException>(() => Hohmann.WaitForWindow(0, 1, 0.01, 0.01));

        var normal = -Vector3d.UnitZ; // clockwise seen from +Z
        Assert.Equal(Math.PI / 2, Hohmann.Phase(Vector3d.UnitX, -Vector3d.UnitY, normal), 12);
        Assert.Equal(3 * Math.PI / 2, Hohmann.Phase(Vector3d.UnitX, Vector3d.UnitY, normal), 12);
    }

    private static SystemDefinition Sandbox() => SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "orbits.system.json"));

    /// <summary>The ship's motion in the planet's frame: its station's sample plus its own.</summary>
    private static (Vector3d Position, Vector3d Velocity, Vector3d Acceleration) InPlanet(SystemDefinition system, double t)
    {
        var station = system.Frames["low-station"].Motion.Sample(t);
        var ship = system.Frames["ship"].Motion.Sample(t);
        return (station.Position + ship.Position, station.Velocity + ship.Velocity, station.Acceleration + ship.Acceleration);
    }

    private static Vector3d Gravity(Vector3d x) => x * (-EarthGm / Math.Pow(x.Length, 3));

    [Fact]
    public void The_sandbox_ship_flies_a_hohmann_transfer_to_the_high_station_and_docks()
    {
        var system = Sandbox();
        var autopilot = (AutopilotMotion)system.Frames["ship"].Motion;
        var settings = autopilot.Settings;
        Assert.Equal(new FlightStatus(FlightPhase.Docked, "low-station", double.PositiveInfinity, double.PositiveInfinity), autopilot.Status(10));
        Assert.Equal("Already docked there", autopilot.SetCourse("low-station", 10));
        Assert.Null(autopilot.SetCourse("high-station", 10));
        Assert.Equal("Already under way", autopilot.SetCourse("low-station", 20));

        // Walk the flight second by second: phases in order, the felt thrust right, nothing jumps.
        var phases = new List<FlightPhase>();
        var previous = InPlanet(system, 10);
        var arrival = autopilot.Status(11).Arrival;
        Assert.InRange(arrival, 10 + 3278, 10 + 3278 + 20347); // at most a synodic period's wait
        double? burnStart = null;
        var approach = 0.0;
        for (var t = 11.0; t < arrival + 60; t += 1)
        {
            var status = autopilot.Status(t);
            if (phases.Count == 0 || phases[^1] != status.Phase)
            {
                phases.Add(status.Phase);
                if (status.Phase == FlightPhase.Burning)
                {
                    burnStart ??= t;
                }

                if (status.Phase == FlightPhase.Approaching)
                {
                    approach = status.PhaseEnds - t;
                }
            }

            var now = InPlanet(system, t);
            Assert.True((now.Position - previous.Position - (now.Velocity + previous.Velocity) * 0.5).Length < 1.0, $"jump at {t}"); // a thrust step mid-second costs up to thrust / 8
            var felt = (now.Acceleration - Gravity(now.Position)).Length;
            if (status.Phase == FlightPhase.Burning)
            {
                Assert.Equal(settings.Thrust, felt, 3);
            }
            else if (status.Phase == FlightPhase.Coasting)
            {
                Assert.True(felt < 1e-6, $"coasting at {t} feels {felt}");
            }

            previous = now;
        }

        Assert.Equal(
            [FlightPhase.Undocking, FlightPhase.Waiting, FlightPhase.Turning, FlightPhase.Burning, FlightPhase.Coasting, FlightPhase.Burning, FlightPhase.Approaching, FlightPhase.Docking, FlightPhase.Docked],
            phases);
        Assert.Equal("high-station", autopilot.Status(arrival + 1).Station);
        Assert.InRange(approach, 60, 300); // the burns leave it close: thrusters take it the rest of the way in minutes

        // The first burn falls in the window: the high station then leads by the transfer's lead angle.
        var transfer = Hohmann.Between(EarthGm, 6.771e6, 8.371e6);
        var centre = burnStart!.Value + transfer.DeltaV1 / settings.Thrust / 2;
        var low = system.Frames["low-station"].Motion.Sample(centre);
        var high = system.Frames["high-station"].Motion.Sample(centre);
        Assert.Equal(transfer.Lead, Hohmann.Phase(low.Position, high.Position, -Vector3d.UnitZ), 2);

        // Mid-coast it is on the transfer ellipse (vis-viva energy), between the two orbits.
        var mid = InPlanet(system, centre + transfer.Time / 2);
        var energy = mid.Velocity.LengthSquared / 2 - EarthGm / mid.Position.Length;
        Assert.Equal(-EarthGm / (2 * transfer.SemiMajorAxis), energy, -EarthGm / (2 * transfer.SemiMajorAxis) * -0.005);
        Assert.InRange(mid.Position.Length, 6.771e6, 8.371e6);

        // Docked at the high station's port, at rest there, as it was at the low one's.
        var docked = InPlanet(system, arrival + 100);
        var at = system.Frames["high-station"].Motion.Sample(arrival + 100);
        TestMath.Close(settings.DockPosition, docked.Position - at.Position, 1e-6);
        TestMath.Close(Vector3d.Zero, docked.Velocity - at.Velocity, 1e-9);
        var attitude = FrameKinematics.Of(system.Frames["ship"], arrival + 100).Orientation;
        Assert.True(Math.Abs(Dot(attitude, settings.DockOrientation)) > 1 - 1e-9);

        // And back again.
        Assert.Null(autopilot.SetCourse("low-station", arrival + 200));
        var home = autopilot.Status(arrival + 201).Arrival;
        var back = system.Frames["ship"].Motion.Sample(home + 1);
        TestMath.Close(settings.DockPosition, back.Position, 1e-6);
        Assert.Equal(FlightPhase.Docked, autopilot.Status(home + 1).Phase);
        Assert.Equal("low-station", autopilot.Status(home + 1).Station);
    }

    private static double Dot(Quaterniond a, Quaterniond b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

    [Fact]
    public void Only_the_pilot_sets_the_course_and_the_crew_feel_the_burn()
    {
        var system = Sandbox();
        using var world = new GameWorld(system, model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));
        var pilot = ModelLayout.Load(Path.Combine(ContentPaths.Root(), "models", "ship.glb")).Seats.Single(s => s.Name == ModelLayout.PilotSeatPrefix);
        var settings = new CharacterSettings();
        world.AddPlayer("p", pilot.Position + pilot.Forward * 1.2 + pilot.Up * (settings.Height / 2 + 0.02 - 0.45), "ship");
        Assert.Equal("Sit in a ship's pilot's seat to set a course", world.SetCourse("p", "high-station"));
        Assert.DoesNotContain(world.Autopilots(), a => a.Status.Phase != FlightPhase.Docked);

        const double dt = 1.0 / 60;
        for (var i = 0; i < 60; i++)
        {
            world.Step(dt);
        }

        var me = world.Snapshot().Single(e => e.Id == "p");
        var eye = me.Position + me.Player!.Up * me.Player.EyeOffset;
        world.SetInput("p", CharacterInput.None with { Interact = true, View = (Seating.AimPoint(pilot.Position, pilot.Up) - eye).Normalized() });
        world.Step(dt);
        Assert.Equal("ship", world.Snapshot().Single(e => e.Id == "p").Player!.Piloting);
        Assert.Null(world.SetCourse("p", "high-station"));
        Assert.Equal(FlightPhase.Undocking, world.Autopilots().Single().Status.Phase);
        Assert.Equal("high-station", world.Autopilots().Single().Status.Station);
    }
}
