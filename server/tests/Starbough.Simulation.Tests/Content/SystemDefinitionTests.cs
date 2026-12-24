using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

public class SystemDefinitionTests
{
    [Fact]
    public void Parses_frames_in_any_order_with_motion_and_gravity_data()
    {
        var system = SystemDefinition.Parse("""
            {
              "name": "Test",
              "frames": [
                { "id": "ring", "parent": "station", "angularVelocity": [0, 0, 0.3], "walkable": true },
                { "id": "station", "parent": "system", "position": [1000, 0, 0] },
                { "id": "system", "gravity": [ { "type": "pointMass", "gm": 3.986e14, "influenceRadius": 1e9 } ] }
              ],
              "spawn": { "frame": "ring", "marker": "Spawn" }
            }
            """);

        Assert.Equal("system", system.Frames.Root.Id);
        Assert.Equal("station", system.Frames["ring"].Parent!.Id);
        Assert.Equal(0.3, system.Frames["ring"].SampleMotion(0).AngularVelocity.Z);
        var source = Assert.IsType<PointMass>(Assert.Single(system.Frames.Root.GravitySources));
        Assert.Equal(1e9, source.InfluenceRadius);
        Assert.True(system.Entries["ring"].Walkable);
    }

    [Fact]
    public void Parses_a_repeating_flight_plan_with_turns()
    {
        var system = SystemDefinition.Parse("""
            {
              "name": "Test",
              "frames": [
                { "id": "system" },
                { "id": "ship", "parent": "system", "position": [0, 0, 10], "motion": { "repeat": true, "segments": [
                  { "duration": 5 },
                  { "duration": 2, "acceleration": [1, 0, 0] },
                  { "duration": 4, "turn": [3.141592653589793, 0, 0] },
                  { "duration": 4, "acceleration": [-1, 0, 0] },
                  { "duration": 4, "turn": [-3.141592653589793, 0, 0] },
                  { "duration": 2, "acceleration": [1, 0, 0] } ] } }
              ]
            }
            """);

        var plan = Assert.IsType<ProfileMotion>(system.Frames["ship"].Motion);
        Assert.True(plan.Repeat);
        Assert.Equal(21, plan.Period, 12);
        Assert.Equal(8, plan.Segments.Count); // each turn is two segments
        Assert.Equal(10, plan.Sample(plan.Period).Position.Z, 9);
    }

    [Fact]
    public void Rejects_a_flight_plan_that_does_not_close_naming_the_frame()
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" }, { "id": "ship", "parent": "s",
              "motion": { "repeat": true, "segments": [ { "duration": 1, "acceleration": [1, 0, 0] } ] } } ] }
            """));
        Assert.Contains("ship", ex.Message);
    }

    [Fact]
    public void Reads_a_sky_filling_in_its_defaults()
    {
        var system = SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" } ],
              "sky": { "stars": 500, "galaxy": [ { "type": "spheroid", "centre": [1, 2, 0], "brightness": 0.1 } ] } }
            """);
        var sky = system.Sky!;
        Assert.Equal(500, sky.Stars);
        Assert.Equal([3500, 7500], sky.StarTemperature);
        Assert.Equal(0.8, sky.Clustered);
        Assert.Equal(1, sky.Saturation);
        var g = Assert.Single(sky.Galaxy!);
        Assert.Equal([1, 2, 0], g.Centre);
        Assert.Equal([0, 0, 1], g.Pole);
        Assert.Equal(1, g.AxisRatio);
        Assert.Equal(5772, g.Temperature);
        Assert.Null(SystemDefinition.Parse("""{ "name": "x", "frames": [ { "id": "s" } ] }""").Sky);
    }

    [Fact]
    public void Reads_a_galaxy_s_disc_filling_in_its_defaults()
    {
        var system = SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" } ],
              "sky": { "galaxy": [ { "type": "disc", "centre": [0, 0.2, -1], "brightness": 0.5, "arms": 2, "pitch": -20 } ] } }
            """);
        var disc = Assert.Single(system.Sky!.Galaxy!);
        Assert.Equal(2, disc.Arms);
        Assert.Equal(-20, disc.Pitch);
        Assert.Equal([1, 0, 0], disc.Axis);
        Assert.Equal(0.3, disc.ScaleLength);
        Assert.Equal(0, disc.Bar);
        Assert.Null(disc.AxisRatio);
    }

    [Theory]
    [InlineData("""{ "stars": -1 }""")]
    [InlineData("""{ "clustered": 1.5 }""")]
    [InlineData("""{ "saturation": -0.5 }""")]
    [InlineData("""{ "starTemperature": [6000, 4000] }""")]
    [InlineData("""{ "galaxy": [ { "type": "cube", "centre": [1, 0, 0], "brightness": 0.1 } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "disc", "centre": [1, 0, 0], "brightness": 0.1 } ] }""")] // in the disc's plane
    [InlineData("""{ "galaxy": [ { "type": "disc", "centre": [0, 0, 1], "brightness": 0.1, "axis": [0, 0, 2] } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "disc", "centre": [0, 0, 1], "brightness": 0.1, "pitch": 0 } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "disc", "centre": [0, 0, 1], "brightness": 0.1, "dust": 1.5 } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "spheroid", "brightness": 0.1 } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "spheroid", "centre": [1, 0, 0] } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "spheroid", "centre": [1, 0, 0], "brightness": 0.1, "axisRatio": 0 } ] }""")]
    [InlineData("""{ "galaxy": [ { "type": "spheroid", "centre": [1, 0, 0], "brightness": 0.1, "pole": [0, 0, 0] } ] }""")]
    public void Rejects_a_malformed_sky(string sky)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse($$"""{ "name": "x", "frames": [ { "id": "s" } ], "sky": {{sky}} }"""));
        Assert.Contains("Sky", ex.Message);
    }

    private const string Colours = "\"colours\": [[0.1, 0.2, 0.3], [0, 0, 0], [1, 1, 1]]";

    [Fact]
    public void Reads_a_body_s_surface_and_ring_filling_in_their_defaults()
    {
        var system = SystemDefinition.Parse($$"""
            { "name": "x", "frames": [ { "id": "s" }, { "id": "p", "parent": "s", "body": { "radius": 100,
              "surface": { "type": "rocky", {{Colours}}, "atmosphere": { "colour": [0, 0, 1] } },
              "ring": { "inner": 150, "outer": 200, "colour": [1, 1, 1] } } } ] }
            """);
        var body = system.Entries["p"].Body!;
        Assert.Equal("rocky", body.Surface!.Type);
        Assert.Equal([0.1, 0.2, 0.3], body.Surface.Colours![0]);
        Assert.Equal((1, 0.5, 0.0, 0.0), (body.Surface.Seed, body.Surface.Detail, body.Surface.Craters, body.Surface.Lights));
        Assert.Null(body.Surface.Day);
        Assert.False(body.Surface.Locked);
        Assert.Equal(0.5, body.Surface.Atmosphere!.Density);
        Assert.Equal((150.0, 200.0, 0.5), (body.Ring!.Inner, body.Ring.Outer, body.Ring.Opacity));
    }

    [Theory]
    [InlineData($$"""
        "surface": { "type": "cheese", {{Colours}} }
        """)]
    [InlineData("""
        "surface": { "type": "rocky" }
        """)]
    [InlineData("""
        "surface": { "type": "rocky", "colours": [[0, 0, 0], [1, 1, 1]] }
        """)]
    [InlineData("""
        "surface": { "type": "rocky", "colours": [[0, 0, 0], [1, 1, 1], [2, 0, 0]] }
        """)]
    [InlineData($$"""
        "surface": { "type": "rocky", {{Colours}}, "craters": 1.5 }
        """)]
    [InlineData($$"""
        "surface": { "type": "rocky", {{Colours}}, "day": 0 }
        """)]
    [InlineData($$"""
        "surface": { "type": "rocky", {{Colours}}, "day": 100, "locked": true }
        """)]
    [InlineData($$"""
        "surface": { "type": "rocky", {{Colours}}, "atmosphere": { "density": 0.5 } }
        """)]
    [InlineData("""
        "ring": { "inner": 50, "outer": 200, "colour": [1, 1, 1] }
        """)] // inside the planet
    [InlineData("""
        "ring": { "inner": 200, "outer": 150, "colour": [1, 1, 1] }
        """)]
    [InlineData("""
        "ring": { "inner": 150, "outer": 200 }
        """)]
    public void Rejects_a_malformed_surface_or_ring_naming_the_frame(string look)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse($$"""{ "name": "x", "frames": [ { "id": "s" }, { "id": "planet", "parent": "s", "body": { "radius": 100, {{look}} } } ] }"""));
        Assert.Contains("planet", ex.Message);
    }

    [Fact]
    public void Rejects_a_locked_surface_with_nothing_to_face()
    {
        Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse($$"""{ "name": "x", "frames": [ { "id": "s", "body": { "radius": 1, "surface": { "type": "rocky", {{Colours}}, "locked": true } } } ] }"""));
    }

    [Fact]
    public void Reads_spherical_bodies_with_and_without_luminosity()
    {
        var system = SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" },
              { "id": "sun", "parent": "s", "body": { "name": "Sol", "radius": 7e8, "luminosity": 4e26, "temperature": 5000 } },
              { "id": "moon", "parent": "s", "body": { "radius": 1.7e6 } },
              { "id": "ship", "parent": "s" } ] }
            """);
        Assert.Equal(new BodyEntry(7e8, 4e26, 5000, "Sol"), system.Entries["sun"].Body);
        Assert.Equal(new BodyEntry(1.7e6), system.Entries["moon"].Body);
        Assert.Null(system.Entries["ship"].Body);
    }

    [Fact]
    public void Reads_a_body_s_surface_colour()
    {
        var system = SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" }, { "id": "rock", "parent": "s", "body": { "radius": 1e6, "colour": [0.36, 0.34, 0.33] } } ] }
            """);
        Assert.Equal([0.36, 0.34, 0.33], system.Entries["rock"].Body!.Colour);
    }

    [Theory]
    [InlineData("""{ "radius": 0 }""")]
    [InlineData("""{ "radius": -1 }""")]
    [InlineData("""{ "radius": 1, "luminosity": -1 }""")]
    [InlineData("""{ "radius": 1, "luminosity": 1, "temperature": 0 }""")]
    [InlineData("""{ "radius": 1, "luminosity": 1, "temperature": -300 }""")]
    [InlineData("""{ "radius": 1, "colour": [0.5, 0.5] }""")]
    [InlineData("""{ "radius": 1, "colour": [0.5, 1.5, 0.5] }""")]
    public void Rejects_bodies_with_bad_sizes_luminosity_temperature_or_colour(string body)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse($$"""
            { "name": "x", "frames": [ { "id": "s" }, { "id": "rock", "parent": "s", "body": {{body}} } ] }
            """));
        Assert.Contains("rock", ex.Message);
    }

    [Fact]
    public void The_sample_system_has_a_sun_at_the_origin_and_the_station_1_AU_out_in_the_orbital_plane()
    {
        var system = SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "sample.system.json"));
        Assert.True(system.Entries["sun"].Body?.Luminosity > 0);
        var station = FrameKinematics.Of(system.Frames["station"], 0).Position;
        Assert.Equal(1.496e11, station.Length, 1e-3);
        Assert.Equal(0, station.Z);
    }

    private static string WithTravelPoints(string points) => $$"""
        {
          "name": "x", "order": 3,
          "frames": [ { "id": "s" }, { "id": "ring", "parent": "s", "walkable": true }, { "id": "rock", "parent": "s" } ],
          "spawn": { "frame": "ring", "marker": "Spawn" },
          "travelPoints": [ {{points}} ]
        }
        """;

    [Fact]
    public void Parses_order_and_travel_points()
    {
        var system = SystemDefinition.Parse(WithTravelPoints("""
            { "id": "deck", "name": "Deck", "frame": "ring", "marker": "Spawn" },
            { "id": "view-2", "name": "View", "frame": "ring", "position": [1, 2, 3], "facing": [0, 1, 0] }
            """));
        Assert.Equal(3, system.Order);
        Assert.Equal(
            [new TravelPointEntry("deck", "Deck", "ring", "Spawn"), new TravelPointEntry("view-2", "View", "ring", null, [1, 2, 3], [0, 1, 0])],
            system.TravelPoints, (a, b) => a.Id == b.Id && a.Name == b.Name && a.Frame == b.Frame && a.Marker == b.Marker
                && (a.Position ?? []).SequenceEqual(b.Position ?? []) && (a.Facing ?? []).SequenceEqual(b.Facing ?? []));
    }

    [Fact]
    public void Order_and_travel_points_are_optional()
    {
        var system = SystemDefinition.Parse("""{ "name": "x", "frames": [ { "id": "s" } ] }""");
        Assert.Null(system.Order);
        Assert.Empty(system.TravelPoints);
    }

    [Theory]
    [InlineData("""{ "id": "Bad Id", "name": "A", "frame": "ring", "marker": "Spawn" }""", "Bad Id")]
    [InlineData("""{ "id": "", "name": "A", "frame": "ring", "marker": "Spawn" }""", "''")]
    [InlineData("""{ "id": "a-very-long-travel-point-identifier-that-is-too-long", "name": "A", "frame": "ring", "marker": "Spawn" }""", "too-long")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn" }, { "id": "a", "name": "B", "frame": "ring", "marker": "Spawn" }""", "duplicate")]
    [InlineData("""{ "id": "a", "name": " ", "frame": "ring", "marker": "Spawn" }""", "name")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "nope", "marker": "Spawn" }""", "nope")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "rock", "position": [0, 0, 0] }""", "not walkable")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring" }""", "exactly one")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn", "position": [0, 0, 0] }""", "exactly one")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "position": [0, 0] }""", "position")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "position": [0, 0, 0], "facing": [0, 0, 0] }""", "facing")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn", "facing": [1, 0] }""", "facing")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn", "faceToward": "nope" }""", "faceToward")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn", "faceToward": "ring" }""", "faceToward")]
    [InlineData("""{ "id": "a", "name": "A", "frame": "ring", "marker": "Spawn", "faceToward": "rock", "facing": [1, 0, 0] }""", "not both")]
    public void Rejects_bad_travel_points_naming_the_file_and_the_point(string points, string expected)
    {
        var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse(WithTravelPoints(points), "test.system.json"));
        Assert.StartsWith("test.system.json: Travel point '", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Load_names_the_file_in_errors()
    {
        var path = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}.system.json");
        File.WriteAllText(path, """{ "name": "x", "frames": [ { "id": "a", "parent": "nope" } ] }""");
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => SystemDefinition.Load(path));
            Assert.StartsWith(Path.GetFileName(path), ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string Planet = """{ "id": "planet", "parent": "s", "gravity": [ { "type": "pointMass", "gm": 4e14 } ] }""";

    private static SystemDefinition WithFrames(string frames) =>
        SystemDefinition.Parse($$"""{ "name": "x", "frames": [ { "id": "s" }, {{Planet}}, {{frames}} ] }""", "test.system.json");

    [Fact]
    public void An_orbit_defaults_to_a_circle_about_the_parents_gravity_clockwise_from_plus_z()
    {
        var system = WithFrames("""{ "id": "moon", "parent": "planet", "position": [1e7, 0, 0], "orbit": {} }""");

        var orbit = Assert.IsType<KeplerMotion>(system.Frames["moon"].Motion);
        Assert.Equal(4e14, orbit.Gm);
        Assert.Equal(0, orbit.Eccentricity, 1e-12);
        Assert.Equal(-Math.Sqrt(4e14 / 1e7), orbit.Velocity.Y, 1e-9);
    }

    [Fact]
    public void An_orbit_takes_a_velocity_gm_orientation_and_spin()
    {
        var system = WithFrames("""
            { "id": "moon", "parent": "planet", "position": [1e7, 0, 0], "velocity": [0, 5000, 100],
              "orientation": [0, 0, 0.6, 0.8], "angularVelocity": [0, 0, 0.01], "orbit": { "gm": 3e14 } }
            """);

        var orbit = Assert.IsType<KeplerMotion>(system.Frames["moon"].Motion);
        Assert.Equal(3e14, orbit.Gm);
        TestMath.Close(new Vector3d(0, 5000, 100), orbit.Velocity, 0);
        Assert.Equal(0.01, orbit.Sample(5).AngularVelocity.Z);
    }

    [Fact]
    public void A_tidally_locked_frame_spins_with_its_parents_orbit()
    {
        var system = WithFrames("""
            { "id": "moon", "parent": "planet", "position": [0, 1e7, 0], "orbit": {} },
            { "id": "ground", "parent": "moon", "tidallyLocked": true }
            """);

        var orbit = (KeplerMotion)system.Frames["moon"].Motion;
        TestMath.Close(orbit.MeanMotion, system.Frames["ground"].SampleMotion(0).AngularVelocity, 1e-18);
        Assert.Equal(-2 * Math.PI / orbit.Period, orbit.MeanMotion.Z, 1e-15);
    }

    [Theory]
    [InlineData("""{ "id": "moon", "parent": "planet", "position": [1e7, 0, 0], "orbit": {}, "acceleration": [1, 0, 0] }""", "acceleration")]
    [InlineData("""{ "id": "moon", "parent": "planet", "position": [0, 0, 1e7], "orbit": {} }""", "pole")]
    [InlineData("""{ "id": "moon", "parent": "planet", "position": [1e7, 0, 0], "velocity": [0, 1e5, 0], "orbit": {} }""", "bound")]
    [InlineData("""{ "id": "moon", "parent": "s", "position": [1e7, 0, 0], "orbit": {} }""", "GM")]
    [InlineData("""{ "id": "ground", "parent": "planet", "tidallyLocked": true }""", "tidally locked")]
    [InlineData("""{ "id": "moon", "parent": "planet", "position": [1e7, 0, 0], "orbit": {} }, { "id": "ground", "parent": "moon", "tidallyLocked": true, "angularVelocity": [0, 0, 1] }""", "angular velocity")]
    public void Rejects_bad_orbits_naming_the_frame(string frames, string expected)
    {
        var ex = Assert.Throws<InvalidDataException>(() => WithFrames(frames));
        Assert.StartsWith("test.system.json: Frame '", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Rejects_missing_parents()
    {
        Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse("""{ "name": "x", "frames": [ { "id": "a", "parent": "nope" } ] }"""));
    }
}
