using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;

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
    public void Reads_spherical_bodies_with_and_without_luminosity()
    {
        var system = SystemDefinition.Parse("""
            { "name": "x", "frames": [ { "id": "s" },
              { "id": "sun", "parent": "s", "body": { "radius": 7e8, "luminosity": 4e26 } },
              { "id": "moon", "parent": "s", "body": { "radius": 1.7e6 } },
              { "id": "ship", "parent": "s" } ] }
            """);
        Assert.Equal(new BodyEntry(7e8, 4e26), system.Entries["sun"].Body);
        Assert.Equal(new BodyEntry(1.7e6), system.Entries["moon"].Body);
        Assert.Null(system.Entries["ship"].Body);
    }

    [Theory]
    [InlineData("""{ "radius": 0 }""")]
    [InlineData("""{ "radius": -1 }""")]
    [InlineData("""{ "radius": 1, "luminosity": -1 }""")]
    public void Rejects_bodies_with_bad_sizes_or_luminosity(string body)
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

    [Fact]
    public void Rejects_missing_parents()
    {
        Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse("""{ "name": "x", "frames": [ { "id": "a", "parent": "nope" } ] }"""));
    }
}
