using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

/// <summary>Chairs in the generated models (tools/Starbough.ContentTool ChairLayout): seats you can sit in and get up from.</summary>
public class SeatModelTests
{
    private static readonly CharacterSettings Settings = new();

    public static readonly TheoryData<string, int> Models = new()
    {
        { "ship.glb", 4 },
        { "ring.glb", 3 },
        { "safford-ring-b.glb", 3 },
        { "safford-danu.glb", 3 },
        { "safford-obatala.glb", 3 },
        { "safford-enlil.glb", 3 },
    };

    private static ModelLayout Load(string file) => ModelLayout.Load(ContentPaths.Model(file));

    /// <summary>Distance from a point to an oriented box (0 inside it).</summary>
    private static double Distance(OrientedBox box, Vector3d point)
    {
        var p = box.Orientation.InverseRotate(point - box.Centre);
        var outside = new Vector3d(
            Math.Max(0, Math.Abs(p.X) - box.HalfExtents.X),
            Math.Max(0, Math.Abs(p.Y) - box.HalfExtents.Y),
            Math.Max(0, Math.Abs(p.Z) - box.HalfExtents.Z));
        return outside.Length;
    }

    /// <summary>The nearest collider to a capsule (centre, up, height) and its clearance: negative where they overlap.</summary>
    private static (string Name, double Clearance) Nearest(ModelLayout model, Vector3d centre, Vector3d up, double height)
    {
        var half = height / 2 - Settings.Radius;
        var axis = Enumerable.Range(0, 21).Select(i => centre + up * (half * (i / 10.0 - 1))).ToList();
        return model.Colliders
            .Select(c => (c.Name, Clearance: axis.Min(p => Distance(c, p)) - Settings.Radius))
            .MinBy(x => x.Clearance);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Each_seat_holds_a_seated_player_clear_of_everything_on_its_cushion(string file, int seats)
    {
        var model = Load(file);
        Assert.Equal(seats, model.Seats.Count());
        foreach (var seat in model.Seats)
        {
            var centre = Seating.SeatedCentre(seat.Position, seat.Up, Settings);
            var (name, clearance) = Nearest(model, centre, seat.Up, Settings.CrouchHeight);
            Assert.True(clearance >= 0.01, $"{file} {seat.Name}: the seated body is {clearance:F3} m from {name}");
            Assert.True(clearance <= Seating.Clearance + 1e-3, $"{file} {seat.Name}: the seated body hangs {clearance:F3} m clear of the nearest collider");
            Assert.StartsWith("Chair.", name, StringComparison.Ordinal); // it rests on its own cushion

            // The cushion is right under the seat point.
            var cushion = model.Colliders.Single(c => c.Name.StartsWith("Chair.", StringComparison.Ordinal) && c.Name.EndsWith("Cushion-col", StringComparison.Ordinal) && Distance(c, seat.Position) < 1e-3);
            Assert.True(Vector3d.Dot(cushion.Centre - seat.Position, seat.Up) < 0);
        }
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void There_is_room_to_stand_up_in_front_of_each_seat_with_a_floor_under_your_feet(string file, int seats)
    {
        var model = Load(file);
        Assert.Equal(seats, model.Seats.Count());
        foreach (var seat in model.Seats)
        {
            var floorBelow = 0.45; // the chairs' seat height
            var standing = Seating.StandUpCentre(seat.Position, seat.Up, seat.Forward, floorBelow, Settings) + seat.Up * ((Settings.Height - Settings.CrouchHeight) / 2);
            var (name, clearance) = Nearest(model, standing, seat.Up, Settings.Height);
            Assert.True(clearance >= 0.01 && clearance <= Seating.Clearance + 0.01, $"{file} {seat.Name}: standing up, {clearance:F3} m from {name} (should be just over the floor)");
            Assert.DoesNotContain("Chair.", name, StringComparison.Ordinal); // on the floor, not the chair
        }
    }

    [Fact]
    public void The_ship_has_a_pilots_seat_on_the_flight_deck_facing_the_console()
    {
        var ship = Load("ship.glb");
        var pilot = Assert.Single(ship.Seats, s => s.Name.StartsWith(ModelLayout.PilotSeatPrefix, StringComparison.Ordinal));
        TestMath.Close(Vector3d.UnitY, pilot.Up, 1e-6); // fore: "up" under thrust
        TestMath.Close(-Vector3d.UnitZ, pilot.Forward, 1e-6);
        Assert.Equal(4.45, pilot.Position.Y, 4); // on the top deck (floor y = 4)
        var console = Assert.Single(ship.Colliders, c => c.Name == "Console-col");
        Assert.True(Vector3d.Dot(console.Centre - pilot.Position, pilot.Forward) > 0.5);
    }
}
