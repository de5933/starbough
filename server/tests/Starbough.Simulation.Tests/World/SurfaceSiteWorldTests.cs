using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>Playing at Ereshkigal's settlement: standing in the planet's gravity, and walking from the pad down into the hall.</summary>
public class SurfaceSiteWorldTests
{
    private const double Dt = 1.0 / 60;

    private static GameWorld Enlil() =>
        new(SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "enlil.system.json")),
            model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));

    private static void Run(GameWorld world, double seconds, Action? eachTick = null)
    {
        for (var i = 0; i < (int)Math.Round(seconds / Dt); i++)
        {
            eachTick?.Invoke();
            world.Step(Dt);
        }
    }

    private static EntityState State(GameWorld world, string id) => world.Snapshot().Single(e => e.Id == id);

    [Fact]
    public void On_the_pad_a_player_stands_in_the_planets_gravity()
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "ereshkigal-pad"));
        Run(world, 2);
        var s = State(world, "p");
        Assert.Equal("ereshkigal-site", s.Frame);
        Assert.True(s.Player!.Grounded);
        Assert.Equal(CharacterMode.Walking, s.Player.Mode);
        Assert.Equal(9.29, s.Player.Gravity.Total.Length, 0.02);
        Assert.True(Vector3d.Dot(s.Player.Up, Vector3d.UnitY) > 0.9999);
    }

    [Fact]
    public void A_player_walks_from_the_pad_down_the_ramp_into_the_hall()
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "ereshkigal-pad"));
        var south = Vector3d.UnitZ;
        Run(world, 55, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = south }));
        var s = State(world, "p");
        Assert.Equal("ereshkigal-site", s.Frame);
        Assert.True(s.Position.Z > 30, $"reached z {s.Position.Z:F1}");
        Assert.InRange(s.Position.Y, -8.5, -7); // on the hall's floor, 8.5 m down
        Assert.True(s.Player!.Grounded);
    }
}
