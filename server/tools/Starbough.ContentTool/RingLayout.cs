using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>Ring habitat dimensions in metres. Spin axis is +Z through the origin.</summary>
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
    float SpawnAngleDegrees)
{
    public static readonly RingParameters Default = new(
        DeckRadius: 100, DeckWidth: 12, DeckHeight: 5, DeckSegments: 120,
        HubRadius: 12, HubLength: 12, HubSegments: 24,
        SpokeAngleDegrees: 90, SpokeDepth: 3, SpawnAngleDegrees: 84);
}

/// <summary>
/// Lays out a spinning ring: a deck of box segments (floor, side walls, ceiling), a hub drum on the axis
/// with a docking port in its north (+Z) cap, and one spoke shaft with a ladder between them. Boxes use a
/// local basis per angle: X tangential (spinward), Y radially inward (local "up" on the deck), Z along the
/// spin axis. A bounds box claims the habitat for the ring's frame.
/// </summary>
public static class RingLayout
{
    private const float Shell = 0.3f;

    /// <summary>Half the side of the square docking port on the axis, in the north hub cap.</summary>
    public const float PortHalfSize = 1.2f;

    /// <summary>How far past the hub cap (along +Z) the ring's bounds reach, overlapping a docked ship's.</summary>
    public const float BoundsReach = 0.2f;

    public static BoxModel Build(RingParameters p)
    {
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        var spoke = Deg(p.SpokeAngleDegrees);

        var halfW = p.DeckWidth / 2;
        var ceilingR = p.DeckRadius - p.DeckHeight;
        var deckStep = 2 * MathF.PI / p.DeckSegments;
        var hubStep = 2 * MathF.PI / p.HubSegments;
        var shaftWidth = 2 * p.HubRadius * MathF.Tan(hubStep / 2); // one hub segment wide
        var shaftDepth = p.SpokeDepth;
        var spokeDeckIndex = (int)MathF.Round(spoke / deckStep);
        var spokeHubIndex = (int)MathF.Round(spoke / hubStep);

        for (var i = 0; i < p.DeckSegments; i++)
        {
            var a = i * deckStep;
            var floorLen = 2 * p.DeckRadius * MathF.Tan(deckStep / 2);
            var stripe = i / 5 % 2 == 0 ? "DeckA" : "DeckB";
            boxes.Add(Box($"Floor.{i:000}-col", stripe, a, p.DeckRadius + Shell, 0, 0, new Vector3(floorLen, 2 * Shell, p.DeckWidth + 2 * Shell)));

            var wallOuter = p.DeckRadius + Shell;
            var wallInner = ceilingR - Shell;
            var wallLen = 2 * wallOuter * MathF.Tan(deckStep / 2);
            foreach (var side in new[] { -1, 1 })
            {
                boxes.Add(Box($"Wall{(side < 0 ? "S" : "N")}.{i:000}-col", "Wall", a, (wallOuter + wallInner) / 2, side * (halfW + Shell / 2), 0,
                    new Vector3(wallLen, wallOuter - wallInner, Shell)));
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
        boxes.Add(new BoxNode("Habitat-bounds", "Bounds", Vector3.Zero, Quaternion.Identity, new Vector3(2 * reach, 2 * reach, 2 * boundsZ)));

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

        return new BoxModel(boxes, markers);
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

    /// <summary>A panel in the local tangential/axial plane with a centred rectangular hole, as four boxes.</summary>
    private static void AddPanelWithHole(List<BoxNode> boxes, string name, string material, float angle, float radius,
        float length, float width, float holeLength, float holeWidth)
    {
        var sideZ = (width - holeWidth) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"{name}{(side < 0 ? "S" : "N")}-col", material, angle, radius, side * (holeWidth / 2 + sideZ / 2), 0,
                new Vector3(length, Shell, sideZ)));
        }

        var sideT = (length - holeLength) / 2;
        if (sideT > 0.01f)
        {
            foreach (var side in new[] { -1, 1 })
            {
                boxes.Add(Box($"{name}{(side < 0 ? "Aft" : "Fore")}-col", material, angle, radius, 0, side * (holeLength / 2 + sideT / 2),
                    new Vector3(sideT, Shell, holeWidth)));
            }
        }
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
