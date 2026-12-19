using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

public class ShipModelTests
{
    private static readonly ModelLayout Ship = ModelLayout.Load(ContentPaths.Model("ship.glb"));
    private static readonly ModelLayout Ring = ModelLayout.Load(ContentPaths.Model("ring.glb"));
    private static readonly SystemDefinition System = SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "sample.system.json"));

    private static Vector3d InStation(string frame, Vector3d local, double t = 0) =>
        FrameTree.Convert(new KinematicState(local, Vector3d.Zero), System.Frames[frame], System.Frames["station"], t).Position;

    [Fact]
    public void Ship_has_decks_a_ladder_crates_bounds_and_a_dock()
    {
        Assert.True(Ship.Colliders.Count > 20);
        Assert.Equal(["AirlockTube-ladder", "Shaft-ladder"], Ship.Ladders.Select(l => l.Name).Order());
        Assert.Equal(5, Ship.Markers.Count(m => m.Name.StartsWith(ModelLayout.CrateMarkerPrefix, StringComparison.Ordinal)));
        Assert.True(Ship.IsBounded);
        Assert.NotNull(Ship.FindMarker("Dock"));
    }

    [Fact]
    public void Mid_and_top_decks_have_a_window_in_every_side_at_eye_height()
    {
        var windows = Ship.Colliders.Where(c => c.Name.StartsWith("Window", StringComparison.Ordinal)).ToList();
        Assert.Equal(8, windows.Count);
        foreach (var deck in new[] { 0.0, 4.0 })
        {
            var eye = deck + 1.7; // a standing player's eye
            foreach (var outward in new[] { Vector3d.UnitX, -Vector3d.UnitX, Vector3d.UnitZ, -Vector3d.UnitZ })
            {
                var pane = outward * 4.15 + Vector3d.UnitY * eye;
                Assert.Contains(windows, w => w.Contains(pane));
            }
        }
    }

    [Fact]
    public void Hull_walls_are_sealed_round_the_windows()
    {
        // Every point on each wall's mid-plane, from the aft hull to the canopy, is inside a hull panel or a pane.
        for (var y = -4.25; y <= 8.25; y += 0.1)
        {
            for (var u = -4.25; u <= 4.25; u += 0.1)
            {
                foreach (var point in new[] { new Vector3d(4.15, y, u), new Vector3d(-4.15, y, u), new Vector3d(u, y, 4.15), new Vector3d(u, y, -4.15) })
                {
                    Assert.True(Ship.Colliders.Any(c => c.Contains(point)), $"gap in the hull at {point}");
                }
            }
        }
    }

    [Fact]
    public void Docked_ship_port_meets_the_hub_port_on_the_spin_axis()
    {
        var dock = InStation("ship", Ship.FindMarker("Dock")!.Value.Position);
        TestMath.Close(new Vector3d(0, 0, 6.3), dock, 1e-5);

        // Both ports are open on the axis: nothing solid at the joint, in either model.
        foreach (var z in new[] { 6.0, 6.15, 6.3, 6.6, 8.0 })
        {
            var onAxis = new Vector3d(0, 0, z);
            Assert.DoesNotContain(Ring.Colliders, c => c.Contains(onAxis));
            var inShip = FrameTree.Convert(new KinematicState(onAxis, Vector3d.Zero), System.Frames["station"], System.Frames["ship"], 0).Position;
            Assert.DoesNotContain(Ship.Colliders, c => c.Contains(inShip));
        }

        // Off the port, the hub cap is solid.
        Assert.Contains(Ring.Colliders, c => c.Contains(new Vector3d(3, 0, 6.15)));
    }

    [Fact]
    public void Ring_and_docked_ship_bounds_overlap_only_round_the_port()
    {
        bool InShip(Vector3d stationPoint) => Ship.Owns(FrameTree.Convert(new KinematicState(stationPoint, Vector3d.Zero),
            System.Frames["station"], System.Frames["ship"], 0).Position);
        bool InRing(Vector3d stationPoint) => Ring.Owns(stationPoint); // the ring's axes match the station's at t = 0

        Assert.True(InRing(new Vector3d(0, 0, 6.4)) && InShip(new Vector3d(0, 0, 6.4)), "the port joint is in both");
        Assert.True(InRing(new Vector3d(0, 0, 5)) && !InShip(new Vector3d(0, 0, 5)), "the hub is the ring's");
        Assert.True(!InRing(new Vector3d(0, 0, 9)) && InShip(new Vector3d(0, 0, 9)), "the hold is the ship's");
        Assert.True(InRing(new Vector3d(0, 99, 0)), "the deck is the ring's");
        Assert.False(InRing(new Vector3d(0, 0, 30)) || InShip(new Vector3d(0, 0, 30)), "beyond the nose is open space");
    }

    [Fact]
    public void Loose_crates_sit_in_the_hold_clear_of_the_airlock()
    {
        foreach (var crate in Ship.Markers.Where(m => m.Name.StartsWith(ModelLayout.CrateMarkerPrefix, StringComparison.Ordinal)))
        {
            var p = crate.Position;
            Assert.True(Math.Abs(p.X) > 1.6 || Math.Abs(p.Z) > 1.6, $"{crate.Name} would slide straight out of the airlock");
            Assert.DoesNotContain(Ship.Colliders, c => c.Contains(p));
        }
    }
}
