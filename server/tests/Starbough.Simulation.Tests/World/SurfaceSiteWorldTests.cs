using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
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
        Assert.Equal(9.23, s.Player.Gravity.Total.Length, 0.02); // 9.29 less the spin and the white dwarf's tide
        Assert.True(Vector3d.Dot(s.Player.Up, Vector3d.UnitY) > 0.9999);
    }

    [Fact]
    public void A_player_walks_from_the_pad_down_the_ramp_into_the_hall()
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "ereshkigal-pad"));
        foreach (var door in new[] { "Airlock.Site.Outer", "Airlock.Site.Inner" })
        {
            Assert.True(world.SetDoor("ereshkigal-site", door, 1)); // both held open (DoorTests works them by hand)
        }

        var south = Vector3d.UnitZ;
        Run(world, 55, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = south }));
        var s = State(world, "p");
        Assert.Equal("ereshkigal-site", s.Frame);
        Assert.True(s.Position.Z > 30, $"reached z {s.Position.Z:F1}");
        Assert.InRange(s.Position.Y, -8.5, -7); // on the hall's floor, 8.5 m down
        Assert.True(s.Player!.Grounded);
    }

    [Theory]
    [InlineData("ereshkigal", "ereshkigal-view")]
    [InlineData("ereshkigal-night", "ereshkigal-night-view")]
    public void At_Ereshkigals_L1_and_L2_you_arrive_facing_the_planet_and_hang_there(string point, string frame)
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Run(world, 1);
        Assert.True(world.Teleport("p", point));

        var planet = FrameTree.Convert(new KinematicState(Vector3d.Zero, Vector3d.Zero), world.System.Frames["ereshkigal"], world.System.Frames[frame], world.Time).Position;
        var arrived = State(world, "p");
        Assert.Equal(frame, arrived.Frame);
        Assert.True(Vector3d.Dot(arrived.Player!.Facing, planet.Normalized()) > 0.9999, $"facing {arrived.Player.Facing}, planet at {planet.Normalized()}");

        Run(world, 10);
        var later = State(world, "p");
        Assert.Equal(frame, later.Frame);
        Assert.Equal(CharacterMode.Floating, later.Player!.Mode);
        Assert.True(later.Position.Length < 0.05, $"drifted {later.Position.Length:G3} m");
        Assert.True(later.Player.Gravity.Total.Length < 1e-3);
    }
}
