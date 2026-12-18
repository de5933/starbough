using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>
/// Ring habitat dimensions in metres. Spin axis is +Z through the origin. With <see cref="ArcDegrees"/> it is a
/// short arc-module instead of a full ring: <see cref="DeckSegments"/> (odd) segments centred on the spoke,
/// closed by end bulkheads and balanced by a co-rotating ballast block opposite.
/// </summary>
public sealed record RingParameters(
    float DeckRadius,
    float DeckWidth,
    float DeckHeight,
    int DeckSegments,
    float HubRadius,
    float HubLength,
    int HubSegments,
    float SpokeAngleDegrees,
    float SpokeDepth,
    float SpawnAngleDegrees,
    float? ArcDegrees = null,
    int FloorWindowCount = 4)
{
    public static readonly RingParameters Default = new(
        DeckRadius: 100, DeckWidth: 12, DeckHeight: 5, DeckSegments: 120,
        HubRadius: 12, HubLength: 12, HubSegments: 24,
        SpokeAngleDegrees: 90, SpokeDepth: 3, SpawnAngleDegrees: 84);

    /// <summary>
    /// Fallen Branch's Safford network standard: 0.5 g at 111.8 m from 2.000 rpm (ω²r = 4.904 m/s²). One deck,
    /// 20 m wide (the canon 5-deck tube is 22.5 m across at its widest), in place of the canon's stack of decks.
    /// </summary>
    public static readonly RingParameters Safford = Default with { DeckRadius = 111.8f, DeckWidth = 20 };

    /// <summary>
    /// A Safford arc-module spanning <paramref name="arcDegrees"/>: the smallest odd number of segments no wider
    /// than about 3° (so the spoke sits on the middle one), one floor pane, and the spawn two segments
    /// antispinward of the spoke, facing it.
    /// </summary>
    public static RingParameters SaffordArc(float arcDegrees)
    {
        var segments = (int)MathF.Ceiling(arcDegrees / 3f);
        segments += 1 - segments % 2;
        var step = arcDegrees / segments;
        return Safford with
        {
            ArcDegrees = arcDegrees,
            DeckSegments = segments,
            SpawnAngleDegrees = Safford.SpokeAngleDegrees - 2 * step,
            FloorWindowCount = 1,
        };
    }
}

/// <summary>
/// Lays out a spinning ring: a deck of box segments (floor, side walls, ceiling), a hub drum on the axis
/// with a docking port in its north (+Z) cap, and one spoke shaft with a ladder between them. Boxes use a
/// local basis per angle: X tangential (spinward), Y radially inward (local "up" on the deck), Z along the
/// spin axis. Three chairs face the south side wall's window nearest the spawn. A bounds box claims the habitat for the ring's frame. An arc-module (see
/// <see cref="RingParameters.ArcDegrees"/>) has deck segments only across its arc, centred on the spoke, end
/// bulkheads, a ballast block on a truss opposite the arc, and bounds round the arc and the hub-to-ballast spine.
/// </summary>
public static class RingLayout
{
    private const float Shell = 0.3f;

    /// <summary>Half the side of the square docking port on the axis, in the north hub cap.</summary>
    public const float PortHalfSize = 1.2f;

    /// <summary>How far past the hub cap (along +Z) the ring's bounds reach, overlapping a docked ship's.</summary>
    public const float BoundsReach = 0.2f;

    // Side-wall windows in every WallWindowEvery-th deck segment (both walls), sized like the ship's:
    // sill above the deck, height, and length along the deck.
    public const int WallWindowEvery = 4;
    public const float WindowSill = 1.0f, WindowHeight = 1.6f, WallWindowLength = 3.4f;

    // Glass panes in the deck floor: FloorWindowCount of them, evenly spaced, the first one segment
    // spinward of the spawn (between it and the spoke). Length along the deck, width across it.
    public const int FloorWindowCount = 4;
    public const float FloorWindowLength = 3f, FloorWindowWidth = 2.5f;

    // Chairs by the side-wall window nearest the spawn: how many, how far apart along the deck, how far from the wall.
    public const int LoungeSeats = 3;
    public const float LoungeSpacing = 1.0f, LoungeFromWall = 1.4f;

    /// <summary>Side of the arc-module's cubic ballast block (inert quarried rock in a shell).</summary>
    public const float BallastSize = 8f;

    public static BoxModel Build(RingParameters p)
    {
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        var spoke = Deg(p.SpokeAngleDegrees);

        var halfW = p.DeckWidth / 2;
        var ceilingR = p.DeckRadius - p.DeckHeight;
        var arc = p.ArcDegrees is { } arcDegrees ? Deg(arcDegrees) : (float?)null;
        if (arc is not null && p.DeckSegments % 2 == 0)
        {
            throw new ArgumentException("An arc-module needs an odd number of deck segments, so the spoke is on the middle one");
        }

        var deckStep = arc is { } span ? span / p.DeckSegments : 2 * MathF.PI / p.DeckSegments;
        var firstAngle = arc is { } span2 ? spoke - span2 / 2 + deckStep / 2 : 0f; // centre of segment 0
        var hubStep = 2 * MathF.PI / p.HubSegments;
        var shaftWidth = 2 * p.HubRadius * MathF.Tan(hubStep / 2); // one hub segment wide
        var shaftDepth = p.SpokeDepth;
        var spokeDeckIndex = (int)MathF.Round((spoke - firstAngle) / deckStep);
        var spokeHubIndex = (int)MathF.Round(spoke / hubStep);
        var floorWindowFirst = (int)MathF.Round((Deg(p.SpawnAngleDegrees) - firstAngle) / deckStep) + 1;
        var floorWindows = Enumerable.Range(0, p.FloorWindowCount)
            .Select(k => (floorWindowFirst + k * p.DeckSegments / p.FloorWindowCount) % p.DeckSegments)
            .ToHashSet();

        for (var i = 0; i < p.DeckSegments; i++)
        {
            var a = firstAngle + i * deckStep;
            var floorLen = 2 * p.DeckRadius * MathF.Tan(deckStep / 2);
            var stripe = i / 5 % 2 == 0 ? "DeckA" : "DeckB";
            if (floorWindows.Contains(i))
            {
                AddPanelWithHole(boxes, $"Floor.{i:000}", stripe, a, p.DeckRadius + Shell, floorLen, p.DeckWidth + 2 * Shell,
                    FloorWindowLength, FloorWindowWidth, thickness: 2 * Shell, pane: $"FloorWindow.{i:000}-col");
            }
            else
            {
                boxes.Add(Box($"Floor.{i:000}-col", stripe, a, p.DeckRadius + Shell, 0, 0, new Vector3(floorLen, 2 * Shell, p.DeckWidth + 2 * Shell)));
            }

            var wallOuter = p.DeckRadius + Shell;
            var wallInner = ceilingR - Shell;
            var wallLen = 2 * wallOuter * MathF.Tan(deckStep / 2);
            foreach (var side in new[] { -1, 1 })
            {
                var name = side < 0 ? "S" : "N";
                var z = side * (halfW + Shell / 2);
                if (i % WallWindowEvery == WallWindowEvery / 2)
                {
                    AddWallWithWindow(boxes, name, i, a, z, wallLen, wallInner, wallOuter, p.DeckRadius);
                }
                else
                {
                    boxes.Add(Box($"Wall{name}.{i:000}-col", "Wall", a, (wallOuter + wallInner) / 2, z, 0,
                        new Vector3(wallLen, wallOuter - wallInner, Shell)));
                }
            }

            var ceilLen = 2 * ceilingR * MathF.Tan(deckStep / 2);
            var ceilCentre = ceilingR - Shell / 2;
            if (i == spokeDeckIndex)
            {
                AddPanelWithHole(boxes, $"Ceiling.{i:000}", "Ceiling", a, ceilCentre, ceilLen, p.DeckWidth, shaftWidth, shaftDepth);
            }
            else
            {
                boxes.Add(Box($"Ceiling.{i:000}-col", "Ceiling", a, ceilCentre, 0, 0, new Vector3(ceilLen, Shell, p.DeckWidth)));
            }
        }

        // Hub drum: inner surface at HubRadius, capped at both ends.
        var hubLen = 2 * (p.HubRadius + Shell) * MathF.Tan(hubStep / 2);
        for (var i = 0; i < p.HubSegments; i++)
        {
            var a = i * hubStep;
            var centre = p.HubRadius + Shell / 2;
            if (i == spokeHubIndex)
            {
                AddPanelWithHole(boxes, $"Hub.{i:000}", "Hub", a, centre, hubLen, p.HubLength, shaftWidth, shaftDepth);
            }
            else
            {
                boxes.Add(Box($"Hub.{i:000}-col", "Hub", a, centre, 0, 0, new Vector3(hubLen, Shell, p.HubLength)));
            }
        }

        // Hub caps. The north one has a square docking port on the axis: four boxes round the hole.
        var capSize = 2 * (p.HubRadius + Shell) + 1;
        var capZ = p.HubLength / 2 + Shell / 2;
        boxes.Add(new BoxNode("HubCapS-col", "Hub", new Vector3(0, 0, -capZ), Quaternion.Identity, new Vector3(capSize, capSize, Shell)));
        var strip = capSize / 2 - PortHalfSize;
        foreach (var side in new[] { -1, 1 })
        {
            var offset = PortHalfSize + strip / 2;
            boxes.Add(new BoxNode($"HubCapN{(side < 0 ? "W" : "E")}-col", "Hub", new Vector3(side * offset, 0, capZ), Quaternion.Identity,
                new Vector3(strip, capSize, Shell)));
            boxes.Add(new BoxNode($"HubCapN{(side < 0 ? "S" : "N")}-col", "Hub", new Vector3(0, side * offset, capZ), Quaternion.Identity,
                new Vector3(2 * PortHalfSize, strip, Shell)));
        }

        // The ring's frame owns the habitat: the deck's radius and the hub's length, plus a little past the port.
        var reach = p.DeckRadius + Shell + 1;
        var boundsZ = Math.Max(halfW + Shell, p.HubLength / 2 + Shell) + BoundsReach;
        if (arc is { } arcSpan)
        {
            AddArcEnds(boxes, p, spoke, arcSpan, boundsZ);
        }
        else
        {
            boxes.Add(new BoxNode("Habitat-bounds", "Bounds", Vector3.Zero, Quaternion.Identity, new Vector3(2 * reach, 2 * reach, 2 * boundsZ)));
        }

        // Spoke shaft from the hub surface to the deck ceiling.
        var shaftOuter = ceilingR + Shell;
        var shaftInner = p.HubRadius;
        var shaftCentre = (shaftOuter + shaftInner) / 2;
        var shaftLen = shaftOuter - shaftInner;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"Spoke{(side < 0 ? "Aft" : "Fore")}-col", "Spoke", spoke, shaftCentre, 0, side * (shaftWidth / 2 + Shell / 2),
                new Vector3(Shell, shaftLen, shaftDepth + 2 * Shell)));
            boxes.Add(Box($"Spoke{(side < 0 ? "S" : "N")}-col", "Spoke", spoke, shaftCentre, side * (shaftDepth / 2 + Shell / 2), 0,
                new Vector3(shaftWidth, shaftLen, Shell)));
        }

        // Ladder from the deck floor to inside the hub, against the spinward wall: climbing toward the
        // hub, Coriolis pushes you spinward, into the ladder.
        var ladderOuter = p.DeckRadius;
        var ladderInner = p.HubRadius - 1.5f;
        var ladderCentre = (ladderOuter + ladderInner) / 2;
        var ladderLen = ladderOuter - ladderInner;
        var railT = shaftWidth / 2 - 0.12f;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"LadderRail{(side < 0 ? "S" : "N")}", "Ladder", spoke, ladderCentre, side * 0.3f, railT, new Vector3(0.06f, ladderLen, 0.06f)));
        }

        var rung = 0;
        for (var r = ladderOuter - 0.3f; r > ladderInner; r -= 0.35f)
        {
            boxes.Add(Box($"LadderRung.{rung++:000}", "Ladder", spoke, r, 0, railT, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        // Climbable volume. Climb along local +Y (toward the hub); the centre line is where you hang,
        // 0.4 m in front of the rungs, which lie along local +X. It reaches 2 m either side of that line.
        boxes.Add(Box("Spoke-ladder", "Ladder", spoke, ladderCentre, 0, railT - 0.4f, new Vector3(4, ladderLen, shaftDepth)));

        AddPortLadder(boxes, p, spoke);

        // Spawn on the deck floor, facing (local -Z) spinward toward the spoke.
        var spawnA = Deg(p.SpawnAngleDegrees);
        var up = Inward(spawnA);
        var back = -Tangent(spawnA);
        markers.Add(new MarkerNode("Spawn", Radial(spawnA) * p.DeckRadius, Basis(Vector3.Cross(up, back), up, back)));

        // A row of chairs facing the south (−Z) side wall's window nearest the spawn (the antispinward one on a tie).
        var spawnIndex = (int)MathF.Round((spawnA - firstAngle) / deckStep);
        var lounge = Enumerable.Range(0, p.DeckSegments)
            .Where(i => i % WallWindowEvery == WallWindowEvery / 2)
            .OrderBy(i => Math.Abs(i - spawnIndex)).ThenBy(i => i)
            .First();
        var loungeA = firstAngle + lounge * deckStep;
        for (var k = 0; k < LoungeSeats; k++)
        {
            var t = (k - (LoungeSeats - 1) / 2f) * LoungeSpacing;
            var seat = Radial(loungeA) * (p.DeckRadius - ChairLayout.SeatHeight) + Tangent(loungeA) * t + Vector3.UnitZ * (-halfW + LoungeFromWall);
            ChairLayout.Add(boxes, markers, $"Seat.{k:000}", $"Lounge{k}", seat, Inward(loungeA), -Vector3.UnitZ);
        }

        return new BoxModel(boxes, markers);
    }

    /// <summary>
    /// What closes an arc-module: a bulkhead across the deck's cross-section at each end of the arc, a ballast
    /// block on a truss from the hub diametrically opposite the spoke (the co-rotating balance weight; the
    /// canon's counter-rotating pair is left out), and bounds: one box round the arc, one along the
    /// spine from the deck through the hub to the ballast.
    /// </summary>
    private static void AddArcEnds(List<BoxNode> boxes, RingParameters p, float spoke, float arc, float boundsZ)
    {
        var halfW = p.DeckWidth / 2;
        var inner = p.DeckRadius - p.DeckHeight - Shell; // the side walls' inner edge
        var outer = p.DeckRadius + 2 * Shell; // the floor's underside
        foreach (var side in new[] { -1, 1 })
        {
            // Just outside the end of the arc, a shell thick, square to the deck there.
            var end = spoke + side * arc / 2;
            boxes.Add(Box($"EndWall{(side < 0 ? "Aft" : "Fore")}-col", "Wall", end, (inner + outer) / 2, 0, side * Shell / 2,
                new Vector3(Shell, outer - inner, p.DeckWidth + 2 * Shell)));
        }

        var opposite = spoke + MathF.PI;
        var ballastCentre = p.DeckRadius - p.DeckHeight / 2;
        boxes.Add(Box("Ballast-col", "Ballast", opposite, ballastCentre, 0, 0, new Vector3(BallastSize, BallastSize, BallastSize)));
        var trussInner = p.HubRadius + Shell;
        var trussOuter = ballastCentre - BallastSize / 2;
        boxes.Add(Box("BallastTruss-col", "Spoke", opposite, (trussInner + trussOuter) / 2, 0, 0, new Vector3(1.5f, trussOuter - trussInner, 1.5f)));

        // Bounds round the arc: radially from just inside the ceiling to just outside the floor, along the chord.
        var half = arc / 2;
        var arcInner = inner * MathF.Cos(half) - 1;
        var arcOuter = outer + 1;
        var arcLength = 2 * (outer * MathF.Sin(half) + Shell) + 2;
        boxes.Add(Box("Arc-bounds", "Bounds", spoke, (arcInner + arcOuter) / 2, 0, 0, new Vector3(arcLength, arcOuter - arcInner, 2 * boundsZ)));

        // The spine: from the deck at the spoke, through the hub, to past the ballast; as wide as the hub.
        var spineOut = p.DeckRadius + 1;
        var spineBack = ballastCentre + BallastSize / 2 + 1;
        var spineWidth = 2 * (p.HubRadius + Shell + 1);
        boxes.Add(Box("Spine-bounds", "Bounds", spoke, (spineOut - spineBack) / 2, 0, 0, new Vector3(spineWidth, spineOut + spineBack, 2 * boundsZ)));
    }

    /// <summary>
    /// A ladder up the inside of the north hub cap, in line with the spoke: from the hub floor to the
    /// docking port on the axis. Climbing off the top while facing the cap pushes you through the port.
    /// </summary>
    private static void AddPortLadder(List<BoxNode> boxes, RingParameters p, float angle)
    {
        var capInner = p.HubLength / 2;
        var rungZ = capInner - 0.12f;
        var toward = Vector3.UnitZ; // from the climbing line to the rungs
        var up = Inward(angle);
        var basis = Basis(toward, up, Vector3.Cross(toward, up));

        var top = PortHalfSize + 0.2f; // last rung just below the port's edge
        var railCentre = (p.HubRadius + top) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"PortLadderRail{(side < 0 ? "W" : "E")}", "Ladder",
                Radial(angle) * railCentre + Tangent(angle) * (side * 0.3f) + Vector3.UnitZ * rungZ, basis,
                new Vector3(0.06f, p.HubRadius - top, 0.06f)));
        }

        var rung = 0;
        for (var r = p.HubRadius - 0.3f; r >= top; r -= 0.35f)
        {
            boxes.Add(new BoxNode($"PortLadderRung.{rung++:000}", "Ladder", Radial(angle) * r + Vector3.UnitZ * rungZ, basis,
                new Vector3(0.04f, 0.04f, 0.6f)));
        }

        // Climb along local +Y toward the axis, hanging 0.4 m in front of the rungs. It ends 0.15 m short of
        // the axis: stepping off there, the push-off's drift "up" centres you in the port as you pass it.
        const float end = 0.15f;
        var volumeCentre = (p.HubRadius + end) / 2;
        boxes.Add(new BoxNode("Port-ladder", "Ladder", Radial(angle) * volumeCentre + Vector3.UnitZ * (rungZ - 0.4f), basis,
            new Vector3(1.6f, p.HubRadius - end, 3)));
    }

    /// <summary>
    /// A panel in the local tangential/axial plane with a centred rectangular hole, as four boxes, and
    /// optionally a glass pane named <paramref name="pane"/> filling the hole.
    /// </summary>
    private static void AddPanelWithHole(List<BoxNode> boxes, string name, string material, float angle, float radius,
        float length, float width, float holeLength, float holeWidth, float thickness = Shell, string? pane = null)
    {
        var sideZ = (width - holeWidth) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"{name}{(side < 0 ? "S" : "N")}-col", material, angle, radius, side * (holeWidth / 2 + sideZ / 2), 0,
                new Vector3(length, thickness, sideZ)));
        }

        var sideT = (length - holeLength) / 2;
        if (sideT > 0.01f)
        {
            foreach (var side in new[] { -1, 1 })
            {
                boxes.Add(Box($"{name}{(side < 0 ? "Aft" : "Fore")}-col", material, angle, radius, 0, side * (holeLength / 2 + sideT / 2),
                    new Vector3(sideT, thickness, holeWidth)));
            }
        }

        if (pane is not null)
        {
            boxes.Add(Box(pane, "Glass", angle, radius, 0, 0, new Vector3(holeLength, thickness, holeWidth)));
        }
    }

    /// <summary>
    /// One deck segment's side wall (at axial <paramref name="z"/>) as panels round a glazed window: the sill
    /// <see cref="WindowSill"/> above the deck, <see cref="WindowHeight"/> tall, <see cref="WallWindowLength"/> long.
    /// </summary>
    private static void AddWallWithWindow(List<BoxNode> boxes, string side, int i, float angle, float z,
        float length, float inner, float outer, float deckRadius)
    {
        var sill = deckRadius - WindowSill; // radius of the window's lower edge (radii fall toward the axis)
        var head = sill - WindowHeight;
        var half = WallWindowLength / 2;
        void Panel(string name, string material, float r0, float r1, float t0, float t1) =>
            boxes.Add(Box(name, material, angle, (r0 + r1) / 2, z, (t0 + t1) / 2, new Vector3(t1 - t0, r1 - r0, Shell)));

        Panel($"Wall{side}.{i:000}Below-col", "Wall", sill, outer, -length / 2, length / 2);
        Panel($"Wall{side}.{i:000}Above-col", "Wall", inner, head, -length / 2, length / 2);
        Panel($"Wall{side}.{i:000}Aft-col", "Wall", head, sill, -length / 2, -half);
        Panel($"Wall{side}.{i:000}Fore-col", "Wall", head, sill, half, length / 2);
        Panel($"Window{side}.{i:000}-col", "Glass", head, sill, -half, half);
    }

    private static BoxNode Box(string name, string material, float angle, float radius, float z, float tangentialOffset, Vector3 size)
    {
        var position = Radial(angle) * radius + Vector3.UnitZ * z + Tangent(angle) * tangentialOffset;
        return new BoxNode(name, material, position, Basis(Tangent(angle), Inward(angle), Vector3.UnitZ), size);
    }

    private static float Deg(float degrees) => degrees * MathF.PI / 180;
    private static Vector3 Radial(float a) => new(MathF.Cos(a), MathF.Sin(a), 0);
    private static Vector3 Inward(float a) => -Radial(a);
    private static Vector3 Tangent(float a) => new(-MathF.Sin(a), MathF.Cos(a), 0);
    private static Quaternion Basis(Vector3 x, Vector3 y, Vector3 z) => BoxModel.Basis(x, y, z);
}
