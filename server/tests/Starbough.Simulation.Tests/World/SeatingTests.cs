using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.World;

/// <summary>Sitting in the sample's chairs (the ring's window lounge, the ship's flight deck) and getting up again.</summary>
public class SeatingTests
{
    private const double Dt = 1.0 / 60;
    private static readonly CharacterSettings Settings = new();
    private static readonly string Root = ContentPaths.Root();

    private static GameWorld CreateWorld(double startTime = 0)
    {
        var system = SystemDefinition.Load(Path.Combine(Root, "systems", "sample.system.json"));
        return new GameWorld(system, model => ModelLayout.Load(Path.Combine(Root, model)), startTime: startTime);
    }

    private static Marker Seat(string model, string name) =>
        ModelLayout.Load(Path.Combine(Root, "models", model)).Seats.Single(s => s.Name == name);

    private static EntityState State(GameWorld world, string id) => world.Snapshot().Single(e => e.Id == id);

    private static void Run(GameWorld world, double seconds, Action? eachTick = null)
    {
        var end = world.Time + seconds;
        while (world.Time < end - 1e-9)
        {
            eachTick?.Invoke();
            world.Step(Dt);
        }
    }

    /// <summary>The view from the player's eye to the middle of the seat.</summary>
    private static Vector3d LookAt(EntityState player, Marker seat) =>
        (Seating.AimPoint(seat.Position, seat.Up) - (player.Position + player.Player!.Up * player.Player.EyeOffset)).Normalized();

    /// <summary>Body centre of a player standing on the floor <paramref name="ahead"/> m in front of the seat (floor 0.45 m below the seat point).</summary>
    private static Vector3d InFrontOf(Marker seat, double ahead) =>
        seat.Position + seat.Forward * ahead + seat.Up * (Settings.Height / 2 + 0.02 - 0.45);

    [Fact]
    public void Seating_puts_the_body_on_the_cushion_and_getting_up_steps_out_onto_the_floor()
    {
        var seat = new Vector3d(1, 2, 3);
        var up = Vector3d.UnitY;
        var forward = -Vector3d.UnitZ;
        TestMath.Close(seat + up * (Settings.CrouchHeight / 2 + Seating.Clearance), Seating.SeatedCentre(seat, up, Settings), 1e-12);
        var standing = Seating.StandUpCentre(seat, up, forward, 0.45, Settings);
        TestMath.Close(seat + forward * Seating.StepOut + up * (Settings.CrouchHeight / 2 + Seating.Clearance - 0.45), standing, 1e-12);
        Assert.Equal(seat.Y + Settings.CrouchHeight / 2 + Seating.Clearance, Seating.StandUpCentre(seat, up, forward, null, Settings).Y, 12);
        Assert.Equal("Take the pilot's seat", Seating.Prompt("Seat.Pilot"));
        Assert.Equal("Sit down", Seating.Prompt("Seat.002"));
    }

    [Fact]
    public void Sitting_in_a_ring_chair_holds_you_on_it_facing_the_window_and_you_get_up_onto_the_deck()
    {
        using var world = CreateWorld();
        var seat = Seat("ring.glb", "Seat.001");
        world.AddPlayer("p", InFrontOf(seat, 1.3), "ring");
        Run(world, 1);
        var standing = State(world, "p");
        Assert.True(standing.Player!.Grounded);
        world.SetInput("p", CharacterInput.None with { View = LookAt(standing, seat) }, "ring");
        world.Step(Dt);
        Assert.Equal("Sit down", world.Entities.OfType<Player>().Single().Interaction);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = LookAt(State(world, "p"), seat) }, "ring");
        world.Step(Dt);
        var seated = State(world, "p");
        Assert.Equal(CharacterMode.Seated, seated.Player!.Mode);
        Assert.True(seated.Player.Crouching);
        Assert.Equal(1, seated.Player.Teleport!.Seq); // the view is turned to face the way the seat faces
        TestMath.Close(seat.Forward, seated.Player.Teleport.Facing, 1e-9);

        // Held on the seat, at rest in the spinning ring, looking about freely.
        var held = Seating.SeatedCentre(seat.Position, seat.Up, Settings);
        Run(world, 3, () => world.SetInput("p", CharacterInput.None with { Forward = 1, View = seat.Up + seat.Forward, Jump = false }, "ring"));
        seated = State(world, "p");
        Assert.Equal(CharacterMode.Seated, seated.Player!.Mode);
        TestMath.Close(held, seated.Position, 1e-3);
        Assert.True(seated.Velocity.Length < 1e-3);
        TestMath.Close(seat.Up, seated.Player.Up, 1e-9);
        TestMath.Close(seat.Forward, seated.Player.Facing, 1e-9); // the body faces the seat's way, wherever you look
        TestMath.Close((seat.Up + seat.Forward).Normalized(), seated.Player.Look, 1e-9);
        Assert.Equal("Stand up", world.Entities.OfType<Player>().Single().Interaction);

        world.SetInput("p", CharacterInput.None with { Interact = true, View = seat.Forward }, "ring");
        Run(world, 1.5, () => world.SetInput("p", CharacterInput.None with { View = seat.Forward }, "ring"));
        var up = State(world, "p");
        Assert.Equal(CharacterMode.Walking, up.Player!.Mode);
        Assert.True(up.Player.Grounded);
        Assert.False(up.Player.Crouching); // stood up straight
        var offset = up.Position - seat.Position;
        Assert.InRange(Vector3d.Dot(offset, seat.Forward), Seating.StepOut - 0.1, Seating.StepOut + 0.1);
        Assert.Equal(Settings.Height / 2 - 0.45, Vector3d.Dot(offset, seat.Up), 1); // on the deck
    }

    [Fact]
    public void A_taken_seat_is_not_offered()
    {
        using var world = CreateWorld();
        var seat = Seat("ring.glb", "Seat.001");
        world.AddPlayer("a", InFrontOf(seat, 1.3), "ring");
        world.AddPlayer("b", InFrontOf(seat, 1.3) + Vector3d.Cross(seat.Up, seat.Forward).Normalized() * 0.9, "ring");
        Run(world, 1);
        world.SetInput("a", CharacterInput.None with { Interact = true, View = LookAt(State(world, "a"), seat) }, "ring");
        world.Step(Dt);
        Assert.Equal(CharacterMode.Seated, State(world, "a").Player!.Mode);

        Run(world, 0.2, () => world.SetInput("b", CharacterInput.None with { Interact = true, View = LookAt(State(world, "b"), seat) }, "ring"));
        Assert.NotEqual(CharacterMode.Seated, State(world, "b").Player!.Mode);
        Assert.NotEqual("Sit down", world.Entities.OfType<Player>().Single(p => p.Id == "b").Interaction);
    }

    [Fact]
    public void The_pilots_seat_holds_you_through_the_burn_and_the_flip()
    {
        using var world = CreateWorld(startTime: 121); // burning out at 4.9 m/s², fore (+Y) up
        var pilot = Seat("ship.glb", "Seat.Pilot");
        world.AddPlayer("p", pilot.Position - pilot.Forward * 1.2 + pilot.Up * (Settings.Height / 2 + 0.02 - 0.45), "ship"); // behind the chair
        Run(world, 1);
        var standing = State(world, "p");
        Assert.True(standing.Player!.Grounded);
        world.SetInput("p", CharacterInput.None with { Interact = true, View = LookAt(standing, pilot) }, "ship");
        world.Step(Dt);
        Assert.Equal(CharacterMode.Seated, State(world, "p").Player!.Mode);
        Assert.Equal("Stand up", world.Entities.OfType<Player>().Single().Interaction);

        var held = Seating.SeatedCentre(pilot.Position, pilot.Up, Settings);
        var worst = 0.0;
        Run(world, 150.5 - world.Time, () => worst = Math.Max(worst, (State(world, "p").Position - held).Length)); // to the end of the flip
        var p = State(world, "p");
        Assert.Equal("ship", p.Frame);
        Assert.Equal(CharacterMode.Seated, p.Player!.Mode);
        Assert.True(worst < 1e-3, $"drifted {worst:G3} m off the seat");
    }

    [Fact]
    public void Standing_the_body_faces_the_look_levelled_and_keeps_its_heading_looking_straight_up()
    {
        using var world = CreateWorld();
        var seat = Seat("ring.glb", "Seat.001");
        world.AddPlayer("p", InFrontOf(seat, 1.3), "ring");
        Run(world, 1);
        var up = State(world, "p").Player!.Up;
        var level = Vector3d.Cross(up, Vector3d.UnitZ).Normalized(); // along the deck
        world.SetInput("p", CharacterInput.None with { View = (level + up * 0.8).Normalized() }, "ring");
        world.Step(Dt);
        var p = State(world, "p").Player!;
        TestMath.Close(level, p.Facing, 1e-6);
        TestMath.Close((level + up * 0.8).Normalized(), p.Look, 1e-9);

        world.SetInput("p", CharacterInput.None with { View = up }, "ring");
        world.Step(Dt);
        TestMath.Close(level, State(world, "p").Player!.Facing, 1e-3);
    }
}
