using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>
/// The sample ship: docked at t &lt; 120 s, burning out at 4.9 m/s² from 120 s to 140 s, flipping until 150 s.
/// Ship axes: +Y fore (thrust "up"), cargo floor at y = −4, airlock tube from −4.3 to the port at −6.3.
/// </summary>
public class ShipWorldTests
{
    private const double Dt = 1.0 / 60, Thrust = 4.9;

    private static GameWorld CreateWorld(double startTime)
    {
        var root = ContentPaths.Root();
        var system = SystemDefinition.Load(Path.Combine(root, "systems", "sample.system.json"));
        return new GameWorld(system, model => ModelLayout.Load(Path.Combine(root, model)), startTime: startTime);
    }

    private static void RunUntil(GameWorld world, double time, Action? eachTick = null)
    {
        while (world.Time < time - 1e-9)
        {
            eachTick?.Invoke();
            world.Step(Dt);
        }
    }

    private static EntityState State(GameWorld world, string id) => world.Snapshot().Single(e => e.Id == id);

    private static KinematicState Inertial(GameWorld world, EntityState s) =>
        FrameKinematics.Of(world.System.Frames[s.Frame], world.Time).ToRoot(new KinematicState(s.Position, s.Velocity));

    private static List<EntityState> ShipCrates(GameWorld world) =>
        world.Snapshot().Where(e => e.Kind == EntityKind.Crate && e.Id.StartsWith("ship-", StringComparison.Ordinal)).ToList();

    [Fact]
    public void Docked_ship_is_weightless_and_its_cargo_floats_where_it_was_stowed()
    {
        using var world = CreateWorld(0);
        world.AddPlayer("p", new Vector3d(-0.5, -2, 0.5), "ship");
        var stowed = ShipCrates(world).ToDictionary(c => c.Id, c => c.Position);
        Assert.Equal(5, stowed.Count);
        RunUntil(world, 2);

        var p = State(world, "p");
        Assert.Equal("ship", p.Frame);
        Assert.Equal(CharacterMode.Floating, p.Player!.Mode);
        Assert.True(p.Player.Gravity.Total.Length < 1e-9);
        Assert.All(ShipCrates(world), c => TestMath.Close(stowed[c.Id], c.Position, 1e-3));
    }

    [Fact]
    public void Player_floats_from_the_hub_through_the_port_into_the_docked_ship_without_a_jump()
    {
        using var world = CreateWorld(0);
        world.AddPlayer("p", new Vector3d(0, 0, 3)); // in the hub, on the spin axis
        var view = Vector3d.UnitZ; // the ring's axis, toward the port

        var path = new List<(string Frame, KinematicState Inertial)>();
        RunUntil(world, 6, () =>
        {
            var s = State(world, "p");
            path.Add((s.Frame, Inertial(world, s)));
            var thrust = s.Frame == "ring" ? 2 : 0; // push off, then drift
            world.SetInput("p", CharacterInput.None with { Forward = 1, Thrust = thrust, View = view }, "ring");
        });

        var end = State(world, "p");
        Assert.Equal("ship", end.Frame);
        Assert.InRange(end.Position.Y, -6.3, 8); // in the airlock or the hold
        Assert.Contains(path, x => x.Frame == "ring");

        // The reparent is invisible in inertial space: across it, the tick moves by about v·dt and velocity is smooth.
        var switches = Enumerable.Range(1, path.Count - 1).Where(i => path[i - 1].Frame != path[i].Frame).ToList();
        Assert.Single(switches);
        foreach (var i in switches)
        {
            var (a, b) = (path[i - 1].Inertial, path[i].Inertial);
            Assert.True((b.Position - a.Position - a.Velocity * Dt).Length < 0.01, $"position jumped at tick {i} ({path[i - 1].Frame} → {path[i].Frame})");
            Assert.True((b.Velocity - a.Velocity).Length < 0.1, $"velocity jumped at tick {i} ({path[i - 1].Frame} → {path[i].Frame})");
        }
    }

    [Fact]
    public void Player_climbs_the_port_ladder_from_the_hub_floor_and_drifts_into_the_docked_ship()
    {
        using var world = CreateWorld(0);
        world.AddPlayer("p", new Vector3d(0, 11.08, 5)); // on the hub floor below the port ladder
        var view = Vector3d.UnitZ; // facing the north cap
        RunUntil(world, 0.5, () => world.SetInput("p", CharacterInput.None with { View = view }, "ring"));
        Assert.True(State(world, "p").Player!.Grounded, "hub spin is enough to stand");

        world.SetInput("p", CharacterInput.None with { Interact = true, View = view }, "ring");
        world.Step(Dt);
        Assert.Equal(CharacterMode.Climbing, State(world, "p").Player!.Mode);

        RunUntil(world, 15, () =>
        {
            var s = State(world, "p");
            world.SetInput("p", CharacterInput.None with { Forward = s.Player!.Mode == CharacterMode.Climbing ? 1 : 0, View = view }, "ring");
        });

        var end = State(world, "p");
        Assert.Equal("ship", end.Frame);
        Assert.InRange(end.Position.Y, -6.3, 8); // in the airlock or the hold
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Grabbing_the_ships_ladder_in_zero_g_lines_you_up_along_it_either_way(int seed)
    {
        var root = ContentPaths.Root();
        var system = SystemDefinition.Load(Path.Combine(root, "systems", "sample.system.json"));
        using var world = new GameWorld(system, model => ModelLayout.Load(Path.Combine(root, model)), seed: seed);
        world.AddPlayer("p", new Vector3d(3.2, 1.5, 0), "ship"); // docked: weightless, beside the ladder
        var view = Vector3d.UnitX; // facing the rungs
        var rolled = Vector3d.UnitZ; // camera rolled so up is across the ladder
        RunUntil(world, 0.3, () => world.SetInput("p", CharacterInput.None with { View = view, ViewUp = rolled }, "ship"));
        Assert.Equal(CharacterMode.Floating, State(world, "p").Player!.Mode);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = view, ViewUp = rolled }, "ship");
        world.Step(Dt);
        Assert.Equal(CharacterMode.Climbing, State(world, "p").Player!.Mode);

        RunUntil(world, 1.0, () => world.SetInput("p", CharacterInput.None with { View = view, ViewUp = rolled }, "ship"));
        var up = State(world, "p").Player!.Up;
        Assert.Equal(1, Math.Abs(up.Y), 6); // along the ladder, one way or the other

        var before = State(world, "p").Position;
        RunUntil(world, 1.5, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = view, ViewUp = rolled }, "ship"));
        var moved = State(world, "p").Position - before;
        Assert.True(Vector3d.Dot(moved, up) > 0.8, $"forward climbs toward your head, moved {moved}");
    }

    [Fact]
    public void Grabbing_the_ships_ladder_under_thrust_puts_up_fore()
    {
        using var world = CreateWorld(125); // mid-burn: down is aft (−y)
        world.AddPlayer("p", new Vector3d(3.2, 0.95, 0), "ship"); // standing on the mid deck beside the hatch
        var view = Vector3d.UnitX;
        RunUntil(world, 125.5, () => world.SetInput("p", CharacterInput.None with { View = view }, "ship"));
        world.SetInput("p", CharacterInput.None with { Interact = true, View = view }, "ship");
        world.Step(Dt);
        Assert.Equal(CharacterMode.Climbing, State(world, "p").Player!.Mode);
        TestMath.Close(Vector3d.UnitY, State(world, "p").Player!.Up, 1e-6);
    }

    [Fact]
    public void View_sent_in_another_frames_axes_is_turned_into_the_players_frame()
    {
        using var world = CreateWorld(0);
        world.AddPlayer("p", new Vector3d(-0.5, -2, 0.5), "ship");
        RunUntil(world, 0.5, () =>
            world.SetInput("p", CharacterInput.None with { Forward = 1, Thrust = 2, View = Vector3d.UnitZ }, "ring")); // ring +Z = ship +Y

        var v = State(world, "p").Velocity;
        Assert.True(v.Y > 0.9 && Math.Abs(v.X) < 0.05 && Math.Abs(v.Z) < 0.05, $"should thrust fore (+Y), got {v}");
    }

    [Fact]
    public void Under_thrust_down_is_aft_and_the_crew_walk_the_cargo_deck()
    {
        using var world = CreateWorld(121);
        world.AddPlayer("p", new Vector3d(2, -4 + 0.92, 2), "ship");
        RunUntil(world, 122);

        var p = State(world, "p");
        Assert.True(p.Player!.Grounded);
        Assert.Equal(CharacterMode.Walking, p.Player.Mode);
        TestMath.Close(new Vector3d(0, -Thrust, 0), p.Player.Gravity.Translational, 1e-9);
        TestMath.Close(new Vector3d(0, -Thrust, 0), p.Player.Gravity.Total, 1e-6);
        TestMath.Close(Vector3d.UnitY, p.Player.Up, 1e-3);

        RunUntil(world, 124, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = new Vector3d(-1, 0, 0) }, "ship"));
        p = State(world, "p");
        Assert.Equal("ship", p.Frame);
        Assert.True(p.Player!.Grounded);
        Assert.True(p.Position.X < 0, "walked across the hold");
    }

    [Fact]
    public void Cargo_settles_when_the_burn_starts_and_slides_when_the_ship_flips()
    {
        using var world = CreateWorld(118);
        RunUntil(world, 126);

        foreach (var c in ShipCrates(world))
        {
            Assert.Equal("ship", c.Frame);
            Assert.True(c.Velocity.Length < 0.05, $"{c.Id} should be at rest, moving at {c.Velocity.Length:F3} m/s");
            var floor = c.Position.Y < -2 ? -4 : 0; // hold or mid deck
            Assert.InRange(c.Position.Y - floor, 0.28, 0.32);
        }

        // The flip (140–150 s) turns the ship about its X axis: the Euler force −α × r pushes the hold's
        // cargo along Z one way while the turn speeds up and back while it slows, centrifugal presses it down.
        RunUntil(world, 139.9);
        var beforeFlip = ShipCrates(world).ToDictionary(c => c.Id, c => c.Position);
        var furthest = beforeFlip.Keys.ToDictionary(id => id, _ => 0.0);
        RunUntil(world, 150, () =>
        {
            foreach (var c in ShipCrates(world))
            {
                furthest[c.Id] = Math.Max(furthest[c.Id], Math.Abs(c.Position.Z - beforeFlip[c.Id].Z));
            }
        });

        var hold = beforeFlip.Where(c => c.Value.Y < -2).Select(c => c.Key).ToList();
        var slid = hold.Count(id => furthest[id] > 0.3);
        Assert.True(slid >= 3, $"the flip should slide the hold's crates: {string.Join("; ", hold.Select(id => $"{id} {furthest[id]:F2} m"))}");
        Assert.All(ShipCrates(world), c => Assert.Equal("ship", c.Frame));
    }

    [Fact]
    public void Falling_out_of_the_port_mid_burn_leaves_you_in_open_space_at_the_ships_old_speed()
    {
        using var world = CreateWorld(121);
        world.AddPlayer("p", new Vector3d(0, -5.2, 0), "ship"); // in the airlock tube
        var shipSpeed = Thrust * (121 - 120);
        RunUntil(world, 123);

        var p = State(world, "p");
        Assert.Equal("station", p.Frame);
        Assert.Equal(CharacterMode.Floating, p.Player!.Mode);
        var inertial = Inertial(world, p);
        TestMath.Close(new Vector3d(0, 0, shipSpeed), inertial.Velocity, 0.15);
    }
}
