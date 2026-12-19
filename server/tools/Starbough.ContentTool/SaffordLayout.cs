using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>
/// The Safford network's rotating habitat, after Infrastructure.md §2.1: a tube of circular cross-section whose inner
/// wall sits at the 111.8 m anchor radius (0.5 g at 2.000 rpm), with decks stacked radially outward from it at the
/// 4.5 m pitch (4 m clear, 0.5 m floor plate). The minor radius is half the stack: 11.25 m for 5 decks (Ring A, Ring
/// B, the branch arc-modules), 45 m for 20 (Ring C), 56.25 m for 25 (Ring D). The circle is a polygon through the
/// deck boundaries (no narrower than <see cref="SaffordTube.MinHalfWidth"/> at the inner and outer walls), so each
/// deck's side walls slant with the hull and its floor is as wide as the tube there.
/// </summary>
public static class SaffordTube
{
    public const float AnchorRadius = 111.8f;
    public const float DeckPitch = 4.5f, FloorPlate = 0.5f, Shell = 0.3f;
    public const float MinHalfWidth = 3f;

    /// <summary>2.000 rpm (rad/s).</summary>
    public const float Omega = 0.20944f;

    public static float MinorRadius(int decks) => decks * DeckPitch / 2;

    public static float CentreRadius(int decks) => AnchorRadius + MinorRadius(decks);

    /// <summary>The tube's outer wall (the outermost deck's floor plate's underside).</summary>
    public static float OuterRadius(int decks) => Boundary(decks);

    /// <summary>Deck k spans [Boundary(k), Boundary(k + 1)]: deck 0 meets the inner wall at the anchor radius.</summary>
    public static float Boundary(int k) => AnchorRadius + k * DeckPitch;

    /// <summary>Deck k's floor: its plate's inner face, 4 m outward from its ceiling.</summary>
    public static float FloorRadius(int k) => Boundary(k + 1) - FloorPlate;

    /// <summary>The hull polygon's half-width (axially) at the boundary between decks k − 1 and k.</summary>
    public static float VertexHalfWidth(int decks, int k)
    {
        var a = MinorRadius(decks);
        var d = Boundary(k) - CentreRadius(decks);
        return MathF.Max(MinHalfWidth, MathF.Sqrt(MathF.Max(0, a * a - d * d)));
    }

    /// <summary>The hull's half-width at radius <paramref name="r"/> (linear between the polygon's vertices).</summary>
    public static float HalfWidth(int decks, float r)
    {
        var k = Math.Clamp((int)MathF.Floor((r - AnchorRadius) / DeckPitch), 0, decks - 1);
        var t = Math.Clamp((r - Boundary(k)) / DeckPitch, 0, 1);
        return VertexHalfWidth(decks, k) + t * (VertexHalfWidth(decks, k + 1) - VertexHalfWidth(decks, k));
    }
}

/// <summary>
/// One rotating Safford structure. <see cref="Arcs"/> empty: a full ring of <see cref="Segments"/> segments. Otherwise
/// arc-modules <see cref="ArcDegrees"/> wide centred on each listed angle, closed by bulkheads, each with a spoke at
/// its middle (an odd number of segments about 3° wide). <see cref="Spokes"/> are the full ring's spoke angles.
/// <see cref="Ballast"/>: a co-rotating balance weight opposite the (single) arc. Angles in degrees; spokes sit on
/// multiples of the hub's 15° segments.
/// </summary>
public sealed record TubeParameters(
    int Decks,
    float[] Arcs,
    float ArcDegrees,
    float[] Spokes,
    int Segments = 120,
    float HubRadius = 12,
    float HubLength = 12,
    bool Ballast = false,
    int FloorWindows = 4,
    int? ConcourseDeck = null)
{
    public const int HubSegments = 24;

    /// <summary>A branch wing's arc-module (Infrastructure §2.1 table: Danu 33.9°, Obatala 20.3°, Enlil 11.3°).</summary>
    public static TubeParameters ArcModule(float arcDegrees) =>
        new(5, [90], arcDegrees, [], Ballast: true, FloorWindows: 1);

    /// <summary>Ring A's co-rotating pair (and, the same, its counter-rotating pair): two 45° arc-modules opposite each other.</summary>
    public static readonly TubeParameters RingA = new(5, [90, 270], 45, [], FloorWindows: 1);

    /// <summary>Ring B (and its twin): a full 5-deck ring, four spokes.</summary>
    public static readonly TubeParameters RingB = new(5, [], 360, [90, 180, 270, 0]);

    /// <summary>Ring C (and its twin): 20 decks, 111.8–201.8 m, six spokes, the retail concourse on decks 10–11.</summary>
    public static readonly TubeParameters RingC = new(20, [], 360, [90, 150, 210, 270, 330, 30], HubRadius: 16, HubLength: 16, FloorWindows: 6, ConcourseDeck: 10);

    public bool FullRing => Arcs.Length == 0;

    /// <summary>The tube's half-width along the spin axis, hull included.</summary>
    public float HalfDepth => SaffordTube.MinorRadius(Decks) + SaffordTube.Shell;

    /// <summary>How far along the axis the structure's bounds reach either side of its middle.</summary>
    public float BoundsHalfDepth => MathF.Max(HalfDepth, HubLength / 2 + SaffordTube.Shell) + 0.2f;
}

/// <summary>Lays out a <see cref="TubeParameters"/> structure as boxes and markers: X tangential, Y inward, Z the axis.</summary>
public static class SaffordLayout
{
    private const float Shell = SaffordTube.Shell, Plate = SaffordTube.FloorPlate;

    public const float PortHalfSize = 1.2f, SpokeDepth = 3f;
    public const float HatchSize = 1.6f;
    public const int WindowEvery = 4, LampEvery = 6;
    public const float WindowLength = 3.4f, FloorWindowLength = 3f, FloorWindowWidth = 2.5f;
    public const int LoungeSeats = 3;
    public const float LoungeSpacing = 1.0f, LoungeFromWall = 4.0f;

    /// <summary>One segment of the tube: its angle, which span (arc) it is in, and its place in that span.</summary>
    private sealed record Segment(int Index, float Angle, int Span, int InSpan, int SpanCount, float Step);

    public static BoxModel Build(TubeParameters p)
    {
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        var n = p.Decks;
        var segments = Segments(p);
        var spokes = p.FullRing ? p.Spokes.Select(Deg).ToArray() : p.Arcs.Select(Deg).ToArray();
        var hubStep = 2 * MathF.PI / TubeParameters.HubSegments;
        var shaftWidth = 2 * p.HubRadius * MathF.Tan(hubStep / 2);

        int? SpokeAt(Segment s)
        {
            for (var k = 0; k < spokes.Length; k++)
            {
                if (MathF.Abs(Wrap(s.Angle - spokes[k])) < s.Step / 2)
                {
                    return k;
                }
            }

            return null;
        }

        var spokeSegments = segments.Where(s => SpokeAt(s) is not null).ToList();
        if (spokeSegments.Count != spokes.Length)
        {
            throw new ArgumentException("Every spoke must sit on a segment's middle");
        }

        // Hatch k (through deck k's floor plate, down to deck k + 1) is beside each spoke, alternating spinward and
        // antispinward, so the climb down zigzags a segment at a time.
        var hatches = new Dictionary<(int Segment, int Plate), int>();
        foreach (var s in spokeSegments)
        {
            for (var k = 0; k < n - 1; k++)
            {
                var offset = k % 2 == 0 ? 1 : -1;
                var at = Neighbour(segments, s, offset);
                hatches[(at.Index, k)] = SpokeAt(s)!.Value;
            }
        }

        var first = spokeSegments[0];
        var spawn = Neighbour(segments, first, -2);
        var floorWindows = FloorWindowSegments(p, segments, spawn);

        foreach (var s in segments)
        {
            var stripe = s.InSpan / 5 % 2 == 0 ? "DeckA" : "DeckB";
            var a = s.Angle;

            // The inner wall (deck 0's ceiling), glazed, with a hole for the spoke.
            var capLength = Length(SaffordTube.AnchorRadius, s.Step);
            var capWidth = 2 * SaffordTube.VertexHalfWidth(n, 0) + 2 * Shell;
            if (SpokeAt(s) is not null)
            {
                AddPanelWithHole(boxes, $"Cap.{s.Index:000}", "Ceiling", a, SaffordTube.AnchorRadius - Shell / 2, capLength, capWidth, shaftWidth, SpokeDepth, inside: Radial(a));
            }
            else
            {
                boxes.Add(Box($"Cap.{s.Index:000}-col", "Ceiling", a, SaffordTube.AnchorRadius - Shell / 2, 0, 0, new Vector3(capLength, Shell, capWidth)) with { Inside = Radial(a) });
            }

            for (var k = 0; k < n; k++)
            {
                // Deck k's floor plate (the next deck's ceiling): as wide as the hull at the floor.
                var outer = SaffordTube.Boundary(k + 1);
                var plateCentre = outer - Plate / 2;
                var plateLength = Length(outer, s.Step);
                var plateWidth = 2 * SaffordTube.HalfWidth(n, SaffordTube.FloorRadius(k)) + 2 * Shell;
                var plateMaterial = p.ConcourseDeck is { } c && (k == c || k == c + 1) ? "Pad" : stripe;
                var name = $"Floor.{k:00}.{s.Index:000}";
                if (hatches.ContainsKey((s.Index, k)))
                {
                    AddPanelWithHole(boxes, name, plateMaterial, a, plateCentre, plateLength, plateWidth, HatchSize, HatchSize, Plate);
                    AddHatchLadder(boxes, $"Hatch.{k:00}.{s.Index:000}", a, k);
                }
                else if (k == n - 1 && floorWindows.Contains(s.Index))
                {
                    AddPanelWithHole(boxes, name, plateMaterial, a, plateCentre, plateLength, plateWidth, FloorWindowLength, FloorWindowWidth, Plate,
                        pane: $"FloorWindow.{s.Index:000}-col", inside: Inward(a));
                }
                else
                {
                    boxes.Add(Box($"{name}-col", plateMaterial, a, plateCentre, 0, 0, new Vector3(plateLength, Plate, plateWidth)));
                }

                foreach (var side in new[] { -1, 1 })
                {
                    AddSideWall(boxes, n, k, s, side, window: s.InSpan % WindowEvery == WindowEvery / 2);
                }

                if (s.InSpan % LampEvery == LampEvery / 2)
                {
                    markers.Add(new MarkerNode($"Lamp.{k:00}.{s.Index:000}", Radial(a) * (SaffordTube.Boundary(k) + 0.4f), Quaternion.Identity));
                }
            }
        }

        if (!p.FullRing)
        {
            AddArcEnds(boxes, p, segments);
        }

        AddHub(boxes, p, spokes, shaftWidth);
        foreach (var (spoke, index) in spokes.Select((x, i) => (x, i)))
        {
            AddSpoke(boxes, p, spoke, index, shaftWidth);
        }

        AddPortLadder(boxes, p, spokes[0], 1);
        AddPortLadder(boxes, p, spokes[0], -1);

        if (p.Ballast)
        {
            AddBallast(boxes, p, spokes[0] + MathF.PI, "Ballast");
        }

        AddBounds(boxes, p, spokes);

        // Spawn on deck 0, two segments antispinward of the first spoke, facing spinward toward it.
        var up = Inward(spawn.Angle);
        var back = -Tangent(spawn.Angle);
        markers.Add(new MarkerNode("Spawn", Radial(spawn.Angle) * SaffordTube.FloorRadius(0), BoxModel.Basis(Vector3.Cross(up, back), up, back)));

        // Chairs on deck 0 facing the south (−Z) wall's window nearest the spawn.
        var lounge = segments.Where(s => s.Span == spawn.Span && s.InSpan % WindowEvery == WindowEvery / 2)
            .OrderBy(s => Math.Abs(s.InSpan - spawn.InSpan)).ThenBy(s => s.InSpan).First();
        var floorHalf = SaffordTube.HalfWidth(n, SaffordTube.FloorRadius(0));
        for (var k = 0; k < LoungeSeats; k++)
        {
            var t = (k - (LoungeSeats - 1) / 2f) * LoungeSpacing;
            var seat = Radial(lounge.Angle) * (SaffordTube.FloorRadius(0) - ChairLayout.SeatHeight) + Tangent(lounge.Angle) * t
                + Vector3.UnitZ * (-floorHalf + LoungeFromWall);
            ChairLayout.Add(boxes, markers, $"Seat.{k:000}", $"Lounge{k}", seat, Inward(lounge.Angle), -Vector3.UnitZ);
        }

        if (p.ConcourseDeck is { } concourse)
        {
            var at = Neighbour(segments, first, -3);
            var cUp = Inward(at.Angle);
            var cBack = -Tangent(at.Angle);
            markers.Add(new MarkerNode("Concourse", Radial(at.Angle) * SaffordTube.FloorRadius(concourse), BoxModel.Basis(Vector3.Cross(cUp, cBack), cUp, cBack)));
        }

        return new BoxModel(boxes, markers);
    }

    /// <summary>
    /// The counter-rotating assembly that cancels an arc-module's angular momentum (Infrastructure §2.1): two
    /// ballast masses opposite each other on their own hub and bearing, the same as the habitat's balance weight, and
    /// the axle (a truss) up to the habitat's hub <paramref name="hubSpacing"/> along +Z.
    /// </summary>
    public static BoxModel BuildCounterweights(TubeParameters habitat, float hubSpacing)
    {
        var boxes = new List<BoxNode>();
        AddHub(boxes, habitat, [], 0);
        AddBallast(boxes, habitat, 0, "BallastA");
        AddBallast(boxes, habitat, MathF.PI, "BallastB");
        AddTruss(boxes, "Axle", new Vector3(0, 0, habitat.HubLength / 2), new Vector3(0, 0, hubSpacing - habitat.HubLength / 2));
        return new BoxModel(boxes, []);
    }

    /// <summary>Segments of every span, in order, each about 3° (full rings: <see cref="TubeParameters.Segments"/>).</summary>
    private static List<Segment> Segments(TubeParameters p)
    {
        var list = new List<Segment>();
        if (p.FullRing)
        {
            var step = 2 * MathF.PI / p.Segments;
            for (var i = 0; i < p.Segments; i++)
            {
                list.Add(new Segment(i, i * step, 0, i, p.Segments, step));
            }

            return list;
        }

        var count = (int)MathF.Ceiling(p.ArcDegrees / 3f);
        count += 1 - count % 2;
        var arcStep = Deg(p.ArcDegrees) / count;
        for (var span = 0; span < p.Arcs.Length; span++)
        {
            var first = Deg(p.Arcs[span]) - Deg(p.ArcDegrees) / 2 + arcStep / 2;
            for (var i = 0; i < count; i++)
            {
                list.Add(new Segment(list.Count, first + i * arcStep, span, i, count, arcStep));
            }
        }

        return list;
    }

    /// <summary>The segment <paramref name="offset"/> along from <paramref name="s"/> in its span (wrapping round a full ring).</summary>
    private static Segment Neighbour(List<Segment> segments, Segment s, int offset)
    {
        var inSpan = s.InSpan + offset;
        if (s.SpanCount == segments.Count && segments.All(x => x.Span == 0) && segments.Count > 0 && segments[0].Step * segments.Count > 6.28f)
        {
            inSpan = ((inSpan % s.SpanCount) + s.SpanCount) % s.SpanCount;
        }
        else if (inSpan < 0 || inSpan >= s.SpanCount)
        {
            throw new ArgumentException("An arc is too short for its spoke's hatches and spawn");
        }

        return segments.Single(x => x.Span == s.Span && x.InSpan == inSpan);
    }

    private static HashSet<int> FloorWindowSegments(TubeParameters p, List<Segment> segments, Segment spawn)
    {
        var set = new HashSet<int>();
        var span = segments.Where(s => s.Span == spawn.Span).ToList();
        for (var k = 0; k < p.FloorWindows; k++)
        {
            set.Add(span[(spawn.InSpan + 1 + k * span.Count / Math.Max(1, p.FloorWindows)) % span.Count].Index);
        }

        return set;
    }

    /// <summary>
    /// Deck k's side wall on one side of one segment: a slanted panel along the hull polygon from the deck's ceiling to
    /// its floor, a shell outside it. With a window, the middle <see cref="WindowLength"/> is glass, floor to ceiling.
    /// </summary>
    private static void AddSideWall(List<BoxNode> boxes, int decks, int k, Segment s, int side, bool window)
    {
        var r0 = SaffordTube.Boundary(k);
        var r1 = SaffordTube.Boundary(k + 1);
        var h0 = SaffordTube.VertexHalfWidth(decks, k);
        var h1 = SaffordTube.VertexHalfWidth(decks, k + 1);
        var radial = Radial(s.Angle);
        var tangent = Tangent(s.Angle);
        var dz = side * (h1 - h0);
        var along = Vector3.Normalize(radial * SaffordTube.DeckPitch + Vector3.UnitZ * dz);
        var normal = Vector3.Normalize(Vector3.UnitZ * (side * SaffordTube.DeckPitch) - radial * (side * dz));
        var length = MathF.Sqrt(SaffordTube.DeckPitch * SaffordTube.DeckPitch + dz * dz) + 0.2f;
        var mid = radial * ((r0 + r1) / 2) + Vector3.UnitZ * (side * (h0 + h1) / 2) + normal * (Shell / 2);
        var rotation = BoxModel.Basis(tangent, along, Vector3.Cross(tangent, along));
        var wallLength = Length(MathF.Max(r0, r1), s.Step) + 0.1f;
        var tag = side < 0 ? "S" : "N";
        var name = $"Wall{tag}.{k:00}.{s.Index:000}";
        if (!window)
        {
            boxes.Add(new BoxNode($"{name}-col", "Wall", mid, rotation, new Vector3(wallLength, length, Shell)));
            return;
        }

        var half = WindowLength / 2;
        var solid = (wallLength - WindowLength) / 2;
        foreach (var end in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"{name}{(end < 0 ? "Aft" : "Fore")}-col", "Wall", mid + tangent * (end * (half + solid / 2)), rotation,
                new Vector3(solid, length, Shell)));
        }

        boxes.Add(new BoxNode($"Window{tag}.{k:00}.{s.Index:000}-col", "Glass", mid, rotation, new Vector3(WindowLength, length, Shell)) { Inside = -normal });
    }

    /// <summary>
    /// A ladder through the hatch in deck k's floor plate, from deck k + 1's floor up to a metre above deck k's
    /// floor, its rungs at the hatch's spinward edge. Climbing off the top steps you onto deck k.
    /// </summary>
    private static void AddHatchLadder(List<BoxNode> boxes, string name, float angle, int k)
    {
        var bottom = SaffordTube.FloorRadius(k + 1);
        var top = SaffordTube.FloorRadius(k) - 1.0f;
        var railT = HatchSize / 2 - 0.2f;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"{name}Rail{(side < 0 ? "S" : "N")}", "Ladder", angle, (bottom + top) / 2, side * 0.3f, railT, new Vector3(0.06f, bottom - top, 0.06f)));
        }

        var rung = 0;
        for (var r = bottom - 0.3f; r > top + 0.2f; r -= 0.35f)
        {
            boxes.Add(Box($"{name}Rung.{rung++:00}", "Ladder", angle, r, 0, railT, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        var volumeTop = SaffordTube.FloorRadius(k) - 1.5f;
        boxes.Add(Box($"{name}-ladder", "Ladder", angle, (bottom + volumeTop) / 2, 0, railT - 0.4f, new Vector3(1.0f, bottom - volumeTop, 1.2f)));
    }

    /// <summary>Bulkheads across the tube's cross-section, a shell thick, just outside each end of every arc.</summary>
    private static void AddArcEnds(List<BoxNode> boxes, TubeParameters p, List<Segment> segments)
    {
        foreach (var span in segments.GroupBy(s => s.Span))
        {
            var firstSeg = span.First();
            var lastSeg = span.Last();
            foreach (var (end, side) in new[] { (firstSeg.Angle - firstSeg.Step / 2, -1), (lastSeg.Angle + lastSeg.Step / 2, 1) })
            {
                for (var k = 0; k < p.Decks; k++)
                {
                    var inner = SaffordTube.Boundary(k) - (k == 0 ? Shell : 0);
                    var outer = SaffordTube.Boundary(k + 1);
                    var width = 2 * MathF.Max(SaffordTube.VertexHalfWidth(p.Decks, k), SaffordTube.VertexHalfWidth(p.Decks, k + 1)) + 2 * Shell;
                    boxes.Add(Box($"EndWall{span.Key}{(side < 0 ? "Aft" : "Fore")}.{k:00}-col", "Wall", end, (inner + outer) / 2, 0, side * Shell / 2,
                        new Vector3(Shell, outer - inner, width)));
                }
            }
        }
    }

    /// <summary>The hub drum on the axis, with a hole for each spoke and a square port in each cap for the spine.</summary>
    private static void AddHub(List<BoxNode> boxes, TubeParameters p, float[] spokes, float shaftWidth)
    {
        var hubStep = 2 * MathF.PI / TubeParameters.HubSegments;
        var hubLen = 2 * (p.HubRadius + Shell) * MathF.Tan(hubStep / 2);
        for (var i = 0; i < TubeParameters.HubSegments; i++)
        {
            var a = i * hubStep;
            var centre = p.HubRadius + Shell / 2;
            if (spokes.Any(s => MathF.Abs(Wrap(a - s)) < hubStep / 2))
            {
                AddPanelWithHole(boxes, $"Hub.{i:00}", "Hub", a, centre, hubLen, p.HubLength, shaftWidth, SpokeDepth);
            }
            else
            {
                boxes.Add(Box($"Hub.{i:00}-col", "Hub", a, centre, 0, 0, new Vector3(hubLen, Shell, p.HubLength)));
            }
        }

        var capSize = 2 * (p.HubRadius + Shell) + 1;
        var strip = capSize / 2 - PortHalfSize;
        foreach (var cap in new[] { -1, 1 })
        {
            var capZ = cap * (p.HubLength / 2 + Shell / 2);
            var tag = cap < 0 ? "S" : "N";
            foreach (var side in new[] { -1, 1 })
            {
                var offset = PortHalfSize + strip / 2;
                boxes.Add(new BoxNode($"HubCap{tag}{(side < 0 ? "W" : "E")}-col", "Hub", new Vector3(side * offset, 0, capZ), Quaternion.Identity,
                    new Vector3(strip, capSize, Shell)));
                boxes.Add(new BoxNode($"HubCap{tag}{(side < 0 ? "S" : "N")}-col", "Hub", new Vector3(0, side * offset, capZ), Quaternion.Identity,
                    new Vector3(2 * PortHalfSize, strip, Shell)));
            }
        }
    }

    /// <summary>A spoke shaft from the hub to the inner wall, with a ladder from deck 0's floor up into the hub.</summary>
    private static void AddSpoke(List<BoxNode> boxes, TubeParameters p, float spoke, int index, float shaftWidth)
    {
        var shaftOuter = SaffordTube.AnchorRadius - Shell;
        var shaftInner = p.HubRadius;
        var shaftCentre = (shaftOuter + shaftInner) / 2;
        var shaftLen = shaftOuter - shaftInner;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"Spoke{index}{(side < 0 ? "Aft" : "Fore")}-col", "Spoke", spoke, shaftCentre, 0, side * (shaftWidth / 2 + Shell / 2),
                new Vector3(Shell, shaftLen, SpokeDepth + 2 * Shell)));
            boxes.Add(Box($"Spoke{index}{(side < 0 ? "S" : "N")}-col", "Spoke", spoke, shaftCentre, side * (SpokeDepth / 2 + Shell / 2), 0,
                new Vector3(shaftWidth, shaftLen, Shell)));
        }

        // Against the spinward wall: climbing toward the hub, Coriolis pushes you into the ladder.
        var ladderOuter = SaffordTube.FloorRadius(0);
        var ladderInner = p.HubRadius - 1.5f;
        var ladderCentre = (ladderOuter + ladderInner) / 2;
        var ladderLen = ladderOuter - ladderInner;
        var railT = shaftWidth / 2 - 0.12f;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"Spoke{index}LadderRail{(side < 0 ? "S" : "N")}", "Ladder", spoke, ladderCentre, side * 0.3f, railT, new Vector3(0.06f, ladderLen, 0.06f)));
        }

        var rung = 0;
        for (var r = ladderOuter - 0.3f; r > ladderInner; r -= 0.35f)
        {
            boxes.Add(Box($"Spoke{index}LadderRung.{rung++:000}", "Ladder", spoke, r, 0, railT, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        boxes.Add(Box($"Spoke{index}-ladder", "Ladder", spoke, ladderCentre, 0, railT - 0.4f, new Vector3(4, ladderLen, SpokeDepth)));
    }

    /// <summary>
    /// A ladder up the inside of one hub cap (<paramref name="cap"/> +1: north, −1: south), in line with the first
    /// spoke, from the hub floor to the port on the axis.
    /// </summary>
    private static void AddPortLadder(List<BoxNode> boxes, TubeParameters p, float angle, int cap)
    {
        var rungZ = cap * (p.HubLength / 2 - 0.12f);
        var toward = Vector3.UnitZ * cap;
        var up = Inward(angle);
        var basis = BoxModel.Basis(toward, up, Vector3.Cross(toward, up));
        var tag = cap < 0 ? "S" : "N";
        var top = PortHalfSize + 0.2f;
        var railCentre = (p.HubRadius + top) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"PortLadder{tag}Rail{(side < 0 ? "W" : "E")}", "Ladder",
                Radial(angle) * railCentre + Tangent(angle) * (side * 0.3f) + Vector3.UnitZ * rungZ, basis, new Vector3(0.06f, p.HubRadius - top, 0.06f)));
        }

        var rung = 0;
        for (var r = p.HubRadius - 0.3f; r >= top; r -= 0.35f)
        {
            boxes.Add(new BoxNode($"PortLadder{tag}Rung.{rung++:000}", "Ladder", Radial(angle) * r + Vector3.UnitZ * rungZ, basis, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        const float end = 0.15f;
        boxes.Add(new BoxNode($"Port{tag}-ladder", "Ladder", Radial(angle) * ((p.HubRadius + end) / 2) + Vector3.UnitZ * (rungZ - cap * 0.4f), basis,
            new Vector3(1.6f, p.HubRadius - end, 3)));
    }

    /// <summary>
    /// A balance weight: quarried rock in a containment shell at the habitat's radius (its mass, idealised at the
    /// tube's centre radius, matches the habitat's), on a truss from the hub. Placeholder proportions: it fills most of
    /// the tube's cross-section and a quarter of the habitat arc's length (rock is denser than habitat).
    /// </summary>
    private static void AddBallast(List<BoxNode> boxes, TubeParameters p, float angle, string name)
    {
        var inner = SaffordTube.AnchorRadius + 1;
        var outer = SaffordTube.OuterRadius(p.Decks) - 1;
        var depth = 2 * (SaffordTube.MinorRadius(p.Decks) - 1);
        var length = BallastLength(p);
        boxes.Add(Box($"{name}-col", "Ballast", angle, (inner + outer) / 2, 0, 0, new Vector3(length, outer - inner, depth)));
        AddTruss(boxes, $"{name}Truss", Radial(angle) * (p.HubRadius + Shell), Radial(angle) * inner);
    }

    public static float BallastLength(TubeParameters p) =>
        MathF.Max(6, 0.25f * Deg(p.ArcDegrees) * SaffordTube.CentreRadius(p.Decks));

    /// <summary>A square truss (four longerons 1.6 m apart with a brace every 10 m) from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static void AddTruss(List<BoxNode> boxes, string name, Vector3 from, Vector3 to, float half = 0.8f, float member = 0.25f)
    {
        var axis = to - from;
        var length = axis.Length();
        var dir = axis / length;
        var x = Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
        var y = Vector3.Cross(dir, x);
        var rotation = BoxModel.Basis(x, y, dir);
        var mid = (from + to) / 2;
        var corner = 0;
        foreach (var (u, v) in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) })
        {
            boxes.Add(new BoxNode($"{name}Longeron{corner++}-col", "Spoke", mid + x * (u * half) + y * (v * half), rotation, new Vector3(member, member, length)));
        }

        var braces = Math.Max(1, (int)(length / 10));
        for (var i = 0; i <= braces; i++)
        {
            var at = from + dir * (length * i / braces);
            foreach (var (offset, size, tag) in new[] { (x * half, new Vector3(member, 2 * half, member), "E"), (-x * half, new Vector3(member, 2 * half, member), "W") })
            {
                boxes.Add(new BoxNode($"{name}Brace{tag}.{i:000}", "Spoke", at + offset, rotation, size));
            }
        }
    }

    /// <summary>
    /// Bounds claiming the structure for its frame. A full ring: one box round the whole disc. Arcs: a box round each
    /// arc, one along each spoke from the hub, one round the hub, and one round the balance weight.
    /// </summary>
    private static void AddBounds(List<BoxNode> boxes, TubeParameters p, float[] spokes)
    {
        var bz = p.BoundsHalfDepth;
        var outer = SaffordTube.OuterRadius(p.Decks) + Shell + 1;
        if (p.FullRing)
        {
            boxes.Add(new BoxNode("Habitat-bounds", "Bounds", Vector3.Zero, Quaternion.Identity, new Vector3(2 * outer, 2 * outer, 2 * bz)));
            return;
        }

        var hub = p.HubRadius + Shell + 1;
        boxes.Add(new BoxNode("Hub-bounds", "Bounds", Vector3.Zero, Quaternion.Identity, new Vector3(2 * hub, 2 * hub, 2 * bz)));
        var half = Deg(p.ArcDegrees) / 2;
        for (var i = 0; i < spokes.Length; i++)
        {
            var inner = SaffordTube.AnchorRadius * MathF.Cos(half) - Shell - 1;
            var length = 2 * outer * MathF.Sin(half) + 2;
            boxes.Add(Box($"Arc{i}-bounds", "Bounds", spokes[i], (inner + outer) / 2, 0, 0, new Vector3(length, outer - inner, 2 * bz)));
            boxes.Add(Box($"Spoke{i}-bounds", "Bounds", spokes[i], (hub + inner) / 2, 0, 0, new Vector3(2 * hub, inner - hub + 0.5f, 2 * bz)));
        }

        if (p.Ballast)
        {
            var angle = spokes[0] + MathF.PI;
            var length = BallastLength(p) + 2;
            boxes.Add(Box("Ballast-bounds", "Bounds", angle, (hub + outer) / 2, 0, 0, new Vector3(MathF.Max(length, 2 * hub), outer - hub, 2 * bz)));
        }
    }

    /// <summary>
    /// A panel with a centred rectangular hole, as four boxes, and optionally a glass pane named
    /// <paramref name="pane"/> filling it. A see-through panel or pane is seen through from <paramref name="inside"/>.
    /// </summary>
    private static void AddPanelWithHole(List<BoxNode> boxes, string name, string material, float angle, float radius,
        float length, float width, float holeLength, float holeWidth, float thickness = Shell, string? pane = null, Vector3 inside = default)
    {
        BoxNode Box(string n, string m, float angle, float radius, float z, float t, Vector3 size) =>
            SaffordLayout.Box(n, m, angle, radius, z, t, size) with { Inside = inside };

        var sideZ = (width - holeWidth) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"{name}{(side < 0 ? "S" : "N")}-col", material, angle, radius, side * (holeWidth / 2 + sideZ / 2), 0, new Vector3(length, thickness, sideZ)));
        }

        var sideT = (length - holeLength) / 2;
        if (sideT > 0.01f)
        {
            foreach (var side in new[] { -1, 1 })
            {
                boxes.Add(Box($"{name}{(side < 0 ? "Aft" : "Fore")}-col", material, angle, radius, 0, side * (holeLength / 2 + sideT / 2), new Vector3(sideT, thickness, holeWidth)));
            }
        }

        if (pane is not null)
        {
            boxes.Add(Box(pane, "Glass", angle, radius, 0, 0, new Vector3(holeLength, thickness, holeWidth)));
        }
    }

    private static float Length(float radius, float step) => 2 * radius * MathF.Tan(step / 2);

    private static BoxNode Box(string name, string material, float angle, float radius, float z, float tangentialOffset, Vector3 size) =>
        new(name, material, Radial(angle) * radius + Vector3.UnitZ * z + Tangent(angle) * tangentialOffset,
            BoxModel.Basis(Tangent(angle), Inward(angle), Vector3.UnitZ), size);

    private static float Wrap(float a)
    {
        a %= 2 * MathF.PI;
        if (a > MathF.PI) a -= 2 * MathF.PI;
        if (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }

    public static float Deg(float degrees) => degrees * MathF.PI / 180;
    public static Vector3 Radial(float a) => new(MathF.Cos(a), MathF.Sin(a), 0);
    public static Vector3 Inward(float a) => -Radial(a);
    public static Vector3 Tangent(float a) => new(-MathF.Sin(a), MathF.Cos(a), 0);
}
