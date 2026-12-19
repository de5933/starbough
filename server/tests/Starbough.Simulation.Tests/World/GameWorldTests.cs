using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

public class GameWorldTests
{
    private const double Dt = 1.0 / 60, Omega = 0.31321, DeckRadius = 100;

    private static GameWorld CreateWorld()
    {
        var root = ContentPaths.Root();
        var system = SystemDefinition.Load(Path.Combine(root, "systems", "sample.system.json"));
        return new GameWorld(system, model => ModelLayout.Load(Path.Combine(root, model)));
    }

    private static void Run(GameWorld world, double seconds, Action? eachTick = null)
    {
        for (var i = 0; i < (int)Math.Round(seconds / Dt); i++)
        {
            eachTick?.Invoke();
            world.Step(Dt);
        }
    }

    private static EntityState State(GameWorld world, string id) => world.Snapshot().Single(e => e.Id == id);

    private static double AxisDistance(Vector3d p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);

    [Fact]
    public void Player_spawns_standing_on_the_deck_feeling_one_g()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 1);

        var s = State(world, "p");
        Assert.True(s.Player!.Grounded);
        Assert.Equal(CharacterMode.Walking, s.Player.Mode);
        Assert.InRange(AxisDistance(s.Position), DeckRadius - 0.92, DeckRadius - 0.88);
        Assert.Equal(Omega * Omega * AxisDistance(s.Position), s.Player.Gravity.Total.Length, 2);
        Assert.Equal(-1, Vector3d.Dot(s.Player.Up, new Vector3d(s.Position.X, s.Position.Y, 0).Normalized()), 3);
    }

    [Fact]
    public void Walking_around_the_ring_keeps_the_player_on_the_curved_deck()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.5);
        var start = State(world, "p").Position;

        // Walk spinward for 8 s (≈ 32 m, about 18° of arc), turning the view with the deck.
        Run(world, 8, () =>
        {
            var s = State(world, "p");
            var spinward = Vector3d.Cross(Vector3d.UnitZ, s.Position).Normalized();
            world.SetInput("p", new CharacterInput(1, 0, 0, false, false, false, spinward));
        });

        var end = State(world, "p");
        var arc = (Math.Atan2(end.Position.Y, end.Position.X) - Math.Atan2(start.Y, start.X)) * DeckRadius;
        Assert.InRange(arc, 25, 34);
        Assert.InRange(AxisDistance(end.Position), DeckRadius - 0.95, DeckRadius - 0.85);
        Assert.True(end.Player!.Grounded);
    }

    [Fact]
    public void Climbing_the_spoke_ladder_fades_gravity_as_omega_squared_r()
    {
        using var world = CreateWorld();
        // Stand at the foot of the ladder (spoke at 90°: +y).
        world.AddPlayer("p", new Vector3d(0, DeckRadius - 0.92, 0));
        Run(world, 0.5);
        world.SetInput("p", new CharacterInput(0, 0, 0, false, true, false, new Vector3d(-1, 0, 0)));
        Run(world, 0.1);
        Assert.Equal(CharacterMode.Climbing, State(world, "p").Player!.Mode);

        var samples = new List<(double R, double G, double Coriolis)>();
        Run(world, 50, () =>
        {
            var s = State(world, "p");
            if (s.Player!.Mode == CharacterMode.Climbing)
            {
                samples.Add((AxisDistance(s.Position), s.Player.Gravity.Static.Length, s.Player.Gravity.Coriolis.Length));
            }

            world.SetInput("p", new CharacterInput(1, 0, 0, false, false, false, new Vector3d(-1, 0, 0)));
        });

        Assert.True(samples.Min(x => x.R) < 12, $"should reach the hub, got to r = {samples.Min(x => x.R):F1}");
        foreach (var (r, g, _) in samples)
        {
            Assert.Equal(Omega * Omega * r, g, 3);
        }

        // Climbing at 2 m/s toward the axis, the ladder resists a sideways Coriolis push of 2ωv.
        var mid = samples.Where(x => x.R is > 30 and < 70).ToList();
        Assert.NotEmpty(mid);
        Assert.All(mid, x => Assert.Equal(2 * Omega * 2, x.Coriolis, 2));

        var top = State(world, "p");
        Assert.NotEqual(CharacterMode.Climbing, top.Player!.Mode);
        Assert.True(top.Player.Gravity.Static.Length < 0.15 * 9.81, "hub gravity is a fraction of a g");
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 7)]
    public void Sprinting_walks_faster(bool sprint, double speed)
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.5);
        Run(world, 1.5, () =>
        {
            var s = State(world, "p");
            var spinward = Vector3d.Cross(Vector3d.UnitZ, s.Position).Normalized();
            world.SetInput("p", CharacterInput.None with { Forward = 1, View = spinward, Sprint = sprint });
        });

        var end = State(world, "p");
        var radial = end.Position.Normalized();
        var horizontal = end.Velocity - radial * Vector3d.Dot(end.Velocity, radial);
        Assert.Equal(speed, horizontal.Length, 0.3);
    }

    [Fact]
    public void Holding_space_on_a_ladder_climbs_it_rather_than_letting_go()
    {
        using var world = CreateWorld();
        world.AddPlayer("p", new Vector3d(0, DeckRadius - 0.92, 0));
        Run(world, 0.5);
        world.SetInput("p", CharacterInput.None with { Interact = true, View = new Vector3d(-1, 0, 0) });
        Run(world, 0.1);
        var start = AxisDistance(State(world, "p").Position);

        // Space is a jump press plus the up axis.
        world.SetInput("p", CharacterInput.None with { Jump = true, Up = 1, View = new Vector3d(-1, 0, 0) });
        Run(world, 2, () => world.SetInput("p", CharacterInput.None with { Up = 1, View = new Vector3d(-1, 0, 0) }));

        var s = State(world, "p");
        Assert.Equal(CharacterMode.Climbing, s.Player!.Mode);
        Assert.True(start - AxisDistance(s.Position) > 3, "climbed toward the hub");
    }

    // Spoke at 90°: the climbing line is at x = -1.06, the rungs at x = -1.46 (spinward is -x).
    [Theory]
    [InlineData(-0.2, -1.0)] // in front of the ladder, facing the rungs
    [InlineData(-2.5, 1.0)]  // behind the rungs, facing back toward them
    public void Player_facing_the_ladder_in_reach_is_offered_it_and_can_grab_it(double x, double viewX)
    {
        using var world = CreateWorld();
        var view = new Vector3d(viewX, 0, 0);
        world.AddPlayer("p", new Vector3d(x, DeckRadius - 0.92, 0));
        Run(world, 0.3, () => world.SetInput("p", CharacterInput.None with { View = view }));
        Assert.Equal("Climb ladder", State(world, "p").Player!.Interaction);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = view });
        Run(world, 0.1);
        var s = State(world, "p");
        Assert.Equal(CharacterMode.Climbing, s.Player!.Mode);
        Assert.Equal("Let go of ladder", s.Player.Interaction);
    }

    [Fact]
    public void Player_in_reach_but_facing_away_is_not_offered_the_ladder_and_cannot_grab_it()
    {
        using var world = CreateWorld();
        var away = new Vector3d(1, 0, 0);
        world.AddPlayer("p", new Vector3d(-0.2, DeckRadius - 0.92, 0));
        Run(world, 0.3, () => world.SetInput("p", CharacterInput.None with { View = away }));
        Assert.Null(State(world, "p").Player!.Interaction);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = away });
        Run(world, 0.1);
        Assert.Equal(CharacterMode.Walking, State(world, "p").Player!.Mode);
    }

    [Theory]
    [InlineData(5.0, false)]  // below the deck's ~9.7 m/s²: stays down
    [InlineData(15.0, true)]  // above it: lifts off
    public void Rcs_up_thrust_lifts_the_player_only_when_stronger_than_spin_gravity(double thrust, bool lifts)
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.5);
        var start = AxisDistance(State(world, "p").Position);

        Run(world, 1, () => world.SetInput("p", CharacterInput.None with { Up = 1, Thrust = thrust, View = world.SpawnPoint.Forward }));

        var risen = start - AxisDistance(State(world, "p").Position);
        if (lifts)
        {
            Assert.True(risen > 1, $"should have lifted off, rose {risen:F2} m");
        }
        else
        {
            Assert.InRange(risen, -0.02, 0.02);
            Assert.True(State(world, "p").Player!.Grounded);
        }
    }

    [Fact]
    public void Floating_player_rolls_with_the_camera()
    {
        using var world = CreateWorld();
        // Near the axis inside the hub: about 0.3 m/s², too weak to walk.
        world.AddPlayer("p", new Vector3d(0, 3, 0));
        Run(world, 0.2);
        Assert.Equal(CharacterMode.Floating, State(world, "p").Player!.Mode);

        var view = new Vector3d(0, 0, 1);
        var rolled = new Vector3d(1, 0, 0); // camera up rolled 90° from the radial "up"
        Run(world, 0.2, () => world.SetInput("p", CharacterInput.None with { View = view, ViewUp = rolled }));

        TestMath.Close(rolled, State(world, "p").Player!.Up, 1e-9);
    }

    [Fact]
    public void Crate_can_be_picked_up_carried_and_dropped_with_interact()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.3);
        var forward = world.SpawnPoint.Forward;
        var up = State(world, "p").Player!.Up;

        // Drop one in front, then look down at it where it landed.
        world.SetInput("p", CharacterInput.None with { Drop = true, View = forward });
        Run(world, 2);
        var crateId = world.Snapshot().Single(e => e.Kind == EntityKind.Crate && e.Frame == "ring").Id;
        var player = State(world, "p");
        var eye = player.Position + up * world.Settings.EyeOffset;
        var lookAtCrate = (State(world, crateId).Position - eye).Normalized();
        Run(world, 0.1, () => world.SetInput("p", CharacterInput.None with { View = lookAtCrate }));
        Assert.Equal("Pick up crate", State(world, "p").Player!.Interaction);

        // Pick it up and walk with it.
        world.SetInput("p", CharacterInput.None with { Interact = true, View = lookAtCrate });
        Run(world, 0.05);
        Run(world, 1.5, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = forward }));
        player = State(world, "p");
        Assert.Equal("Drop crate", player.Player!.Interaction);
        eye = player.Position + player.Player.Up * world.Settings.EyeOffset;
        var held = State(world, crateId);
        Assert.InRange((held.Position - (eye + forward * world.Settings.HoldDistance)).Length, 0, 0.5);
        Assert.Null(held.Crate!.Plumb);

        // Drop it: it falls to the deck and gets a new plumb point.
        world.SetInput("p", CharacterInput.None with { Interact = true, View = forward });
        Run(world, 2);
        var dropped = State(world, crateId);
        Assert.NotNull(dropped.Crate!.Plumb);
        Assert.InRange(AxisDistance(dropped.Position), DeckRadius - 0.15, DeckRadius - 0.05); // on the deck, any way up
        Assert.NotEqual("Drop crate", State(world, "p").Player!.Interaction);
    }

    [Fact]
    public void Crouching_lowers_the_body_keeping_the_feet_on_the_deck_and_standing_restores_it()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.5);
        var standing = AxisDistance(State(world, "p").Position);

        Run(world, 0.5, () => world.SetInput("p", CharacterInput.None with { Crouch = true, View = world.SpawnPoint.Forward }));
        var crouched = State(world, "p");
        Assert.True(crouched.Player!.Crouching);
        Assert.True(crouched.Player.Grounded);
        Assert.Equal(world.Settings.CrouchHeight, crouched.Player.Height);
        Assert.InRange(AxisDistance(crouched.Position) - standing, 0.32, 0.38); // centre dropped (H − Hc)/2 = 0.35 m

        Run(world, 0.5, () => world.SetInput("p", CharacterInput.None with { Crouch = false, View = world.SpawnPoint.Forward }));
        Assert.False(State(world, "p").Player!.Crouching);
        Assert.InRange(AxisDistance(State(world, "p").Position), standing - 0.02, standing + 0.02);
    }

    [Fact]
    public void Crate_can_be_picked_up_without_pixel_perfect_aim()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.3);
        var forward = world.SpawnPoint.Forward;
        var up = State(world, "p").Player!.Up;
        world.SetInput("p", CharacterInput.None with { Drop = true, View = forward });
        Run(world, 2);

        var crate = world.Snapshot().Single(e => e.Kind == EntityKind.Crate && e.Frame == "ring");
        var eye = State(world, "p").Position + up * world.Settings.EyeOffset;
        var exact = (crate.Position - eye).Normalized();
        var sloppy = Quaterniond.FromAxisAngle(up, 0.15).Rotate(exact); // ~9° off to the side
        Run(world, 0.1, () => world.SetInput("p", CharacterInput.None with { View = sloppy }));
        Assert.Equal("Pick up crate", State(world, "p").Player!.Interaction);
    }

    [Fact]
    public void Player_at_spawn_is_not_offered_the_ladder()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.3);
        Assert.Null(State(world, "p").Player!.Interaction);
    }

    [Fact]
    public void Dropped_crate_lands_antispinward_of_its_plumb_point()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.5);
        var view = State(world, "p").Player!.Up * -0.2 + new Vector3d(0, 0, 1);
        world.SetInput("p", new CharacterInput(0, 0, 0, false, false, true, view));
        Run(world, 3);

        var crate = world.Snapshot().Single(e => e.Kind == EntityKind.Crate && e.Frame == "ring");
        var plumb = crate.Crate!.Plumb!.Value.Point;
        var landed = Math.Atan2(crate.Position.Y, crate.Position.X);
        var below = Math.Atan2(plumb.Y, plumb.X);
        Assert.True(landed < below, "crate should land antispinward (behind the spin) of the plumb point");
        Assert.InRange((below - landed) * DeckRadius, 0.15, 0.6); // ≈ 0.3 m from eye height, plus a little slide
    }
}
