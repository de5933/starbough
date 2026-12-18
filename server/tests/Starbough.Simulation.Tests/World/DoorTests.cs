using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>Sliding doors and airlocks: the rules, and working Ereshkigal's airlock and the ship's by hand.</summary>
public class DoorTests
{
    private const double Dt = 1.0 / 60;
    private const string Site = "ereshkigal-site";

    private static readonly OrientedBox Doorway = new("Door", new Vector3d(1, 2, 3), Quaterniond.FromAxisAngle(Vector3d.UnitY, Math.PI / 2), new Vector3d(2, 1.5, 0.1));

    [Fact]
    public void A_door_slides_along_its_local_x_by_its_width_at_a_steady_pace()
    {
        // Turned a quarter about +Y, its local +X is the frame's −Z.
        TestMath.Close(new Vector3d(0, 0, -4), DoorRules.Slide(Doorway), 1e-12);
        Assert.Equal(0.5, DoorRules.Advance(0, true, DoorRules.TravelTime / 2), 12);
        Assert.Equal(1, DoorRules.Advance(0.9, true, 1));
        Assert.Equal(0, DoorRules.Advance(0.1, false, 1));
        Assert.Equal(0.25, DoorRules.Advance(0.5, false, 0.5, travelTime: 2), 12);
    }

    [Fact]
    public void Airlock_doors_are_grouped_by_the_name_between_the_prefix_and_the_next_dot()
    {
        Assert.Equal("Airlock.Ship", DoorRules.AirlockOf("Airlock.Ship.Inner"));
        Assert.Equal("Airlock.Site", DoorRules.AirlockOf("Airlock.Site.Outer"));
        Assert.Null(DoorRules.AirlockOf("Airlock.Lonely"));
        Assert.Null(DoorRules.AirlockOf("Door.Galley"));
    }

    [Fact]
    public void Interact_closes_an_open_door_and_opens_a_shut_one_unless_its_airlock_forbids()
    {
        Assert.Equal(DoorAction.Close, DoorRules.Action(true, 0.3, false, null, 0, "A", 10));
        Assert.Equal(DoorAction.Open, DoorRules.Action(false, 0.3, true, null, 0, "A", 10)); // closing: open it again
        Assert.Equal(DoorAction.Open, DoorRules.Action(false, 0, true, null, 0, "A", 10));
        Assert.Equal(DoorAction.OtherDoorOpen, DoorRules.Action(false, 0, false, null, 0, "A", 10));
        Assert.Equal(DoorAction.Cycling, DoorRules.Action(false, 0, true, "B", 8, "A", 10, cycleTime: 4));
        Assert.Equal(DoorAction.Open, DoorRules.Action(false, 0, true, "B", 6, "A", 10, cycleTime: 4));
        Assert.Equal(DoorAction.Open, DoorRules.Action(false, 0, true, "A", 9, "A", 10, cycleTime: 4)); // the same door again
        Assert.Equal("Airlock cycling: 3 s", DoorRules.Prompt(DoorAction.Cycling, true, 2.2));
        Assert.Equal("Open door", DoorRules.Prompt(DoorAction.Open, false));
        Assert.Equal("Close airlock door", DoorRules.Prompt(DoorAction.Close, true));
    }

    [Fact]
    public void A_ray_meets_a_doorway_where_it_enters_the_box()
    {
        // The doorway's thin side faces ±X (its local Z): a ray along −X from x = 5 enters at x = 1.1.
        Assert.Equal(3.9, DoorRules.RayHit(Doorway, new Vector3d(5, 2, 3), -Vector3d.UnitX, 10)!.Value, 12);
        Assert.Null(DoorRules.RayHit(Doorway, new Vector3d(5, 2, 3), -Vector3d.UnitX, 3.8)); // out of reach
        Assert.Null(DoorRules.RayHit(Doorway, new Vector3d(5, 2, 3), Vector3d.UnitX, 10)); // facing away
        Assert.Null(DoorRules.RayHit(Doorway, new Vector3d(5, 4, 3), -Vector3d.UnitX, 10)); // above it
        Assert.Equal(0, DoorRules.RayHit(Doorway, new Vector3d(1, 2, 3.5), Vector3d.UnitY, 10)); // inside
        var slanted = new Vector3d(-1, 0, 1).Normalized();
        Assert.Equal(Math.Sqrt(2) * 3.9, DoorRules.RayHit(Doorway, new Vector3d(5, 2, -0.9), slanted, 10)!.Value, 9);
    }

    [Fact]
    public void A_body_in_the_doorway_obstructs_it()
    {
        Assert.True(DoorRules.Obstructs(Doorway, new Vector3d(1.3, 2, 3), 0.3));
        Assert.True(DoorRules.Obstructs(Doorway, new Vector3d(1.4, 2, 4.9), 0.3));
        Assert.False(DoorRules.Obstructs(Doorway, new Vector3d(1.5, 2, 3), 0.3));
        Assert.False(DoorRules.Obstructs(Doorway, new Vector3d(1, 2, 5.5), 0.3));
    }

    [Fact]
    public void The_ship_and_the_settlement_have_an_airlock_of_two_doors()
    {
        var ship = ModelLayout.Load(Path.Combine(ContentPaths.Root(), "models", "ship.glb"));
        Assert.Equal(["Airlock.Ship.Inner", "Airlock.Ship.Outer"], ship.Doors.Select(d => d.Name).Order());
        var site = ModelLayout.Load(Path.Combine(ContentPaths.Root(), "models", "ereshkigal-site.glb"));
        Assert.Equal(["Airlock.Site.Inner", "Airlock.Site.Outer"], site.Doors.Select(d => d.Name).Order());
        Assert.DoesNotContain(site.Colliders, c => c.Name.Contains("Airlock"));
    }

    private static GameWorld Enlil() =>
        new(SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "enlil.system.json")),
            model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));

    private static EntityState State(GameWorld world) => world.Snapshot().Single(e => e.Id == "p");
    private static Player Player(GameWorld world) => world.Entities.OfType<Player>().Single();
    private static Door Door(GameWorld world, string id) => world.Doors.Single(d => d.Id == id);

    private static void Run(GameWorld world, double seconds, CharacterInput input)
    {
        for (var i = 0; i < (int)Math.Round(seconds / Dt); i++)
        {
            world.SetInput("p", input);
            world.Step(Dt);
        }
    }

    /// <summary>Walks along <paramref name="view"/> until <paramref name="done"/> or the time is up; returns the time taken.</summary>
    private static double WalkUntil(GameWorld world, Vector3d view, Func<EntityState, bool> done, double limit = 30)
    {
        var t = 0.0;
        while (t < limit && !done(State(world)))
        {
            world.SetInput("p", CharacterInput.None with { Forward = 1, View = view });
            world.Step(Dt);
            t += Dt;
        }

        return t;
    }

    /// <summary>Looks along <paramref name="view"/> for a moment (the prompt follows the view), then presses interact.</summary>
    private static string? Interact(GameWorld world, Vector3d view)
    {
        Run(world, 0.1, CharacterInput.None with { View = view });
        var prompt = Player(world).Interaction;
        world.SetInput("p", CharacterInput.None with { View = view, Interact = true });
        world.Step(Dt);
        return prompt;
    }

    [Fact]
    public void Walking_in_from_the_pad_takes_you_through_the_settlements_airlock_by_hand()
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "ereshkigal-pad"));
        var south = Vector3d.UnitZ;
        var north = -Vector3d.UnitZ;
        var outer = Door(world, "Airlock.Site.Outer");
        var inner = Door(world, "Airlock.Site.Inner");
        Assert.All(world.Doors, d => Assert.Equal(0, d.Open));

        // The shut outer door stops you.
        WalkUntil(world, south, _ => false, 50);
        var stopped = State(world);
        Assert.Equal(Site, stopped.Frame);
        Assert.InRange(stopped.Position.Z, outer.Closed.Centre.Z - 1, outer.Closed.Centre.Z - outer.Closed.HalfExtents.Z - 0.25);

        Assert.Equal("Open airlock door", Interact(world, south));
        Assert.True(outer.Opening);
        Run(world, DoorRules.TravelTime + 0.1, CharacterInput.None with { View = south });
        Assert.Equal(1, outer.Open);
        Assert.Equal(1, world.DoorStates().Single(d => d.Id == outer.Id && d.Frame == Site).Open);

        // Into the chamber; the inner door will not open while the outer one is open.
        WalkUntil(world, south, s => s.Position.Z > outer.Closed.Centre.Z + 1.2);
        Run(world, 0.5, CharacterInput.None with { View = south });
        Assert.Equal("Close airlock door", Interact(world, north));
        Run(world, DoorRules.TravelTime + 0.1, CharacterInput.None with { View = north });
        Assert.True(outer.Shut);

        WalkUntil(world, south, _ => false, 3.5);
        var atInner = State(world);
        Assert.InRange(atInner.Position.Z, inner.Closed.Centre.Z - 1, inner.Closed.Centre.Z - inner.Closed.HalfExtents.Z - 0.25);
        Run(world, 0.1, CharacterInput.None with { View = south });
        Assert.StartsWith("Airlock cycling", Player(world).Interaction);
        Interact(world, south);
        Assert.True(inner.Shut); // still cycling: nothing happens

        Run(world, DoorRules.CycleTime, CharacterInput.None with { View = south });
        Assert.Equal("Open airlock door", Interact(world, south));
        Run(world, DoorRules.TravelTime + 0.1, CharacterInput.None with { View = south });
        Assert.Equal(1, inner.Open);

        // Now the outer door is the one that waits.
        WalkUntil(world, north, s => s.Position.Z < outer.Closed.Centre.Z + 1.5);
        Run(world, 0.5, CharacterInput.None with { View = north });
        Assert.Equal("Airlock: close the other door first", Player(world).Interaction);

        WalkUntil(world, south, s => s.Position.Z > 32);
        var s = State(world);
        Assert.InRange(s.Position.Y, -8.5, -7); // on the hall's floor
        Assert.True(s.Player!.Grounded);
    }

    [Fact]
    public void A_closing_door_waits_for_whoever_stands_in_it()
    {
        using var world = Enlil();
        var outer = Door(world, "Airlock.Site.Outer");
        var c = outer.Closed.Centre;
        world.AddPlayer("p", new Vector3d(c.X, -8.5 + 0.92, c.Z - 2), Site);
        Run(world, 1, CharacterInput.None with { View = Vector3d.UnitZ });
        Interact(world, Vector3d.UnitZ);
        Run(world, DoorRules.TravelTime + 0.1, CharacterInput.None with { View = Vector3d.UnitZ });
        Assert.Equal(1, outer.Open);

        // Step into the doorway and close it from there: it stays open until you step out.
        WalkUntil(world, Vector3d.UnitZ, s => s.Position.Z > c.Z - 0.05);
        Run(world, 0.3, CharacterInput.None with { View = Vector3d.UnitZ });
        world.SetInput("p", CharacterInput.None with { View = -Vector3d.UnitZ, Interact = true });
        world.Step(Dt);
        Assert.False(outer.Opening);
        Run(world, 2, CharacterInput.None with { View = -Vector3d.UnitZ });
        Assert.Equal(1, outer.Open);

        WalkUntil(world, Vector3d.UnitZ, s => s.Position.Z > c.Z + 1);
        Run(world, DoorRules.TravelTime + 0.5, CharacterInput.None with { View = Vector3d.UnitZ });
        Assert.True(outer.Shut);
    }

    [Fact]
    public void The_docked_ships_outer_door_can_be_worked_from_the_station()
    {
        using var world = new GameWorld(SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "sample.system.json")),
            model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));
        var outer = Door(world, "Airlock.Ship.Outer");
        Assert.Equal("ship", outer.Frame.Id);

        // Floating in the ring's hub on the axis, 1.5 m below the docking port (ship +Y = station +Z), looking up through it.
        var dock = ModelLayout.Load(Path.Combine(ContentPaths.Root(), "models", "ship.glb")).FindMarker("Dock")!.Value;
        var port = FrameTree.Convert(new KinematicState(dock.Position, Vector3d.Zero), world.System.Frames["ship"], world.System.Frames["ring"], world.Time).Position;
        world.AddPlayer("p", port - Vector3d.UnitZ * 1.5, "ring");
        world.Step(Dt);
        Assert.Equal("ring", State(world).Frame);
        Assert.Equal("Open airlock door", Interact(world, Vector3d.UnitZ));
        Run(world, DoorRules.TravelTime + 0.1, CharacterInput.None with { View = Vector3d.UnitZ });
        Assert.Equal(1, outer.Open);
    }
}
