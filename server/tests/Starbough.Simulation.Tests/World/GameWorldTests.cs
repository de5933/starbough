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
        world.SetInput("p", new CharacterInput(0, 0, 0, false, true, false, new Vector3d(1, 0, 0)));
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

            world.SetInput("p", new CharacterInput(1, 0, 0, false, false, false, new Vector3d(1, 0, 0)));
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
    [InlineData(0.0)]   // shaft centre
    [InlineData(-1.0)]  // just antispinward of the rungs
    [InlineData(-1.9)]  // spinward side, past the rungs
    public void Player_standing_next_to_the_ladder_is_offered_it_and_can_grab_it(double x)
    {
        using var world = CreateWorld();
        world.AddPlayer("p", new Vector3d(x, DeckRadius - 0.92, 0));
        Run(world, 0.3);
        Assert.True(State(world, "p").Player!.CanClimb);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = new Vector3d(-1, 0, 0) });
        Run(world, 0.1);
        var s = State(world, "p");
        Assert.Equal(CharacterMode.Climbing, s.Player!.Mode);
        Assert.False(s.Player.CanClimb);
    }

    [Fact]
    public void Player_at_spawn_is_not_offered_the_ladder()
    {
        using var world = CreateWorld();
        world.AddPlayer("p");
        Run(world, 0.3);
        Assert.False(State(world, "p").Player!.CanClimb);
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

        var crate = world.Snapshot().Single(e => e.Kind == EntityKind.Crate);
        var plumb = crate.Crate!.Plumb!.Value;
        var landed = Math.Atan2(crate.Position.Y, crate.Position.X);
        var below = Math.Atan2(plumb.Y, plumb.X);
        Assert.True(landed < below, "crate should land antispinward (behind the spin) of the plumb point");
        Assert.InRange((below - landed) * DeckRadius, 0.15, 0.6); // ≈ 0.3 m from eye height, plus a little slide
    }
}
