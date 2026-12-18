using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>Putting a player back where its client saved it, and refusing spots that are not safe.</summary>
public class ResumeTests
{
    private const double Dt = 1.0 / 60;

    private static GameWorld Sample() =>
        new(SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "sample.system.json")),
            model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));

    private static ModelLayout Ring() => ModelLayout.Load(Path.Combine(ContentPaths.Root(), "models", "ring.glb"));

    private static EntityState State(GameWorld world) => world.Snapshot().Single(e => e.Id == "p");

    [Fact]
    public void A_saved_spot_on_the_ring_deck_puts_the_player_back_there_facing_its_way()
    {
        using var world = Sample();
        world.AddPlayer("p");
        var spawn = Ring().FindMarker("Spawn")!.Value;
        var centre = spawn.Position + spawn.Up * 0.92 + spawn.Forward * 3;
        var facing = (spawn.Forward + spawn.Up * 0.5).Normalized(); // looking up a little: levelled on arrival

        Assert.True(world.Resume("p", "ring", centre, Quaterniond.FromTo(Vector3d.UnitY, spawn.Up), facing));
        var s = State(world);
        Assert.Equal("ring", s.Frame);
        TestMath.Close(centre, s.Position, 1e-5);
        // Levelled against the local up (3 m round the 100 m deck from the spawn, tilted 0.03 rad from the spawn's).
        var heading = s.Player!.Teleport!.Facing;
        Assert.Equal(0, Vector3d.Dot(heading, s.Player.Up), 9);
        Assert.True(Vector3d.Dot(heading, spawn.Forward) > 0.999);
        for (var i = 0; i < 60; i++)
        {
            world.Step(Dt);
        }

        Assert.True(State(world).Player!.Grounded); // standing on the deck
    }

    [Fact]
    public void Unsafe_or_unknown_spots_are_refused_and_the_player_stays_put()
    {
        using var world = Sample();
        world.AddPlayer("p");
        var before = State(world);
        var wall = Ring().Colliders.First(c => Math.Min(c.HalfExtents.X, Math.Min(c.HalfExtents.Y, c.HalfExtents.Z)) > 0.1);
        var q = Quaterniond.Identity;
        var f = -Vector3d.UnitZ;

        Assert.False(world.Resume("p", "ring", wall.Centre, q, f)); // inside something solid
        Assert.False(world.Resume("p", "ring", new Vector3d(0, 0, 5000), q, f)); // outside the ring's bounds
        Assert.False(world.Resume("p", "station", new Vector3d(GameWorld.ResumeReach * 2, 0, 0), q, f)); // too far out
        Assert.False(world.Resume("p", "sun", Vector3d.Zero, q, f)); // not walkable
        Assert.False(world.Resume("p", "nowhere", Vector3d.Zero, q, f));
        Assert.False(world.Resume("q", "ring", before.Position, q, f)); // no such player
        Assert.False(world.Resume("p", "ring", new Vector3d(double.NaN, 0, 0), q, f));

        var after = State(world);
        Assert.Equal(before.Frame, after.Frame);
        TestMath.Close(before.Position, after.Position, 1e-9);
        Assert.Null(after.Player!.Teleport);
    }

    [Fact]
    public void Open_space_takes_the_saved_attitude_for_up()
    {
        using var world = Sample();
        world.AddPlayer("p");
        var tilted = Quaterniond.FromAxisAngle(Vector3d.UnitX, Math.PI / 2); // up along +Z
        Assert.True(world.Resume("p", "station", new Vector3d(200, 0, 40), tilted, Vector3d.UnitX));
        var s = State(world);
        Assert.Equal("station", s.Frame);
        TestMath.Close(Vector3d.UnitZ, s.Player!.Up, 1e-9);
        TestMath.Close(Vector3d.UnitX, s.Player.Facing, 1e-9);
    }
}
