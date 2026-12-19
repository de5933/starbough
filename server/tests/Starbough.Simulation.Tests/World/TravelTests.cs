using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

public class TravelTests
{
    private const double Dt = 1.0 / 60, DeckRadius = 100, Au = 1.496e11;

    private static GameWorld Sample() => Load(SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "sample.system.json")));

    private static GameWorld Load(SystemDefinition system) =>
        new(system, model => ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)));

    private static void Run(GameWorld world, double seconds, Action? eachTick = null)
    {
        for (var i = 0; i < (int)Math.Round(seconds / Dt); i++)
        {
            eachTick?.Invoke();
            world.Step(Dt);
        }
    }

    private static EntityState State(GameWorld world, string id) => world.Snapshot().Single(e => e.Id == id);

    private static Player PlayerIn(GameWorld world, string id) => world.Entities.OfType<Player>().Single(p => p.Id == id);

    [Fact]
    public void The_sample_world_has_its_travel_points_resolved()
    {
        using var world = Sample();
        Assert.Equal("Sample System", world.Name);
        Assert.Equal(["ring-deck", "station-view"], world.TravelPoints.Select(t => t.Id));
        Assert.Equal(world.SpawnPoint, world.TravelPoints[0].Marker);
        Assert.Equal("station", world.TravelPoints[1].Frame.Id);
    }

    [Fact]
    public void Teleporting_to_a_marker_stands_the_player_on_it_at_rest_facing_its_forward()
    {
        using var world = Sample();
        world.AddPlayer("p");
        Run(world, 1.5, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = world.SpawnPoint.Forward }));
        Assert.True((State(world, "p").Position - world.SpawnPoint.Position).Length > 2, "walked away first");

        Assert.True(world.Teleport("p", "ring-deck"));
        var s = State(world, "p");
        var marker = world.SpawnPoint;
        Assert.Equal("ring", s.Frame);
        Assert.Equal(0, (s.Position - (marker.Position + marker.Up * (world.Settings.Height / 2 + 0.02))).Length, 4); // single precision
        Assert.Equal(0, s.Velocity.Length, 6);
        Assert.Equal(new TeleportView(1, marker.Forward), s.Player!.Teleport);
        Assert.Equal(1, Vector3d.Dot(s.Player.Up, marker.Up), 9);

        Run(world, 1);
        s = State(world, "p");
        Assert.True(s.Player!.Grounded);
        Assert.InRange((s.Position - marker.Position).Length, 0.8, 1.0);
        Assert.Equal(1, s.Player.Teleport!.Seq);
    }

    [Fact]
    public void Teleporting_across_frames_into_open_space_arrives_at_rest_facing_the_point()
    {
        using var world = Sample();
        world.AddPlayer("p");
        Run(world, 0.5);

        Assert.True(world.Teleport("p", "station-view"));
        var s = State(world, "p");
        var facing = new Vector3d(-1, 0, -0.2).Normalized();
        Assert.Equal("station", s.Frame);
        Assert.Equal(0, (s.Position - new Vector3d(200, 0, 40)).Length, 4);
        Assert.Equal(0, s.Velocity.Length, 6);
        Assert.Equal(0, (s.Player!.Teleport!.Facing - facing).Length, 9);
        Assert.Equal(0, Vector3d.Dot(s.Player.Up, facing), 9);
        Assert.True(s.Player.Up.Z > 0.9, "no gravity: up is the frame's +Z, levelled");

        // At rest relative to the station, nothing pulling: it stays put, in the station.
        Run(world, 3);
        s = State(world, "p");
        Assert.Equal("station", s.Frame);
        Assert.Equal(CharacterMode.Floating, s.Player!.Mode);
        Assert.InRange((s.Position - new Vector3d(200, 0, 40)).Length, 0, 1e-3);
    }

    [Fact]
    public void Teleporting_lets_go_of_a_carried_crate_where_it_is()
    {
        using var world = Sample();
        world.AddPlayer("p");
        Run(world, 0.3);
        var forward = world.SpawnPoint.Forward;
        world.SetInput("p", CharacterInput.None with { Drop = true, View = forward });
        Run(world, 2);
        var crateId = world.Snapshot().Single(e => e.Kind == EntityKind.Crate && e.Frame == "ring").Id;
        var player = State(world, "p");
        var eye = player.Position + player.Player!.Up * world.Settings.EyeOffset;
        var look = (State(world, crateId).Position - eye).Normalized();
        Run(world, 0.1, () => world.SetInput("p", CharacterInput.None with { View = look }));
        world.SetInput("p", CharacterInput.None with { Interact = true, View = look });
        Run(world, 0.1);
        Assert.NotNull(PlayerIn(world, "p").Carrying);

        world.Teleport("p", "station-view");
        Assert.Null(PlayerIn(world, "p").Carrying);
        var crate = world.Entities.OfType<Crate>().Single(c => c.Id == crateId);
        Assert.Null(crate.CarriedBy);
        Assert.Equal("ring", crate.Frame.Id);

        Run(world, 2);
        var dropped = State(world, crateId);
        Assert.Equal("ring", dropped.Frame);
        Assert.InRange(Math.Sqrt(dropped.Position.X * dropped.Position.X + dropped.Position.Y * dropped.Position.Y), DeckRadius - 0.15, DeckRadius - 0.05);
    }

    [Fact]
    public void Teleporting_off_a_ladder_lets_go_of_it()
    {
        using var world = Sample();
        var view = new Vector3d(-1, 0, 0);
        world.AddPlayer("p", new Vector3d(-0.2, DeckRadius - 0.92, 0)); // facing the spoke ladder
        Run(world, 0.3, () => world.SetInput("p", CharacterInput.None with { View = view }));
        world.SetInput("p", CharacterInput.None with { Interact = true, View = view });
        Run(world, 0.1);
        Assert.Equal(CharacterMode.Climbing, State(world, "p").Player!.Mode);

        world.Teleport("p", "station-view");
        Assert.Null(PlayerIn(world, "p").Ladder);
        Run(world, 0.5);
        var s = State(world, "p");
        Assert.Equal("station", s.Frame);
        Assert.Equal(CharacterMode.Floating, s.Player!.Mode);
        Assert.InRange((s.Position - new Vector3d(200, 0, 40)).Length, 0, 1e-3);
    }

    [Fact]
    public void Unknown_points_and_players_are_ignored()
    {
        using var world = Sample();
        world.AddPlayer("p");
        Assert.False(world.Teleport("p", "nowhere"));
        Assert.False(world.Teleport("nobody", "ring-deck"));
        Assert.Null(State(world, "p").Player!.Teleport);
    }

    [Fact]
    public void Views_sent_before_the_client_saw_the_teleport_are_ignored()
    {
        using var world = Sample();
        world.AddPlayer("p");
        world.Teleport("p", "station-view");
        var up = State(world, "p").Player!.Up;

        // Floating, up follows the camera: a stale camera (rolled onto +X) must not turn the player.
        Run(world, 0.2, () => world.SetInput("p", CharacterInput.None with { View = Vector3d.UnitY, ViewUp = Vector3d.UnitX }, "ring", teleportsSeen: 0));
        Assert.Equal(1, Vector3d.Dot(State(world, "p").Player!.Up, up), 9);

        Run(world, 0.2, () => world.SetInput("p", CharacterInput.None with { View = Vector3d.UnitY, ViewUp = Vector3d.UnitX }, "station", teleportsSeen: 1));
        Assert.Equal(1, Vector3d.Dot(State(world, "p").Player!.Up, Vector3d.UnitX), 6);
    }

    [Fact]
    public void A_player_at_a_far_open_space_viewpoint_stays_in_it_until_a_bounded_frame_claims_it()
    {
        // Several open-space viewpoints AU apart around a sun, and the sample station 1 AU out.
        var system = SystemDefinition.Parse($$"""
            {
              "name": "Far",
              "frames": [
                { "id": "system" },
                { "id": "sun", "parent": "system", "body": { "radius": 7e8, "luminosity": 3.8e26 } },
                { "id": "inner-view", "parent": "system", "position": [{{0.4 * Au}}, 0, 0], "walkable": true },
                { "id": "station", "parent": "system", "position": [{{Au}}, 0, 0], "walkable": true },
                { "id": "ring", "parent": "station", "kind": "rotating", "angularVelocity": [0, 0, 0.31321], "model": "models/ring.glb", "walkable": true },
                { "id": "outer", "parent": "system", "position": [0, {{5.2 * Au}}, 0] },
                { "id": "outer-view", "parent": "outer", "position": [0, 0, 1e8], "walkable": true },
                { "id": "deep-view", "parent": "outer-view", "position": [1e6, 0, 0], "walkable": true }
              ],
              "spawn": { "frame": "ring", "marker": "Spawn" },
              "travelPoints": [
                { "id": "outer", "name": "Outer", "frame": "outer-view", "position": [0, 0, 0], "facing": [0, -1, 0] },
                { "id": "inner", "name": "Inner", "frame": "inner-view", "position": [5, 5, 5] },
                { "id": "near-ring", "name": "Near the ring", "frame": "station", "position": [0, 0, 10] }
              ]
            }
            """);
        using var world = Load(system);
        world.AddPlayer("a");
        world.AddPlayer("b");
        world.AddPlayer("c");
        world.Teleport("a", "outer");
        world.Teleport("b", "inner");
        world.Teleport("c", "near-ring");

        // a and b thrust about in open space; c drifts down the spin axis into the ring's hub.
        Run(world, 3, () =>
        {
            world.SetInput("a", CharacterInput.None with { Forward = 1, Up = 1, Thrust = 2, View = -Vector3d.UnitY });
            world.SetInput("b", CharacterInput.None with { Right = 1, Thrust = 2, View = -Vector3d.UnitZ });
            world.SetInput("c", CharacterInput.None with { Forward = 1, Thrust = 2, View = -Vector3d.UnitZ });
        });

        Assert.Equal("outer-view", State(world, "a").Frame);
        Assert.InRange(State(world, "a").Position.Length, 1, 100);
        Assert.Equal("inner-view", State(world, "b").Frame);
        Assert.Equal("ring", State(world, "c").Frame);
    }

    [Fact]
    public void A_travel_point_on_a_missing_marker_fails_when_the_world_loads()
    {
        var system = SystemDefinition.Parse("""
            {
              "name": "Broken",
              "frames": [ { "id": "s" }, { "id": "ring", "parent": "s", "model": "models/ring.glb", "walkable": true } ],
              "spawn": { "frame": "ring", "marker": "Spawn" },
              "travelPoints": [ { "id": "lost", "name": "Lost", "frame": "ring", "marker": "Nowhere" } ]
            }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => Load(system));
        Assert.Contains("lost", ex.Message);
        Assert.Contains("Nowhere", ex.Message);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0.3, -0.2, 0.9)]
    public void Orthogonal_is_a_unit_vector_perpendicular_to_its_argument(double x, double y, double z)
    {
        var v = new Vector3d(x, y, z);
        var o = GameWorld.Orthogonal(v);
        Assert.Equal(1, o.Length, 12);
        Assert.Equal(0, Vector3d.Dot(o, v), 12);
    }
}
