using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

public class RingModelTests
{
    private static readonly ModelLayout Layout = ModelLayout.Load(ContentPaths.Model("ring.glb"));

    [Fact]
    public void Ring_has_colliders_a_ladder_and_a_spawn()
    {
        Assert.True(Layout.Colliders.Count > 400);
        Assert.Single(Layout.Ladders);
        Assert.NotNull(Layout.FindMarker("Spawn"));
        Assert.True(Layout.IsBounded);
    }

    [Fact]
    public void Floor_segments_have_their_walking_surface_at_the_deck_radius()
    {
        foreach (var floor in Layout.Colliders.Where(c => c.Name.StartsWith("Floor.", StringComparison.Ordinal)))
        {
            // Local +Y points toward the axis; the inner (walking) face is at centre + half height along it.
            var top = floor.Centre + floor.AxisY * floor.HalfExtents.Y;
            Assert.Equal(100, Math.Sqrt(top.X * top.X + top.Y * top.Y), 3);
        }
    }

    [Fact]
    public void Ladder_climbs_toward_the_axis_from_deck_to_hub()
    {
        var ladder = Layout.Ladders[0];
        var outward = -ladder.AxisY;
        TestMath.Close(Vector3d.UnitY, outward, 1e-6); // spoke at 90°
        Vector3d OnClimbLine(double radius) => ladder.Centre + outward * (radius - Vector3d.Dot(ladder.Centre, outward));
        Assert.True(ladder.Contains(OnClimbLine(99.5)), "ladder reaches the deck");
        Assert.True(ladder.Contains(OnClimbLine(11)), "ladder reaches into the hub");
    }

    [Fact]
    public void Spawn_stands_on_the_deck_facing_spinward()
    {
        var spawn = Layout.FindMarker("Spawn")!.Value;
        var r = new Vector3d(spawn.Position.X, spawn.Position.Y, 0);
        Assert.Equal(100, r.Length, 3);
        Assert.Equal(-1, Vector3d.Dot(spawn.Up, r.Normalized()), 6);
        var spinward = Vector3d.Cross(Vector3d.UnitZ, r).Normalized();
        Assert.Equal(1, Vector3d.Dot(spawn.Forward, spinward), 6);
    }
}
