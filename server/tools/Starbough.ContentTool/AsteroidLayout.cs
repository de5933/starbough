using System.Numerics;
using static Starbough.ContentTool.BoxModel;

namespace Starbough.ContentTool;

/// <summary>
/// A small irregular body (a rubble pile) with a Safford habitat anchor on it. Its shape is a lumpy, cratered
/// triaxial ellipsoid; its gravity is a set of mascons sampled from the same shape at <see cref="Density"/>.
/// <see cref="Site"/> is the direction (from the body's centre) of the habitat anchor.
/// </summary>
public sealed record AsteroidParameters(
    int Seed,
    Vector3 SemiAxes,
    int Subdivisions,
    double Density,
    Vector3 Site,
    int Craters,
    int Boulders,
    float MasconCell)
{
    /// <summary>
    /// Safford Enlil's host, the rubble-pile remnant beyond Ereshkigal (canon: a loose rubble pile, anchored with
    /// wide pier rafts). Placeholders, not canon: the 1,500 m mean radius, the shape, and a rubble-pile density of
    /// 2,000 kg/m³. The site is "north and a little sunward", where the system file had Safford.
    /// </summary>
    public static readonly AsteroidParameters SaffordEnlil = new(
        Seed: 48,
        SemiAxes: new Vector3(1800, 1450, 1250),
        Subdivisions: 5,
        Density: 2000,
        Site: Vector3.Normalize(new Vector3(637.4f, -1104f, 6373.8f)),
        Craters: 32,
        Boulders: 260,
        MasconCell: 300);
}

/// <summary>One point mass of a body's gravity model: where it is (model coordinates, m) and its GM (m³/s²).</summary>
public readonly record struct Mascon(Vector3d Position, double Gm);

/// <summary>A double-precision vector, for summing gravity (the model itself is single precision).</summary>
public readonly record struct Vector3d(double X, double Y, double Z)
{
    public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3d operator *(Vector3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3d operator -(Vector3d a) => new(-a.X, -a.Y, -a.Z);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public static implicit operator Vector3d(Vector3 v) => new(v.X, v.Y, v.Z);
    public Vector3 ToFloat() => new((float)X, (float)Y, (float)Z);
}

/// <summary>Where the habitat anchor ended up: what the system file needs to put the station's frame on it.</summary>
/// <param name="Hub">The arc-module's hub centre (model coordinates).</param>
/// <param name="HubOrientation">The station frame's orientation: its +Z (the hub's docking port) points down the pier.</param>
/// <param name="CentreOfMass">Where the mascons' centre of mass was in the shape's coordinates: the model is moved by
/// minus this, so the frame's origin is the body's centre of mass. Move the mascons by the same.</param>
/// <param name="InscribedRadius">The largest sphere about the centre of mass inside the rock: the system file's body
/// radius (eclipses), which then never takes in the station or anyone on the surface.</param>
public sealed record AnchorPlacement(Vector3 Hub, Quaternion HubOrientation, Vector3 CentreOfMass, float InscribedRadius);

public static class AsteroidLayout
{
    /// <summary>Newton's constant (m³ kg⁻¹ s⁻²).</summary>
    public const double G = 6.6743e-11;

    /// <summary>
    /// How far the Safford arc-module reaches from its hub: radially (deck, ballast) and along its axis toward
    /// the pier (half the deck width plus the shell and its bounds' reach); see RingLayout.
    /// </summary>
    public const float ArcReach = 135f, ArcHalfDepth = 11.75f;

    /// <summary>Clear space between the highest rock and the arc's lowest swept point (m).</summary>
    public const float ArcClearance = 35f;

    /// <summary>The pier's top sits this far from the hub, toward the rock: just past the arc's bounds (local z 11.75).</summary>
    public const float PierTopFromHub = 13f;

    /// <summary>The rock's bounds reach this far above its highest point, and this far past its other faces.</summary>
    public const float BoundsTop = 20f, BoundsMargin = 30f;

    public const float PierWidth = 3f, PlatformLength = 8f, PlatformThickness = 0.5f, PierBounds = 12f;
    public const float HabitatRaft = 30f, GateRaft = 24f, RaftAbove = 0.5f;
    public const float GateDistance = 320f, GateChamberSize = 16f, GateChamberHeight = 12f;
    public const float BridgeWidth = 4f, BridgeThickness = 1f, BridgeAbove = 3f;

    /// <summary>The surface's distance from the centre along unit direction <paramref name="d"/>.</summary>
    public static Func<Vector3, float> Shape(AsteroidParameters p)
    {
        var random = new Random(p.Seed);
        float Next(float min, float max) => min + (float)random.NextDouble() * (max - min);
        Vector3 Direction()
        {
            while (true)
            {
                var v = new Vector3(Next(-1, 1), Next(-1, 1), Next(-1, 1));
                if (v.LengthSquared() is > 0.01f and <= 1) return Vector3.Normalize(v);
            }
        }

        // Broad lumps: a few long waves across the body.
        var waves = Enumerable.Range(0, 8).Select(_ => (Axis: Direction(), Amplitude: Next(0.02f, 0.055f), Frequency: Next(1.2f, 3.5f), Phase: Next(0, 2 * MathF.PI))).ToArray();
        // Craters: a bowl and a raised rim, kept off the anchor site so the rafts sit on fairly even ground.
        var craters = new List<(Vector3 Centre, float Radius)>();
        while (craters.Count < p.Craters)
        {
            var c = Direction();
            var radius = Next(0.06f, 0.32f);
            if (MathF.Acos(Math.Clamp(Vector3.Dot(c, p.Site), -1, 1)) > radius * 1.6f + 0.12f) craters.Add((c, radius));
        }

        // Boulders: small mounds, tens of metres across.
        var boulders = Enumerable.Range(0, p.Boulders).Select(_ => (Centre: Direction(), Width: Next(0.008f, 0.025f), Height: Next(0.002f, 0.006f))).ToArray();

        var a = p.SemiAxes;
        return d =>
        {
            var ellipsoid = 1 / MathF.Sqrt(d.X * d.X / (a.X * a.X) + d.Y * d.Y / (a.Y * a.Y) + d.Z * d.Z / (a.Z * a.Z));
            var relief = 0f;
            foreach (var w in waves) relief += w.Amplitude * MathF.Sin(w.Frequency * Vector3.Dot(d, w.Axis) + w.Phase);
            foreach (var (centre, radius) in craters)
            {
                var x = MathF.Acos(Math.Clamp(Vector3.Dot(d, centre), -1, 1)) / radius;
                if (x < 1) relief -= 0.18f * radius * (1 - x * x);
                relief += 0.05f * radius * MathF.Exp(-MathF.Pow((x - 1) / 0.22f, 2));
            }

            foreach (var (centre, width, height) in boulders)
            {
                var t = MathF.Acos(Math.Clamp(Vector3.Dot(d, centre), -1, 1)) / width;
                if (t < 3) relief += height * MathF.Exp(-t * t);
            }

            return ellipsoid * (1 + relief);
        };
    }

    /// <summary>A unit icosphere: <paramref name="subdivisions"/> times split, wound counter-clockwise from outside.</summary>
    public static (List<Vector3> Vertices, List<int> Indices) Icosphere(int subdivisions)
    {
        var t = (1 + MathF.Sqrt(5)) / 2;
        var vertices = new List<Vector3>
        {
            new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
            new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
            new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
        };
        for (var i = 0; i < vertices.Count; i++) vertices[i] = Vector3.Normalize(vertices[i]);
        var faces = new List<(int, int, int)>
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11),
            (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9),
            (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };

        for (var s = 0; s < subdivisions; s++)
        {
            var midpoints = new Dictionary<(int, int), int>();
            int Mid(int i, int j)
            {
                var key = i < j ? (i, j) : (j, i);
                if (!midpoints.TryGetValue(key, out var m))
                {
                    m = vertices.Count;
                    vertices.Add(Vector3.Normalize(vertices[i] + vertices[j]));
                    midpoints[key] = m;
                }

                return m;
            }

            var next = new List<(int, int, int)>(faces.Count * 4);
            foreach (var (a, b, c) in faces)
            {
                var ab = Mid(a, b);
                var bc = Mid(b, c);
                var ca = Mid(c, a);
                next.AddRange([(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]);
            }

            faces = next;
        }

        return (vertices, faces.SelectMany(f => new[] { f.Item1, f.Item2, f.Item3 }).ToList());
    }

    /// <summary>The rock's surface: the icosphere's directions pushed out to the shape.</summary>
    public static (List<Vector3> Vertices, List<int> Indices) Surface(AsteroidParameters p)
    {
        var shape = Shape(p);
        var (directions, indices) = Icosphere(p.Subdivisions);
        return (directions.Select(d => d * shape(d)).ToList(), indices);
    }

    /// <summary>
    /// The gravity model: the body cut into cubes of side <see cref="AsteroidParameters.MasconCell"/>, each cube's
    /// rock (found by sampling it 6 × 6 × 6) one mascon at its centroid, of mass density × volume.
    /// </summary>
    public static List<Mascon> Mascons(AsteroidParameters p, int samples = 6)
    {
        var shape = Shape(p);
        var cell = p.MasconCell;
        var sub = cell / samples;
        var subMass = p.Density * sub * sub * sub;
        var reach = MathF.Max(p.SemiAxes.X, MathF.Max(p.SemiAxes.Y, p.SemiAxes.Z)) * 1.4f;
        var n = (int)MathF.Ceiling(reach / cell);
        var mascons = new List<Mascon>();
        for (var i = -n; i < n; i++)
        for (var j = -n; j < n; j++)
        for (var k = -n; k < n; k++)
        {
            var sum = new Vector3d(0, 0, 0);
            var count = 0;
            for (var a = 0; a < samples; a++)
            for (var b = 0; b < samples; b++)
            for (var c = 0; c < samples; c++)
            {
                var q = new Vector3((i + (a + 0.5f) / samples) * cell, (j + (b + 0.5f) / samples) * cell, (k + (c + 0.5f) / samples) * cell);
                var r = q.Length();
                if (r < shape(q / r))
                {
                    sum += q;
                    count++;
                }
            }

            if (count > 0) mascons.Add(new Mascon(sum * (1.0 / count), G * subMass * count));
        }

        return mascons;
    }

    /// <summary>Gravitational acceleration at <paramref name="at"/> (model coordinates) from <paramref name="mascons"/>.</summary>
    public static Vector3d Gravity(IReadOnlyList<Mascon> mascons, Vector3d at)
    {
        var sum = new Vector3d(0, 0, 0);
        foreach (var m in mascons)
        {
            var d = m.Position - at;
            var r = d.Length;
            sum += d * (m.Gm / (r * r * r));
        }

        return sum;
    }

    /// <summary>The rock, its anchor and its gravity model; <paramref name="placement"/> says where the hub goes.</summary>
    public static BoxModel Build(AsteroidParameters p, IReadOnlyList<Mascon> mascons, out AnchorPlacement placement)
    {
        var shape = Shape(p);
        var (vertices, indices) = Surface(p);
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();

        // The anchor's frame: up against the pull at the site, east and north level.
        var site = Ground(shape, p.Site);
        var up = Vector3.Normalize(-Gravity(mascons, site).ToFloat());
        var east = Vector3.Normalize(Vector3.Cross(MathF.Abs(up.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX, up));
        var north = Vector3.Cross(up, east);
        var level = Basis(east, up, Vector3.Cross(east, up)); // box x = east, y = up, z = south
        float Height(Vector3 q) => Vector3.Dot(q - site, up);
        Vector3 At(float e, float n, float h) => site + east * e + north * n + up * h;
        Vector3 GroundAt(float e, float n) => Drop(shape, At(e, n, 0), up);
        (float Min, float Max) Terrain(float e, float n, float size)
        {
            var heights = new List<float>();
            for (var a = 0; a <= 8; a++)
            for (var b = 0; b <= 8; b++)
                heights.Add(Height(GroundAt(e + (a / 8f - 0.5f) * size, n + (b / 8f - 0.5f) * size)));
            return (heights.Min(), heights.Max());
        }

        // The hub clears the highest rock anywhere by ArcClearance: the arc can sweep a full circle over the body.
        var highest = vertices.Max(Height);
        var hubHeight = highest + ArcHalfDepth + ArcClearance;
        var hub = At(0, 0, hubHeight);
        var boundsTop = highest + BoundsTop;

        // Habitat raft: a slab on the ground, thick enough to meet its lowest point.
        var (habitatLow, habitatHigh) = Terrain(0, 0, HabitatRaft);
        var habitatTop = habitatHigh + RaftAbove;
        AddSlab(boxes, "HabitatRaft-col", "Raft", At(0, 0, 0), HabitatRaft, HabitatRaft, habitatLow - 1, habitatTop, level, up);

        // The pier: from the raft to a platform just past the arc's bounds, under the hub's docking port.
        var pierTop = hubHeight - PierTopFromHub;
        var pierLength = pierTop - PlatformThickness - habitatTop;
        boxes.Add(new BoxNode("Pier-col", "Pier", At(0, 0, habitatTop + pierLength / 2), level, new Vector3(PierWidth, pierLength, PierWidth)));
        // The platform runs north-south only: the ladder up the pier's east face passes it.
        boxes.Add(new BoxNode("PierPlatform-col", "Pier", At(0, 0, pierTop - PlatformThickness / 2), level, new Vector3(PierWidth, PlatformThickness, PlatformLength)));
        AddPierLadder(boxes, At(0, 0, 0), east, north, up, habitatTop, pierTop);

        // The gate anchor: its own raft GateDistance away, where the bridge to it can be lowest, with the gate chamber on it.
        var best = Enumerable.Range(0, 12)
            .Select(k => k * MathF.PI / 6)
            .Select(angle =>
            {
                var dir = east * MathF.Cos(angle) + north * MathF.Sin(angle);
                var e = Vector3.Dot(dir, east) * GateDistance;
                var n = Vector3.Dot(dir, north) * GateDistance;
                var along = Enumerable.Range(0, 33).Select(s => s / 32f).Max(s => Height(GroundAt(e * s, n * s)));
                var (low, high) = Terrain(e, n, GateRaft);
                return (E: e, N: n, Along: along, Low: low, High: high, Bridge: MathF.Max(along, MathF.Max(high, habitatHigh)) + BridgeAbove);
            })
            .Where(g => g.High + RaftAbove + GateChamberHeight < boundsTop - 2)
            .MinBy(g => g.Bridge);
        var gateTop = best.High + RaftAbove;
        AddSlab(boxes, "GateRaft-col", "Raft", At(best.E, best.N, 0), GateRaft, GateRaft, best.Low - 1, gateTop, level, up);
        boxes.Add(new BoxNode("GateChamber-col", "Gate", At(best.E, best.N, gateTop + GateChamberHeight / 2), level,
            new Vector3(GateChamberSize, GateChamberHeight, GateChamberSize)));

        // The bridge: a straight girder between the rafts above the ground between them, on a pylon at each end.
        var bridgeBottom = best.Bridge;
        var bridgeDir = Vector3.Normalize(east * best.E + north * best.N);
        var bridgeLength = new Vector2(best.E, best.N).Length() - (HabitatRaft + GateRaft) / 4;
        var bridgeStart = HabitatRaft / 4;
        var bridgeCentre = site + bridgeDir * (bridgeStart + bridgeLength / 2) + up * (bridgeBottom + BridgeThickness / 2);
        var bridgeBasis = Basis(Vector3.Cross(up, bridgeDir), up, bridgeDir);
        boxes.Add(new BoxNode("Bridge-col", "Raft", bridgeCentre, bridgeBasis, new Vector3(BridgeWidth, BridgeThickness, bridgeLength)));
        foreach (var (name, distance, top) in new[] { ("PylonHabitat-col", bridgeStart, habitatTop), ("PylonGate-col", bridgeStart + bridgeLength, gateTop) })
        {
            var height = bridgeBottom - top;
            if (height > 0.1f)
            {
                boxes.Add(new BoxNode(name, "Pier", site + bridgeDir * distance + up * (top + height / 2), bridgeBasis, new Vector3(BridgeWidth, height, 1.5f)));
            }
        }

        // Spawn on the habitat raft, east of the pier, facing it; two crates on the raft's far side.
        markers.Add(new MarkerNode("Spawn", At(7, 0, habitatTop), Basis(north, up, east)));
        markers.Add(new MarkerNode("Crate.000", At(-7, 4, habitatTop + 0.35f), level));
        markers.Add(new MarkerNode("Crate.001", At(-7, -4, habitatTop + 0.35f), level));

        // The hub, for the system file: the station frame's +Z (the docking port) points down the pier.
        var hubOrientation = Basis(east, -north, -up);
        markers.Add(new MarkerNode("Hub", hub, hubOrientation));

        // Bounds: round the rock (in the anchor's axes), stopping BoundsTop above its highest point, well under the
        // arc; and up the pier, overlapping the arc's bounds (local z 11.75) by 0.2 m.
        var heights = vertices.Select(Height).ToList();
        var eastExtent = vertices.Select(v => Vector3.Dot(v - site, east)).ToList();
        var northExtent = vertices.Select(v => Vector3.Dot(v - site, north)).ToList();
        var (e0, e1) = (eastExtent.Min() - BoundsMargin, eastExtent.Max() + BoundsMargin);
        var (n0, n1) = (northExtent.Min() - BoundsMargin, northExtent.Max() + BoundsMargin);
        var (h0, h1) = (heights.Min() - BoundsMargin, boundsTop);
        boxes.Add(new BoxNode("Rock-bounds", "Bounds", At((e0 + e1) / 2, (n0 + n1) / 2, (h0 + h1) / 2), level, new Vector3(e1 - e0, h1 - h0, n1 - n0)));
        var pierBoundsTop = hubHeight - (ArcHalfDepth - 0.2f);
        boxes.Add(new BoxNode("Pier-bounds", "Bounds", At(0, 0, (boundsTop + pierBoundsTop) / 2), level, new Vector3(PierBounds, pierBoundsTop - boundsTop, PierBounds)));

        // Put the frame's origin on the centre of mass.
        var com = CentreOfMass(mascons).ToFloat();
        var model = new BoxModel(
            boxes.Select(b => b with { Position = b.Position - com }).ToList(),
            markers.Select(m => m with { Position = m.Position - com }).ToList())
        {
            Surfaces = [new SurfaceNode("Rock-colmesh", "Rock", vertices.Select(v => v - com).ToList(), indices)],
        };
        placement = new AnchorPlacement(hub - com, hubOrientation, com, vertices.Min(v => (v - com).Length()));
        return model;
    }

    /// <summary>The mascons' centre of mass.</summary>
    public static Vector3d CentreOfMass(IReadOnlyList<Mascon> mascons)
    {
        var sum = new Vector3d(0, 0, 0);
        var gm = 0.0;
        foreach (var m in mascons)
        {
            sum += m.Position * m.Gm;
            gm += m.Gm;
        }

        return sum * (1 / gm);
    }

    /// <summary>The surface point along unit direction <paramref name="d"/> from the centre.</summary>
    private static Vector3 Ground(Func<Vector3, float> shape, Vector3 d) => d * shape(d);

    /// <summary>Where the vertical line through <paramref name="from"/> (along <paramref name="up"/>) meets the surface, by bisection.</summary>
    private static Vector3 Drop(Func<Vector3, float> shape, Vector3 from, Vector3 up)
    {
        bool Inside(Vector3 q) => q.Length() < shape(Vector3.Normalize(q));
        float lo = -600, hi = 600; // lo inside, hi outside
        for (var i = 0; i < 40; i++)
        {
            var mid = (lo + hi) / 2;
            if (Inside(from + up * mid)) lo = mid;
            else hi = mid;
        }

        return from + up * ((lo + hi) / 2);
    }

    /// <summary>A level slab of <paramref name="width"/> × <paramref name="depth"/> from height <paramref name="bottom"/> to <paramref name="top"/> over <paramref name="at"/>.</summary>
    private static void AddSlab(List<BoxNode> boxes, string name, string material, Vector3 at, float width, float depth, float bottom, float top, Quaternion level, Vector3 up) =>
        boxes.Add(new BoxNode(name, material, at + up * ((bottom + top) / 2), level, new Vector3(width, top - bottom, depth)));

    /// <summary>
    /// A ladder up the pier's east face, from the raft to the platform: rails, rungs every 0.35 m, and the climbable
    /// volume, its centre line 0.4 m east of the rungs (climb along +Y = up; local +X, toward the rungs, is west).
    /// </summary>
    private static void AddPierLadder(List<BoxNode> boxes, Vector3 foot, Vector3 east, Vector3 north, Vector3 up, float bottom, float top)
    {
        var face = PierWidth / 2 + 0.08f;
        var basis = Basis(-east, up, Vector3.Cross(-east, up)); // x west (toward the rungs), y up, z north
        var length = top - bottom;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(new BoxNode($"PierLadderRail{(side < 0 ? "S" : "N")}", "Ladder", foot + east * face + north * (side * 0.3f) + up * (bottom + length / 2), basis,
                new Vector3(0.06f, length, 0.06f)));
        }

        var rung = 0;
        for (var h = bottom + 0.3f; h < top; h += 0.35f)
        {
            boxes.Add(new BoxNode($"PierLadderRung.{rung++:000}", "Ladder", foot + east * face + up * h, basis, new Vector3(0.04f, 0.04f, 0.6f)));
        }

        boxes.Add(new BoxNode("Pier-ladder", "Ladder", foot + east * (face + 0.4f) + up * (bottom + (length + 1.5f) / 2), basis, new Vector3(1.6f, length + 1.5f, 3)));
    }
}
