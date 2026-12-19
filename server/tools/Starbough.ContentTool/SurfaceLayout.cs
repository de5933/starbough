using System.Numerics;
using static Starbough.ContentTool.BoxModel;

namespace Starbough.ContentTool;

/// <summary>
/// A settlement site on a planet: a patch of terrain round it, curved with the planet, and the settlement's surface
/// works. The site's frame sits on the planet at <see cref="Site"/> (a unit direction from the planet's centre, in the
/// planet frame's axes), with +Y up (radially out), +X east and −Z north; its origin is on the levelled ground.
/// </summary>
public sealed record SurfaceParameters(
    int Seed,
    double PlanetRadius,
    Vector3d Site,
    float HalfSize,
    float FineHalfSize,
    float FineStep,
    float Growth,
    float FlatRadius,
    float BlendRadius,
    float ReliefAmplitude,
    int Craters)
{
    /// <summary>
    /// Ereshkigal's phosphorus outpost (Infrastructure §3): airless, on the permanent night side, cut-and-cover, a
    /// floodlit landing pad and surface radiator fields. The site is 33° from the antistellar point (at time 0, which
    /// the tidally locked ereshkigal-surface frame keeps). Terrain and layout are placeholders.
    /// </summary>
    public static readonly SurfaceParameters Ereshkigal = new(
        Seed: 3000,
        PlanetRadius: 4.1425e6,
        Site: Normalize(new Vector3d(-7.7160502e6, 9.1956306e6, 3.2164737e6)),
        HalfSize: 5800,
        FineHalfSize: 640,
        FineStep: 6,
        Growth: 1.08f,
        FlatRadius: 700,
        BlendRadius: 1000,
        ReliefAmplitude: 28,
        Craters: 140);

    private static Vector3d Normalize(Vector3d v) => v * (1 / v.Length);
}

/// <summary>Where the site ended up on the planet: what the system file needs for the site frame.</summary>
/// <param name="Position">The site frame's origin in the planet's surface frame (m).</param>
/// <param name="Orientation">The site frame's orientation in the planet's surface frame's axes.</param>
public sealed record SitePlacement(Vector3d Position, Quaternion Orientation);

public static class SurfaceLayout
{
    // The habitation block's civic level (the top of five), reached by a ramp cut down from the surface.
    public const float Cover = 3f;                 // canon: 2–3 m of regolith over the roof, plus the roof slab
    public const float HallFloor = -8.5f, HallHeight = 5f, HallSize = 24f, HallZ = 40f;
    public const float CorridorWidth = 4f, CorridorHeight = 3.5f, CorridorEndZ = 16f;
    public const float RampWidth = 6f, RampSlopeDegrees = 10f;
    public const float Wall = 0.4f;
    public const float PadSize = 50f, PadZ = -170f, PadHeight = 0.3f, TowerHeight = 18f;
    public const float PanelLength = 160f, PanelWidth = 20f, PanelHeight = 1.8f, PanelSpacing = 26f;
    public const int PanelsPerField = 8;
    /// <summary>How high the site's bounds and its edge walls reach (m): past where anyone climbs on RCS.</summary>
    public const float Ceiling = 60000f;

    /// <summary>Where the ramp meets the surface: it falls from here, northernmost, to the corridor.</summary>
    public static float RampTopZ => CorridorEndZ - (-HallFloor) / MathF.Tan(RampSlopeDegrees * MathF.PI / 180);

    /// <summary>The site, its terrain and its works; <paramref name="placement"/> says where the site frame goes.</summary>
    public static BoxModel Build(SurfaceParameters p, out SitePlacement placement)
    {
        var up = p.Site;
        var east = Normalize(Cross(new Vector3d(0, 0, 1), up));
        var north = Cross(up, east);
        var height = Relief(p, east, north);
        var level = height(0, 0);
        var origin = up * (p.PlanetRadius + level);

        // A site point (tangent coordinates x east, z south) on the ground, in site coordinates.
        Vector3 Ground(float x, float z)
        {
            var onPlane = origin + east * x - north * z;
            var d = Normalize(onPlane);
            var r = p.PlanetRadius + height(x, z);
            var q = d * r - origin;
            return new Vector3((float)Dot(q, east), (float)Dot(q, up), (float)-Dot(q, north));
        }

        var (vertices, indices) = Terrain(p, Ground);
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        AddEntrance(boxes, markers);
        AddPad(boxes, markers);
        AddRadiators(boxes);
        AddEdges(boxes, p);

        var orientation = Basis(east.ToFloat(), up.ToFloat(), (-north).ToFloat());
        placement = new SitePlacement(origin, orientation);
        return new BoxModel(boxes, markers) { Surfaces = [new SurfaceNode("Terrain-colmesh", "Regolith", vertices, indices)] };
    }

    /// <summary>
    /// Terrain height (m above the planet's radius) at tangent coordinates (x east, z south): rolling relief and
    /// craters, levelled across the settlement (out to FlatRadius, blending back by BlendRadius).
    /// </summary>
    public static Func<float, float, float> Relief(SurfaceParameters p, Vector3d east, Vector3d north)
    {
        var random = new Random(p.Seed);
        float Next(float min, float max) => min + (float)random.NextDouble() * (max - min);

        // Rolling relief: a sum of plane waves at falling wavelengths (a cheap, smooth fBm).
        var waves = Enumerable.Range(0, 7).SelectMany(octave =>
        {
            var wavelength = 2400f / MathF.Pow(2.1f, octave);
            var amplitude = p.ReliefAmplitude / MathF.Pow(2.3f, octave);
            return Enumerable.Range(0, 5).Select(_ =>
            {
                var angle = Next(0, 2 * MathF.PI);
                return (Kx: MathF.Cos(angle) * 2 * MathF.PI / wavelength, Kz: MathF.Sin(angle) * 2 * MathF.PI / wavelength, Amplitude: amplitude / 2.2f, Phase: Next(0, 2 * MathF.PI));
            });
        }).ToArray();

        // Craters: mostly small, a few large, none breaking into the levelled settlement.
        var craters = new List<(float X, float Z, float Radius)>();
        while (craters.Count < p.Craters)
        {
            var radius = 12 * MathF.Pow(Next(0, 1), -0.9f);
            if (radius > 900) continue;
            var x = Next(-p.HalfSize, p.HalfSize);
            var z = Next(-p.HalfSize, p.HalfSize);
            if (MathF.Sqrt(x * x + z * z) - 1.6f * radius > p.BlendRadius) craters.Add((x, z, radius));
        }

        float Natural(float x, float z)
        {
            var h = 0f;
            foreach (var w in waves) h += w.Amplitude * MathF.Sin(w.Kx * x + w.Kz * z + w.Phase);
            foreach (var (cx, cz, radius) in craters)
            {
                var dx = x - cx;
                var dz = z - cz;
                var t = MathF.Sqrt(dx * dx + dz * dz) / radius;
                if (t > 2.5f) continue;
                if (t < 1) h -= 0.22f * radius * (1 - t * t);
                h += 0.06f * radius * MathF.Exp(-MathF.Pow((t - 1) / 0.25f, 2));
            }

            return h;
        }

        var flat = Natural(0, 0);
        return (x, z) =>
        {
            var rho = MathF.Sqrt(x * x + z * z);
            var blend = Math.Clamp((rho - p.FlatRadius) / (p.BlendRadius - p.FlatRadius), 0, 1);
            blend = blend * blend * (3 - 2 * blend);
            return flat + (Natural(x, z) - flat) * blend;
        };
    }

    /// <summary>
    /// The terrain mesh: a grid whose lines are FineStep apart out to FineHalfSize, then Growth times further apart
    /// each step out to HalfSize, with lines on the ramp's edges, so the ramp's cut is exactly rectangular (its cells
    /// are left out).
    /// </summary>
    public static (List<Vector3> Vertices, List<int> Indices) Terrain(SurfaceParameters p, Func<float, float, Vector3> ground)
    {
        var xs = Axis(p, [-RampWidth / 2, RampWidth / 2]);
        var zs = Axis(p, [RampTopZ, CorridorEndZ]);
        var vertices = new List<Vector3>(xs.Count * zs.Count);
        foreach (var z in zs)
        foreach (var x in xs)
            vertices.Add(ground(x, z));

        var indices = new List<int>();
        for (var j = 0; j + 1 < zs.Count; j++)
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            var cx = (xs[i] + xs[i + 1]) / 2;
            var cz = (zs[j] + zs[j + 1]) / 2;
            if (MathF.Abs(cx) < RampWidth / 2 && cz > RampTopZ && cz < CorridorEndZ) continue; // the ramp's cut

            var a = j * xs.Count + i;
            var b = a + 1;
            var c = a + xs.Count;
            var d = c + 1;
            // Counter-clockwise seen from above (+Y): x east, z south.
            indices.AddRange([a, c, b, b, c, d]);
        }

        return (vertices, indices);
    }

    private static List<float> Axis(SurfaceParameters p, float[] extra)
    {
        var half = new List<float>();
        for (var v = 0f; v < p.FineHalfSize; v += p.FineStep) half.Add(v);
        var step = p.FineStep;
        var at = half[^1];
        while (at < p.HalfSize)
        {
            step *= p.Growth;
            at = MathF.Min(at + step, p.HalfSize);
            half.Add(at);
        }

        return half.Skip(1).Select(v => -v).Concat(half).Concat(extra)
            .Select(v => MathF.Round(v, 3)).Distinct().Order().ToList();
    }

    /// <summary>
    /// The way in: a ramp cut down from the surface (north end) to a short corridor under the cover, and the
    /// civic hall on the habitation block's top level (canon: communal/civic space), with chairs, crates and lamps.
    /// </summary>
    private static void AddEntrance(List<BoxNode> boxes, List<MarkerNode> markers)
    {
        var level = Quaternion.Identity;
        void Box(string name, string material, float x0, float x1, float y0, float y1, float z0, float z1) =>
            boxes.Add(new BoxNode(name, material, new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), level, new Vector3(x1 - x0, y1 - y0, z1 - z0)));

        // Ramp: a slab whose top runs from the surface at RampTopZ down to the corridor floor at CorridorEndZ.
        var slope = RampSlopeDegrees * MathF.PI / 180;
        var run = CorridorEndZ - RampTopZ;
        var length = run / MathF.Cos(slope);
        const float thick = 0.5f;
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, slope); // top surface falls toward +Z (south)
        var topMid = new Vector3(0, HallFloor / 2, (RampTopZ + CorridorEndZ) / 2);
        var normal = Vector3.Transform(Vector3.UnitY, tilt);
        boxes.Add(new BoxNode("Ramp-col", "Concrete", topMid - normal * (thick / 2), tilt, new Vector3(RampWidth, thick, length)));

        // The cut's walls, up a little past the ground so the terrain's edge tucks behind them, and the headwall over
        // the corridor's mouth.
        foreach (var side in new[] { -1, 1 })
        {
            Box($"Cut{(side < 0 ? "W" : "E")}-col", "Concrete", side * RampWidth / 2 + (side < 0 ? -Wall : 0), side * RampWidth / 2 + (side < 0 ? 0 : Wall),
                HallFloor - 0.5f, 0.4f, RampTopZ - 0.5f, CorridorEndZ);
        }

        Box("Headwall-col", "Concrete", -RampWidth / 2 - Wall, RampWidth / 2 + Wall, HallFloor + CorridorHeight, 0.4f, CorridorEndZ, CorridorEndZ + Wall);

        // Corridor (the airlock run): floor, ceiling and walls from the cut to the hall's north wall.
        var hallNorth = HallZ - HallSize / 2;
        var cw = CorridorWidth / 2;
        Box("CorridorFloor-col", "Concrete", -RampWidth / 2, RampWidth / 2, HallFloor - 0.5f, HallFloor, CorridorEndZ, hallNorth);
        Box("CorridorCeiling-col", "Concrete", -cw - Wall, cw + Wall, HallFloor + CorridorHeight, HallFloor + CorridorHeight + Wall, CorridorEndZ, hallNorth);
        foreach (var side in new[] { -1, 1 })
        {
            Box($"Corridor{(side < 0 ? "W" : "E")}-col", "HallWall", side < 0 ? -cw - Wall : cw, side < 0 ? -cw : cw + Wall,
                HallFloor, HallFloor + CorridorHeight, CorridorEndZ + Wall, hallNorth);
            // Between the cut (6 m wide) and the corridor (4 m) at its mouth.
            Box($"CorridorMouth{(side < 0 ? "W" : "E")}-col", "Concrete", side < 0 ? -RampWidth / 2 : cw, side < 0 ? -cw : RampWidth / 2,
                HallFloor, HallFloor + CorridorHeight, CorridorEndZ, CorridorEndZ + Wall);
        }

        // The airlock: a door across each end of the corridor, sliding east into the ground beside it (doors slide
        // along their local +X by their width; content/README.md). The chamber between is the corridor's middle.
        foreach (var (name, z) in new[] { ("Outer", CorridorEndZ + Wall + 1.0f), ("Inner", hallNorth - 1.0f) })
        {
            Box($"Airlock.Site.{name}-door", "Door", -cw - 0.2f, cw + 0.2f, HallFloor + 0.01f, HallFloor + CorridorHeight - 0.01f, z - 0.075f, z + 0.075f);
        }

        // The hall: floor, ceiling, four walls (the north one with the corridor's opening).
        var h = HallSize / 2;
        var top = HallFloor + HallHeight;
        Box("HallFloor-col", "HallFloor", -h - Wall, h + Wall, HallFloor - 0.5f, HallFloor, HallZ - h - Wall, HallZ + h + Wall);
        Box("HallCeiling-col", "Concrete", -h - Wall, h + Wall, top, top + Wall, HallZ - h - Wall, HallZ + h + Wall);
        Box("HallWallS-col", "HallWall", -h - Wall, h + Wall, HallFloor, top, HallZ + h, HallZ + h + Wall);
        Box("HallWallW-col", "HallWall", -h - Wall, -h, HallFloor, top, HallZ - h, HallZ + h);
        Box("HallWallE-col", "HallWall", h, h + Wall, HallFloor, top, HallZ - h, HallZ + h);
        Box("HallWallNW-col", "HallWall", -h - Wall, -cw - Wall, HallFloor, top, hallNorth - Wall, hallNorth);
        Box("HallWallNE-col", "HallWall", cw + Wall, h + Wall, HallFloor, top, hallNorth - Wall, hallNorth);
        Box("HallWallNTop-col", "HallWall", -cw - Wall, cw + Wall, HallFloor + CorridorHeight, top, hallNorth - Wall, hallNorth);

        // Furniture: a row of chairs facing the room's middle from the south wall, a console, crates by the east wall.
        for (var k = 0; k < 4; k++)
        {
            var seat = new Vector3((k - 1.5f) * 1.2f, HallFloor + ChairLayout.SeatHeight, HallZ + h - 2.5f);
            ChairLayout.Add(boxes, markers, $"Seat.{k:000}", $"Hall{k}", seat, Vector3.UnitY, -Vector3.UnitZ);
        }

        Box("HallConsole-col", "Console", -2, 2, HallFloor, HallFloor + 1.0f, HallZ + h - 6, HallZ + h - 5.2f);
        for (var k = 0; k < 3; k++)
        {
            markers.Add(new MarkerNode($"Crate.{k:000}", new Vector3(h - 1.5f, HallFloor + 0.35f, HallZ - 3 + k * 1.2f), level));
        }

        // Lamps: two in the hall, one in the corridor, one over the top of the ramp.
        markers.Add(new MarkerNode("Lamp.Hall0", new Vector3(-6, top - 0.6f, HallZ), level));
        markers.Add(new MarkerNode("Lamp.Hall1", new Vector3(6, top - 0.6f, HallZ), level));
        markers.Add(new MarkerNode("Lamp.Corridor", new Vector3(0, HallFloor + CorridorHeight - 0.4f, (CorridorEndZ + hallNorth) / 2), level));
        markers.Add(new MarkerNode("Lamp.Ramp", new Vector3(0, 4, RampTopZ - 3), level));
        Box("RampLampPost-col", "Pier", -0.15f + 3.6f, 0.15f + 3.6f, -0.5f, 4.2f, RampTopZ - 3.15f, RampTopZ - 2.85f);
        Box("RampLampHead", "LampGlow", 0.3f, 3.9f, 4.0f, 4.25f, RampTopZ - 3.25f, RampTopZ - 2.75f);

        // Spawn in the hall's middle for the travel point; the landing pad has the world's spawn.
        var facingNorth = Basis(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ); // −Z (north) toward the corridor
        markers.Add(new MarkerNode("Hall", new Vector3(0, HallFloor, HallZ + 2), facingNorth));
    }

    /// <summary>
    /// The landing pad (canon: fully propulsive landings, floodlit towers, beacon and perimeter arrays): a slab north
    /// of the ramp, a floodlight tower at each corner and beacon posts round its edge. The spawn stands on it.
    /// </summary>
    private static void AddPad(List<BoxNode> boxes, List<MarkerNode> markers)
    {
        var level = Quaternion.Identity;
        var h = PadSize / 2;
        boxes.Add(new BoxNode("Pad-col", "Pad", new Vector3(0, PadHeight / 2 - 0.5f, PadZ), level, new Vector3(PadSize, PadHeight + 1, PadSize)));
        foreach (var sx in new[] { -1, 1 })
        foreach (var sz in new[] { -1, 1 })
        {
            var at = new Vector3(sx * (h + 3), 0, PadZ + sz * (h + 3));
            var name = $"{(sz < 0 ? "N" : "S")}{(sx < 0 ? "W" : "E")}";
            boxes.Add(new BoxNode($"Tower{name}-col", "Pier", at + new Vector3(0, TowerHeight / 2 - 0.5f, 0), level, new Vector3(0.8f, TowerHeight + 1, 0.8f)));
            boxes.Add(new BoxNode($"TowerHead{name}", "LampGlow", at + new Vector3(0, TowerHeight + 0.3f, 0), level, new Vector3(1.6f, 0.6f, 1.6f)));
            markers.Add(new MarkerNode($"Lamp.Tower{name}", at + new Vector3(-sx * 1.5f, TowerHeight - 0.5f, -sz * 1.5f), level));
        }

        var beacon = 0;
        for (var t = -h + PadSize / 8; t < h; t += PadSize / 4) // four a side, none on the edges' middles
        {
            foreach (var (x, z) in new[] { (t, -h), (h, t), (-t, h), (-h, -t) })
            {
                boxes.Add(new BoxNode($"BeaconPost.{beacon:000}-col", "Pier", new Vector3(x * 1.04f, 0.4f, PadZ + z * 1.04f), level, new Vector3(0.15f, 1.0f, 0.15f)));
                boxes.Add(new BoxNode($"Beacon.{beacon++:000}", "BeaconGlow", new Vector3(x * 1.04f, 0.95f, PadZ + z * 1.04f), level, new Vector3(0.25f, 0.15f, 0.25f)));
            }
        }

        // Spawn on the pad's south edge, facing south toward the ramp and the settlement.
        markers.Add(new MarkerNode("Spawn", new Vector3(0, PadHeight, PadZ + h - 4), Basis(-Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ)));
    }

    /// <summary>
    /// The reactor's surface radiators (canon: ~104,000 m², split across several spread-out panel fields): four
    /// fields of eight 160 × 20 m panels on posts, 1.8 m up.
    /// </summary>
    private static void AddRadiators(List<BoxNode> boxes)
    {
        var level = Quaternion.Identity;
        (float X, float Z)[] fields = [(-430, -260), (430, -260), (-430, 300), (430, 300)];
        for (var f = 0; f < fields.Length; f++)
        {
            var (fx, fz) = fields[f];
            for (var k = 0; k < PanelsPerField; k++)
            {
                var z = fz + (k - (PanelsPerField - 1) / 2f) * PanelSpacing;
                boxes.Add(new BoxNode($"Radiator.{f}.{k}-col", "Radiator", new Vector3(fx, PanelHeight, z), level, new Vector3(PanelLength, 0.1f, PanelWidth)));
                for (var post = 0; post < 5; post++)
                {
                    var x = fx + (post / 4f - 0.5f) * (PanelLength - 4);
                    foreach (var side in new[] { -1, 1 })
                    {
                        boxes.Add(new BoxNode($"RadiatorPost.{f}.{k}.{post}{(side < 0 ? "N" : "S")}-col", "Pier",
                            new Vector3(x, (PanelHeight - 0.05f) / 2 - 0.25f, z + side * (PanelWidth / 2 - 1)), level, new Vector3(0.25f, PanelHeight + 0.45f, 0.25f)));
                    }
                }
            }
        }
    }

    /// <summary>Invisible walls round the patch's edge, up to the ceiling, and the bounds the site's frame owns.</summary>
    private static void AddEdges(List<BoxNode> boxes, SurfaceParameters p)
    {
        var level = Quaternion.Identity;
        var e = p.HalfSize - 20;
        const float floor = -1000;
        var span = 2 * e + 20;
        foreach (var (name, centre, size) in new[]
        {
            ("EdgeN-colonly", new Vector3(0, (floor + Ceiling) / 2, -e - 5), new Vector3(span, Ceiling - floor, 10)),
            ("EdgeS-colonly", new Vector3(0, (floor + Ceiling) / 2, e + 5), new Vector3(span, Ceiling - floor, 10)),
            ("EdgeW-colonly", new Vector3(-e - 5, (floor + Ceiling) / 2, 0), new Vector3(10, Ceiling - floor, span)),
            ("EdgeE-colonly", new Vector3(e + 5, (floor + Ceiling) / 2, 0), new Vector3(10, Ceiling - floor, span)),
        })
        {
            boxes.Add(new BoxNode(name, "Bounds", centre, level, size));
        }

        boxes.Add(new BoxNode("Site-bounds", "Bounds", new Vector3(0, (floor + Ceiling) / 2, 0), level, new Vector3(2 * e, Ceiling - floor, 2 * e)));
    }

    private static Vector3d Cross(Vector3d a, Vector3d b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static double Dot(Vector3d a, Vector3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3d Normalize(Vector3d v) => v * (1 / v.Length);
}
