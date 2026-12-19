using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Characters;

/// <summary>
/// Where a player goes when sitting in a seat and getting up from it. A seat is a point on its cushion with an up and
/// a forward (see <c>ModelLayout.SeatMarkerPrefix</c>). Seated, the player is the crouched capsule resting on the
/// cushion; getting up, they step out in front of the seat. Pure functions.
/// </summary>
public static class Seating
{
    /// <summary>Gap left between the capsule and the cushion (m), so the seated body never presses into the seat.</summary>
    public const double Clearance = 0.02;

    /// <summary>How far in front of the seat point a player getting up stands (m): clear of the cushion's front edge.</summary>
    public const double StepOut = 0.6;

    /// <summary>Height above the cushion of the point a player aims at to sit (m): the middle of a seated body.</summary>
    public const double AimHeight = 0.35;

    /// <summary>Body centre of a player seated on <paramref name="seat"/> (crouched capsule, resting on the cushion).</summary>
    public static Vector3d SeatedCentre(Vector3d seat, Vector3d up, CharacterSettings s) =>
        seat + up * (s.CrouchHeight / 2 + Clearance);

    /// <summary>The point a player looks at to sit in the seat.</summary>
    public static Vector3d AimPoint(Vector3d seat, Vector3d up) => seat + up * AimHeight;

    /// <summary>
    /// Body centre of a player who has got up, still crouched, in front of the seat: on the floor
    /// <paramref name="floorBelow"/> metres below the seat point if there is one, else level with the seated body.
    /// </summary>
    public static Vector3d StandUpCentre(Vector3d seat, Vector3d up, Vector3d forward, double? floorBelow, CharacterSettings s) =>
        seat + forward * StepOut + up * (s.CrouchHeight / 2 + Clearance - (floorBelow ?? 0));

    /// <summary>What interact offers in front of a seat: the pilot's seat by name, any other plainly.</summary>
    public static string Prompt(string seatName) =>
        seatName.StartsWith("Seat.Pilot", StringComparison.Ordinal) ? "Take the pilot's seat" : "Sit down";
}
