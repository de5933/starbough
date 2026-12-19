using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>
/// A chair: a seat marker (content/README.md: <c>Seat*</c>, on the cushion, local +Y up, −Z the way you face) and
/// the chair round it as collider boxes: a cushion, a backrest behind it and a pedestal down to the floor. The
/// cushion's centre is a little behind the seat point, so a seated player's capsule (0.3 m radius) clears the
/// backrest.
/// </summary>
public static class ChairLayout
{
    /// <summary>Height of the seat point (the cushion's top) above the floor (m).</summary>
    public const float SeatHeight = 0.45f;

    /// <summary>Cushion width and depth, and thickness (m).</summary>
    public const float CushionSize = 0.5f, CushionThickness = 0.08f;

    /// <summary>How far behind the seat point the cushion's centre is (m).</summary>
    public const float CushionBack = 0.1f;

    /// <summary>Backrest height above the cushion and thickness (m).</summary>
    public const float BackHeight = 0.65f, BackThickness = 0.08f;

    /// <summary>
    /// Adds a chair whose seat point is <paramref name="seat"/> (on the cushion, <see cref="SeatHeight"/> above the
    /// floor), upright along <paramref name="up"/> and facing <paramref name="forward"/> (unit, perpendicular).
    /// The marker is named <paramref name="marker"/> (it must start with "Seat"); the boxes <c>Chair.{label}…-col</c>.
    /// </summary>
    public static void Add(List<BoxNode> boxes, List<MarkerNode> markers, string marker, string label, Vector3 seat, Vector3 up, Vector3 forward)
    {
        if (!marker.StartsWith("Seat", StringComparison.Ordinal))
        {
            throw new ArgumentException("Seat markers start with \"Seat\"", nameof(marker));
        }

        var back = -forward;
        var right = Vector3.Cross(up, back);
        var basis = BoxModel.Basis(right, up, back); // local X right, Y up, Z back: the seated player's view is local −Z
        markers.Add(new MarkerNode(marker, seat, basis));

        var cushion = seat + back * CushionBack;
        boxes.Add(new BoxNode($"Chair.{label}Cushion-col", "Chair", cushion - up * (CushionThickness / 2), basis,
            new Vector3(CushionSize, CushionThickness, CushionSize)));
        boxes.Add(new BoxNode($"Chair.{label}Back-col", "Chair", cushion + back * (CushionSize / 2 + BackThickness / 2) + up * (BackHeight / 2), basis,
            new Vector3(CushionSize, BackHeight, BackThickness)));
        var post = SeatHeight - CushionThickness;
        boxes.Add(new BoxNode($"Chair.{label}Post-col", "Chair", cushion - up * (CushionThickness + post / 2), basis,
            new Vector3(0.1f, post, 0.1f)));
    }
}
