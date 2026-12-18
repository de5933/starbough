using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>
/// A Safford wing's non-rotating works, in its station frame (origin at the spawn habitat's hub, +Z down toward the
/// host body, which is a sphere with no collider): the habitat anchor (a raft on the surface and a pier up to a
/// platform under the lowest hub's port), the bridge across the surface to the gate anchor and its gate chamber(s)
/// (Infrastructure §2.1: two anchors joined by a bridge; three chambers at Nova Reach, one per branch). At Nova Reach,
/// also the spine (the despun truss every ring turns about, up to a docking cap at its top) and Ring D's skeleton.
/// </summary>
/// <param name="HubZ">The rotating structures' hubs along the axis, lowest (largest z) last; the pier serves the last.</param>
/// <param name="LowestHalfDepth">The lowest structure's bounds half-depth: the ground clears its sweep by <see cref="AnchorLayout.Clearance"/>.</param>
/// <param name="SpineTop">Where the spine ends (Nova Reach), or null for no spine.</param>
/// <param name="RingDZ">Ring D's skeleton's middle along the axis, or null.</param>
public sealed record AnchorParameters(
    string Name,
    float[] HubZ,
    float LowestHalfDepth,
    int Chambers,
    float BridgeLength,
    float? SpineTop = null,
    float? RingDZ = null)
{
    /// <summary>Hub spacing for two 5-deck structures (bounds half-depth 11.75 m each) 15 m apart.</summary>
    public const float FiveDeckSpacing = 38.5f;

    /// <summary>Danu's and Obatala's wings: the arc-module's hub at the origin, one gate chamber.</summary>
    public static AnchorParameters Branch(string name) =>
        new(name, [0f], TubeParameters.ArcModule(20).BoundsHalfDepth, 1, 150);

    /// <summary>
    /// Nova Reach's wing, along the spine from its foot: Ring A's counter-rotating pair, its co-rotating pair, Ring B
    /// (the origin) and its twin, Ring C and its twin, then Ring D's unfinished skeleton and the docking cap.
    /// </summary>
    public static AnchorParameters NovaReach()
    {
        var five = TubeParameters.RingB.BoundsHalfDepth;
        var c = TubeParameters.RingC.BoundsHalfDepth;
        var d = SaffordTube.MinorRadius(25) + 0.6f;
        var ringC = -FiveDeckSpacing - five - 15 - c;
        var ringC2 = ringC - 2 * c - 15;
        var ringD = ringC2 - c - 15 - d;
        return new("nova-reach", [ringC2, ringC, -FiveDeckSpacing, 0, FiveDeckSpacing, 2 * FiveDeckSpacing], five, 3, 300,
            SpineTop: ringD - d - 20, RingDZ: ringD);
    }

    public float PierTop => HubZ[^1] + AnchorLayout.PierTopFromHub;

    /// <summary>The raft's top, the ground the station stands on: z along the station's +Z.</summary>
    public float Ground => HubZ[^1] + LowestHalfDepth + AnchorLayout.Clearance;
}

public static class AnchorLayout
{
    /// <summary>The pier platform's top, past the lowest structure's bounds (half-depth 11.75 m), under its hub's port.</summary>
    public const float PierTopFromHub = 13f;

    /// <summary>Clear space between the ground and the lowest structure's sweep.</summary>
    public const float Clearance = 35f;

    public const float PierWidth = 3f, PlatformLength = 8f, PlatformThickness = 0.5f;
    public const float HabitatRaft = 40f, RaftThickness = 1f, Foundation = 10f;
    public const float BridgeWidth = 4f, RailHeight = 1.1f;
    public const float GateRaftLength = 60f, ChamberSize = 20f, ChamberHeight = 12f, ChamberSpacing = 30f;
    public const float SpineHalf = 0.7f;

    public static BoxModel Build(AnchorParameters p)
    {
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        var ground = p.Ground;
        var up = -Vector3.UnitZ;

        // Habitat anchor: the raft (and the rock it is set into), the pier, its platform, and a ladder up it.
        Slab(boxes, "HabitatRaft-col", "Raft", Vector3.Zero, HabitatRaft, HabitatRaft, ground, ground + RaftThickness);
        Slab(boxes, "HabitatFoundation", "Rock", Vector3.Zero, HabitatRaft + 4, HabitatRaft + 4, ground + RaftThickness, ground + Foundation);
        boxes.Add(new BoxNode("Pier-col", "Pier", new Vector3(0, 0, (ground + p.PierTop) / 2 + PlatformThickness / 2), Quaternion.Identity,
            new Vector3(PierWidth, PierWidth, ground - p.PierTop - PlatformThickness)));
        boxes.Add(new BoxNode("PierPlatform-col", "Pier", new Vector3(0, 0, p.PierTop + PlatformThickness / 2), Quaternion.Identity,
            new Vector3(PlatformLength, PierWidth, PlatformThickness)));
        AddPierLadder(boxes, ground, p.PierTop + PlatformThickness);
        markers.Add(Facing("Anchor", new Vector3(-8, 0, ground), Vector3.UnitX));

        // The spine: from the platform up through every hub's ports to the docking cap.
        if (p.SpineTop is { } top)
        {
            SaffordLayout.AddTruss(boxes, "Spine", new Vector3(0, 0, p.PierTop), new Vector3(0, 0, top), SpineHalf, 0.2f);
            boxes.Add(new BoxNode("DockingCap-col", "Hub", new Vector3(0, 0, top - 1), Quaternion.Identity, new Vector3(8, 8, 2)));
        }

        // The bridge along +X across the surface to the gate anchor, railed both sides, lamps every 50 m.
        var bridgeStart = HabitatRaft / 2;
        var bridgeEnd = bridgeStart + p.BridgeLength;
        boxes.Add(new BoxNode("Bridge-col", "Raft", new Vector3((bridgeStart + bridgeEnd) / 2, 0, ground + 0.25f), Quaternion.Identity,
            new Vector3(p.BridgeLength + 1, BridgeWidth, 0.5f)));
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"BridgeRail{(side < 0 ? "S" : "N")}-col", "Spoke",
                new Vector3((bridgeStart + bridgeEnd) / 2, side * (BridgeWidth / 2 + 0.1f), ground - RailHeight / 2), Quaternion.Identity,
                new Vector3(p.BridgeLength, 0.2f, RailHeight)));
        }

        for (var x = bridgeStart + 25; x < bridgeEnd; x += 50)
        {
            AddLampPost(boxes, markers, $"Bridge{(int)x}", new Vector3(x, BridgeWidth / 2 + 0.4f, ground));
        }

        // The gate anchor: its raft, and each squat gate chamber (housing, fermion injector ring, a beacon on top).
        var gateWidth = p.Chambers * ChamberSpacing + 10;
        var gateCentre = new Vector3(bridgeEnd + GateRaftLength / 2, 0, 0);
        Slab(boxes, "GateRaft-col", "Raft", gateCentre, GateRaftLength, gateWidth, ground, ground + RaftThickness);
        Slab(boxes, "GateFoundation", "Rock", gateCentre, GateRaftLength + 4, gateWidth + 4, ground + RaftThickness, ground + Foundation);
        for (var i = 0; i < p.Chambers; i++)
        {
            var y = (i - (p.Chambers - 1) / 2f) * ChamberSpacing;
            var centre = gateCentre + new Vector3(8, y, 0);
            AddGateChamber(boxes, markers, $"Chamber{i}", centre, ground);
        }

        markers.Add(Facing("Gate", new Vector3(bridgeEnd + 6, 0, ground), Vector3.UnitX));
        foreach (var (x, y) in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) })
        {
            AddLampPost(boxes, markers, $"Habitat{x}{y}", new Vector3(x * (HabitatRaft / 2 - 2), y * (HabitatRaft / 2 - 2), ground));
            AddLampPost(boxes, markers, $"Gate{x}{y}", gateCentre + new Vector3(x * (GateRaftLength / 2 - 2), y * (gateWidth / 2 - 2), ground));
        }

        if (p.RingDZ is { } ringD)
        {
            AddRingDSkeleton(boxes, markers, ringD);
        }

        _ = up;
        return new BoxModel(boxes, markers);
    }

    /// <summary>
    /// Ring D, halted at the Severance (Infrastructure §2.1): 25 decks (111.8–223.55 m) planned, a 150° stretch of its
    /// frame built: ribs round the cross-section every 12°, longerons along it, a few outer deck plates laid at one
    /// end, and two radial trusses back to the spine. It never spun up: it stands still, in the station frame.
    /// </summary>
    private static void AddRingDSkeleton(List<BoxNode> boxes, List<MarkerNode> markers, float z)
    {
        const int decks = 25;
        var step = SaffordLayout.Deg(6);
        var start = SaffordLayout.Deg(90 - 75);
        const int steps = 25;
        for (var i = 0; i <= steps; i++)
        {
            var a = start + i * step;
            var radial = SaffordLayout.Radial(a);
            var tangent = SaffordLayout.Tangent(a);
            if (i % 2 == 0)
            {
                // A rib: girders along the hull polygon's edges, both sides, and across its inner and outer walls.
                for (var k = 0; k < decks; k++)
                {
                    foreach (var side in new[] { -1, 1 })
                    {
                        var (p0, p1) = (Vertex(radial, decks, k, side, z), Vertex(radial, decks, k + 1, side, z));
                        Girder(boxes, $"RingDRib.{i:00}.{k:00}{(side < 0 ? "S" : "N")}-col", p0, p1, tangent, 0.6f);
                    }
                }

                Girder(boxes, $"RingDRib.{i:00}.Inner-col", Vertex(radial, decks, 0, -1, z), Vertex(radial, decks, 0, 1, z), tangent, 0.6f);
                Girder(boxes, $"RingDRib.{i:00}.Outer-col", Vertex(radial, decks, decks, -1, z), Vertex(radial, decks, decks, 1, z), tangent, 0.6f);
            }

            if (i == steps)
            {
                break;
            }

            // Longerons along the arc to the next rib position, at every other vertex.
            var b = a + step;
            for (var k = 0; k <= decks; k += 2)
            {
                foreach (var side in new[] { -1, 1 })
                {
                    var n0 = Vertex(SaffordLayout.Radial(a), decks, k, side, z);
                    var n1 = Vertex(SaffordLayout.Radial(b), decks, k, side, z);
                    Girder(boxes, $"RingDLongeron.{i:00}.{k:00}{(side < 0 ? "S" : "N")}-col", n0, n1, Vector3.UnitZ, 0.4f);
                }
            }

            // Deck plates laid on the outer five decks for the first four steps.
            if (i < 4)
            {
                for (var k = decks - 5; k < decks; k++)
                {
                    var r = SaffordTube.Boundary(k + 1) - SaffordTube.FloorPlate / 2;
                    var width = 2 * SaffordTube.HalfWidth(decks, SaffordTube.FloorRadius(k));
                    var mid = a + step / 2;
                    boxes.Add(new BoxNode($"RingDPlate.{i:00}.{k:00}-col", "DeckB", SaffordLayout.Radial(mid) * r + Vector3.UnitZ * z,
                        BoxModel.Basis(SaffordLayout.Tangent(mid), SaffordLayout.Inward(mid), Vector3.UnitZ),
                        new Vector3(2 * r * MathF.Tan(step / 2), SaffordTube.FloorPlate, width)));
                }
            }

            if (i % 5 == 2)
            {
                markers.Add(new MarkerNode($"Lamp.RingD.{i:00}", SaffordLayout.Radial(a) * (SaffordTube.AnchorRadius + 2) + Vector3.UnitZ * z, Quaternion.Identity));
            }
        }

        foreach (var (a, tag) in new[] { (start, "Aft"), (start + steps * step, "Fore") })
        {
            SaffordLayout.AddTruss(boxes, $"RingDSpoke{tag}", SaffordLayout.Radial(a) * (SpineHalf + 0.5f) + Vector3.UnitZ * z,
                SaffordLayout.Radial(a) * SaffordTube.AnchorRadius + Vector3.UnitZ * z);
        }
    }

    /// <summary>The hull polygon's vertex k on one side, in the plane at angle <paramref name="radial"/>.</summary>
    private static Vector3 Vertex(Vector3 radial, int decks, int k, int side, float z) =>
        radial * SaffordTube.Boundary(k) + Vector3.UnitZ * (z + side * SaffordTube.VertexHalfWidth(decks, k));

    /// <summary>A square girder from <paramref name="a"/> to <paramref name="b"/>, one side square to <paramref name="across"/>.</summary>
    private static void Girder(List<BoxNode> boxes, string name, Vector3 a, Vector3 b, Vector3 across, float size)
    {
        var axis = b - a;
        var length = axis.Length();
        var y = axis / length;
        var x = Vector3.Normalize(across - y * Vector3.Dot(across, y));
        boxes.Add(new BoxNode(name, "Spoke", (a + b) / 2, BoxModel.Basis(x, y, Vector3.Cross(x, y)), new Vector3(size, length + size, size)));
    }

    /// <summary>A gate chamber on the gate raft: a squat braced housing, its injector ring round it, a beacon on top.</summary>
    private static void AddGateChamber(List<BoxNode> boxes, List<MarkerNode> markers, string name, Vector3 centre, float ground)
    {
        boxes.Add(new BoxNode($"{name}-col", "Gate", centre + new Vector3(0, 0, ground - ChamberHeight / 2), Quaternion.Identity,
            new Vector3(ChamberSize, ChamberSize, ChamberHeight)));
        const int pieces = 16;
        var ringRadius = ChamberSize / 2 + 1.5f;
        for (var i = 0; i < pieces; i++)
        {
            var a = i * 2 * MathF.PI / pieces;
            var radial = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
            var tangent = new Vector3(-MathF.Sin(a), MathF.Cos(a), 0);
            boxes.Add(new BoxNode($"{name}Injector.{i:00}-col", "Hull", centre + radial * ringRadius + new Vector3(0, 0, ground - ChamberHeight / 2),
                BoxModel.Basis(tangent, -Vector3.UnitZ, Vector3.Cross(tangent, -Vector3.UnitZ)),
                new Vector3(2 * ringRadius * MathF.Tan(MathF.PI / pieces) + 0.1f, 3, 2)));
        }

        boxes.Add(new BoxNode($"{name}Beacon", "BeaconGlow", centre + new Vector3(0, 0, ground - ChamberHeight - 0.5f), Quaternion.Identity, new Vector3(1.5f, 1.5f, 1)));
        markers.Add(new MarkerNode($"Lamp.{name}", centre + new Vector3(0, 0, ground - ChamberHeight - 3), Quaternion.Identity));
    }

    private static void AddLampPost(List<BoxNode> boxes, List<MarkerNode> markers, string name, Vector3 foot)
    {
        const float height = 6;
        boxes.Add(new BoxNode($"LampPost{name}-col", "Pier", foot + new Vector3(0, 0, -height / 2), Quaternion.Identity, new Vector3(0.25f, 0.25f, height)));
        boxes.Add(new BoxNode($"LampHead{name}", "LampGlow", foot + new Vector3(0, 0, -height - 0.2f), Quaternion.Identity, new Vector3(0.6f, 0.6f, 0.4f)));
        markers.Add(new MarkerNode($"Lamp.{name}", foot + new Vector3(0, 0, -height - 0.8f), Quaternion.Identity));
    }

    /// <summary>A ladder up the pier's +X face, from the raft to the platform (climb along local +Y, which is −Z).</summary>
    private static void AddPierLadder(List<BoxNode> boxes, float bottom, float top)
    {
        var face = PierWidth / 2 + 0.08f;
        var up = -Vector3.UnitZ;
        var toward = -Vector3.UnitX;
        var basis = BoxModel.Basis(toward, up, Vector3.Cross(toward, up));
        var length = bottom - top;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"PierLadderRail{(side < 0 ? "S" : "N")}", "Ladder", new Vector3(face, side * 0.3f, bottom - length / 2), basis, new Vector3(0.06f, length, 0.06f)));
        }

        var rung = 0;
        for (var h = 0.3f; h < length; h += 0.35f)
        {
            boxes.Add(new BoxNode($"PierLadderRung.{rung++:000}", "Ladder", new Vector3(face, 0, bottom - h), basis, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        boxes.Add(new BoxNode("Pier-ladder", "Ladder", new Vector3(face + 0.4f, 0, bottom - (length + 1.5f) / 2), basis, new Vector3(1.6f, length + 1.5f, 3)));
    }

    /// <summary>A horizontal slab from z0 to z1 (z0 the top, facing the station).</summary>
    private static void Slab(List<BoxNode> boxes, string name, string material, Vector3 centre, float sizeX, float sizeY, float z0, float z1) =>
        boxes.Add(new BoxNode(name, material, new Vector3(centre.X, centre.Y, (z0 + z1) / 2), Quaternion.Identity, new Vector3(sizeX, sizeY, z1 - z0)));

    /// <summary>A marker standing on the ground (up −Z) facing <paramref name="forward"/>.</summary>
    private static MarkerNode Facing(string name, Vector3 at, Vector3 forward)
    {
        var up = -Vector3.UnitZ;
        var back = -forward;
        return new MarkerNode(name, at, BoxModel.Basis(Vector3.Cross(up, back), up, back));
    }
}
