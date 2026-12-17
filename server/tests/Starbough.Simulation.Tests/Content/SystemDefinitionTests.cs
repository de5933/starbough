using Starbough.Simulation.Content;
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
    public void Rejects_missing_parents()
    {
        Assert.Throws<InvalidDataException>(() => SystemDefinition.Parse("""{ "name": "x", "frames": [ { "id": "a", "parent": "nope" } ] }"""));
    }
}
