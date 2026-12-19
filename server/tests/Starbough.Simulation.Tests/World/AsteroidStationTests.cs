using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>Playing on Safford Enlil's rubble-pile host: microgravity on a mesh surface, and the pier up to the hub.</summary>
public class AsteroidStationTests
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
    public void On_the_raft_a_player_stays_put_instead_of_falling_through_the_rock()
    {
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "safford-raft"));
        var start = State(world, "p");
        Assert.Equal("safford-host", start.Frame);

        Run(world, 30);
        var s = State(world, "p");
        Assert.Equal("safford-host", s.Frame);
        Assert.True(s.Player!.Grounded, "standing on the raft");
        var moved = s.Position - start.Position;
        // Contact pops that would settle at once under real weight take seconds to come back down here: allow a slide.
        Assert.InRange(Vector3d.Dot(moved, start.Player!.Up), -0.1, 0.1);
        Assert.True(moved.Length < 1.5, $"drifted {moved.Length:F2} m, {Vector3d.Dot(moved, start.Player!.Up):F2} m of it up; speed {s.Velocity.Length:G3}");
        Assert.InRange(s.Player.Gravity.Total.Length, 1e-4, 3e-3); // the rock's own pull: ~0.7 mm/s²
    }

    [Fact]
    public void Floating_up_from_the_raft_hands_a_player_to_the_spinning_hub_overhead()
    {
        // The spawn is beside the pier, under the hub's rim: rise from it and the arc-module's frame takes you.
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "safford-raft"));
        var up = State(world, "p").Player!.Up;
        var frames = new List<string>();
        Run(world, 2, () => world.SetInput("p", CharacterInput.None with { Up = 1, Thrust = 2, View = up }));
        Run(world, 40, () =>
        {
            world.SetInput("p", CharacterInput.None with { View = up });
            var frame = State(world, "p").Frame;
            if (frames.Count == 0 || frames[^1] != frame) frames.Add(frame);
        });
        // (The hub's cap, turning at 1.5 m/s out there, may then knock you back down to the rock's frame.)
        Assert.Equal(["safford-host", "arc-module"], frames.Take(2));
    }

    [Fact]
    public void A_jump_from_the_rock_is_faster_than_its_escape_speed()
    {
        // GM ≈ 1,487 m³/s² at ~1.2 km: escape speed √(2GM/r) ≈ 1.6 m/s, half a walking jump.
        using var world = Enlil();
        world.AddPlayer("p");
        Assert.True(world.Teleport("p", "safford-raft"));
        var p0 = State(world, "p");
        var up = p0.Player!.Up;
        var r0 = p0.Position.Length; // the host's frame origin is the rock's centre of mass
        Assert.True(Math.Sqrt(2 * 1487 / r0) < world.Settings.JumpSpeed);
        Run(world, 0.5, () => world.SetInput("p", CharacterInput.None with { Jump = true, View = up }));
        Run(world, 3, () => world.SetInput("p", CharacterInput.None with { View = up }));
        var s = State(world, "p");
        Assert.Equal("safford-host", s.Frame);
        Assert.Equal(CharacterMode.Floating, s.Player!.Mode);
        Assert.True(Vector3d.Dot(s.Velocity, up) > 3, $"still rising at nearly the jump speed: {Vector3d.Dot(s.Velocity, up):F2} m/s");
    }
}
