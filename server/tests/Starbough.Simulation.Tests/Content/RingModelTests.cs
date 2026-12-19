using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

public class RingModelTests
{
    private static readonly ModelLayout Layout = ModelLayout.Load(ContentPaths.Model("ring.glb"));

    [Fact]
    public void Ring_has_colliders_two_ladders_and_a_spawn()
    {
        Assert.True(Layout.Colliders.Count > 400);
        Assert.Equal(["Spoke-ladder", "Port-ladder"], Layout.Ladders.Select(l => l.Name));
        Assert.NotNull(Layout.FindMarker("Spawn"));
        Assert.True(Layout.IsBounded);
    }

    [Fact]
    public void Floor_segments_have_their_walking_surface_at_the_deck_radius()
    {
        foreach (var floor in Layout.Colliders.Where(c => c.Name.StartsWith("Floor.", StringComparison.Ordinal)))
        {
            // Local +Y points toward the axis; the inner (walking) face is at centre + half height along it,
            // in a plane 100 m from the axis (pieces round a floor window sit off the segment's centre line).
            var top = floor.Centre + floor.AxisY * floor.HalfExtents.Y;
            Assert.Equal(100, -Vector3d.Dot(top, floor.AxisY), 3);
        }
    }

    /// <summary>
    /// Points round the ring, between the 3° segment seams (the chord-shaped segments leave a sliver of wedge
    /// right at each seam, below the walking surface; a missing panel is metres wide, so this still finds one).
    /// </summary>
    private static IEnumerable<Vector3d> RingPoints(double radius, double z, double stepDegrees = 0.5)
    {
        for (var deg = stepDegrees / 2; deg < 360; deg += stepDegrees)
        {
            var a = deg * Math.PI / 180;
            yield return new Vector3d(radius * Math.Cos(a), radius * Math.Sin(a), z);
        }
    }

    [Fact]
    public void Side_walls_have_windows_at_eye_height_and_no_gaps()
    {
        var walls = Layout.Colliders.Where(c => c.Name.StartsWith("Wall", StringComparison.Ordinal) || c.Name.StartsWith("Window", StringComparison.Ordinal)).ToList();
        var windows = walls.Where(c => c.Name.StartsWith("Window", StringComparison.Ordinal)).ToList();
        Assert.Equal(60, windows.Count); // every fourth of 120 segments, both walls
        foreach (var w in windows)
        {
            // A standing player's eye, 1.7 m above the deck (radius 98.3), is level with the pane.
            var radial = new Vector3d(w.Centre.X, w.Centre.Y, 0);
            Assert.True(w.Contains(radial.Normalized() * 98.3 + Vector3d.UnitZ * w.Centre.Z), $"{w.Name} is not at eye height");
            Assert.Equal(6.15, Math.Abs(w.Centre.Z), 3); // in the side walls
        }

        foreach (var z in new[] { -6.15, 6.15 })
        {
            for (var r = 94.8; r <= 100.2; r += 0.1)
            {
                foreach (var point in RingPoints(r, z))
                {
                    Assert.True(walls.Any(c => c.Contains(point)), $"gap in the wall at {point}");
                }
            }
        }
    }

    [Fact]
    public void Deck_has_four_glass_floor_panes_one_between_spawn_and_spoke_and_no_gaps()
    {
        var floor = Layout.Colliders.Where(c => c.Name.StartsWith("Floor", StringComparison.Ordinal)).ToList();
        var panes = floor.Where(c => c.Name.StartsWith("FloorWindow", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, panes.Count);
        foreach (var pane in panes)
        {
            Assert.Equal(100, -Vector3d.Dot(pane.Centre + pane.AxisY * pane.HalfExtents.Y, pane.AxisY), 3); // flush with the deck
        }

        // Between the spawn (84°) and the spoke (90°).
        var angles = panes.Select(p => Math.Atan2(p.Centre.Y, p.Centre.X) * 180 / Math.PI).ToList();
        Assert.Contains(angles, a => a > 84 && a < 90);

        for (var z = -6.2; z <= 6.2; z += 0.1)
        {
            foreach (var point in RingPoints(100.3, z))
            {
                Assert.True(floor.Any(c => c.Contains(point)), $"gap in the floor at {point}");
            }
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
    public void Port_ladder_climbs_the_north_cap_from_the_hub_floor_to_the_port_on_the_axis()
    {
        var ladder = Layout.Ladders.Single(l => l.Name == "Port-ladder");
        TestMath.Close(-Vector3d.UnitY, ladder.AxisY, 1e-6); // toward the axis, in line with the spoke
        TestMath.Close(Vector3d.UnitZ, ladder.AxisX, 1e-6); // rungs on the north cap
        Vector3d OnClimbLine(double radius) => new(ladder.Centre.X, radius, ladder.Centre.Z);
        Assert.True(ladder.Contains(OnClimbLine(11.1)), "ladder reaches a player standing on the hub floor");
        Assert.True(ladder.Contains(OnClimbLine(0.3)), "ladder reaches the port");
        Assert.False(ladder.Contains(OnClimbLine(0)), "ladder ends just short of the axis");
        Assert.InRange(ladder.Centre.Z, 5, 5.9); // in front of the cap at z = 6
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
