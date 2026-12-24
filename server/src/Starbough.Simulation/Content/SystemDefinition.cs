using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Content;

/// <summary>JSON shape of a <c>*.system.json</c> file. Units: metres, seconds, kilograms.</summary>
public sealed record SystemFile(string Name, IReadOnlyList<FrameEntry> Frames, SpawnEntry? Spawn, int? Order = null, IReadOnlyList<TravelPointEntry>? TravelPoints = null, SkyEntry? Sky = null);

/// <summary>
/// The system's background sky, for the client to draw: its host galaxy's unresolved glow, the sum of <c>galaxy</c>'s
/// components, and <c>stars</c> resolved stars (default 20,000, at most 200,000), a <c>clustered</c> fraction of them
/// (0–1, default 0.8) spread as the glow is and the rest evenly (the nearest stars), at effective temperatures evenly
/// spread over <c>starTemperature</c> (K, [coolest, hottest], default [3,500, 7,500]). <c>saturation</c> (≥ 0, default 1)
/// scales every colour's saturation: 1 is the true black-body colours, pale at stellar temperatures; more gives a
/// photograph's colour.
/// </summary>
public sealed record SkyEntry(int? Stars = null, double[]? StarTemperature = null, double? Clustered = null, IReadOnlyList<GalaxyEntry>? Galaxy = null, double? Saturation = null);

/// <summary>
/// A component of a galaxy's glow. Type "spheroid": an ellipsoidal Plummer sphere of stars, density ∝ (1 + m²)^−5/2
/// with m² = x² + y² + (z / <c>axisRatio</c>)² in core radii, z along <c>pole</c> (root frame axes; default +Z;
/// <c>axisRatio</c> 0–1, default 1, round). <c>centre</c> is its centre as seen from the system, in the root frame's
/// axes and core radii. Its glow is <c>brightness</c> (the sky's emissive value, ≥ 0) looking straight at the centre,
/// in the colour of a black body at <c>temperature</c> (K, default 5,772).
/// Type "disc": a thin disc seen from off its plane. <c>centre</c> is in disc radii (where its light ends) and
/// <c>brightness</c> is its brightest point's; <c>axis</c> (default +X, not along the pole) is the line its bar lies along
/// and its arms start from. Old stars at <c>temperature</c> fall off as exp(−r / <c>scaleLength</c>) (default 0.3), crossed
/// by <c>arms</c> spiral arms (default 0, at most 12) of young ones at <c>armTemperature</c> (K, default 10,000), at
/// <c>pitch</c> degrees to every circle (default 15; its sign is the way they wind), from the ends of a bar <c>bar</c> disc
/// radii long each way (0–1, default 0: none). <c>dust</c> (0–1, default 0) is the depth of the lanes along arms and bar,
/// <c>knots</c> the number of star-forming knots (default 0, at most 5,000) and <c>hii</c> (0–1, default 0) the share of them
/// pink with glowing gas.
/// </summary>
public sealed record GalaxyEntry(string Type, double[]? Centre = null, double[]? Pole = null, double? AxisRatio = null, double? Brightness = null, double? Temperature = null,
    double[]? Axis = null, double? ScaleLength = null, int? Arms = null, double? Pitch = null, double? ArmTemperature = null, double? Bar = null, double? Dust = null, int? Knots = null, double? Hii = null);

public sealed record FrameEntry(
    string Id,
    string? Parent,
    string? Kind,
    double[]? Position,
    double[]? Velocity,
    double[]? Acceleration,
    double[]? Orientation,
    double[]? AngularVelocity,
    string? Model,
    bool Walkable,
    IReadOnlyList<GravityEntry>? Gravity,
    MotionEntry? Motion = null,
    BodyEntry? Body = null,
    OrbitEntry? Orbit = null,
    bool TidallyLocked = false,
    AutopilotEntry? Autopilot = null);

/// <summary>
/// A ship that flies itself between <c>stations</c> by Hohmann transfer (see <see cref="AutopilotMotion"/>), ordered from
/// its pilot's seat. Its parent is the station it starts docked at, its <c>position</c> and <c>orientation</c> its pose
/// docked (the same at every station). Every station is a non-spinning frame on a circular orbit about one body, all in
/// one plane. <c>thrust</c> is its main engine's acceleration (m/s², along its +Y).
/// </summary>
public sealed record AutopilotEntry(IReadOnlyList<DestinationEntry> Stations, double? Thrust = null);

/// <summary>A station an autopilot serves: its <c>frame</c> and the <c>name</c> the pilot sees.</summary>
public sealed record DestinationEntry(string Frame, string Name);

/// <summary>
/// Puts the frame on a Kepler orbit (see <see cref="KeplerMotion"/>) about its parent's origin, through its
/// <c>position</c> with its <c>velocity</c> at time 0 (left out: a circular orbit, clockwise seen from the parent's +Z).
/// <c>gm</c> (m³/s²) is what it orbits; left out, the sum of the parent's gravity sources. A binary star orbiting the
/// barycentre gives its own: G·m_other³ / (m_a + m_b)². Orientation and angular velocity still set its spin.
/// </summary>
public sealed record OrbitEntry(double? Gm = null);

/// <summary>
/// A sphere centred on the frame's origin, for light and shadow: <c>radius</c> (m) and, if it shines, its
/// <c>luminosity</c> (W) and the effective <c>temperature</c> (K) that sets its light's colour (a Sun-like 5,772 K when
/// left out). A body without luminosity only occludes. It has no gravity: give the frame a gravity source for that.
/// <c>name</c> is what the client labels it with (the frame id if left out). <c>colour</c> is its surface's base colour
/// (linear RGB, 0–1, as a glTF material's base colour): give it the colour of the ground in the body's surface models,
/// so the planet seen past a site's edge matches the site. <c>surface</c> is what it looks like from space (a plain
/// sphere when left out) and <c>ring</c> its ring.
/// </summary>
public sealed record BodyEntry(double Radius, double? Luminosity = null, double? Temperature = null, string? Name = null, double[]? Colour = null, SurfaceEntry? Surface = null, RingEntry? Ring = null);

/// <summary>
/// What a body looks like from space, for the client to paint; nothing in the simulation reads it. <c>type</c> and what
/// its three <c>colours</c> (linear RGB, 0–1) are: "banded", a giant's cloud bands (zones, belts, poles and storms);
/// "rocky" (highlands, lowlands, frost and fresh ejecta); "ice", a cracked shell (ice, older ice, stained cracks);
/// "eyeball", a tidally locked world with air (bare rock, the wet substellar ground, the night side's ice); "veiled", a
/// world hidden by cloud or haze (the deck, its bands, the hint of what is under it); "molten" (crust, darker crust,
/// lava). <c>seed</c> picks the pattern; from 0 to 1, <c>detail</c> is its contrast (default 0.5), <c>craters</c> how
/// cratered it is, <c>caps</c> how far polar frost reaches, <c>scar</c> how plain its quarries and mass-driver track are
/// and <c>lights</c> its settlements' lights (default 0). It turns once every <c>day</c> seconds (left out: not at all),
/// the way the planets orbit, about a pole <c>tilt</c> degrees off the system's +Z, or, <c>locked</c>, keeps its local +X
/// toward its parent frame's origin.
/// </summary>
public sealed record SurfaceEntry(string Type, double[][]? Colours = null, int Seed = 1, double Detail = 0.5, double Craters = 0, double Caps = 0, double Scar = 0, double Lights = 0, double? Day = null, bool Locked = false, double Tilt = 0, AtmosphereEntry? Atmosphere = null);

/// <summary>The air at a body's edge: its <c>colour</c> (linear RGB, 0–1) and <c>density</c> (0–1), as it looks from space.</summary>
public sealed record AtmosphereEntry(double[]? Colour = null, double Density = 0.5);

/// <summary>A ring in the body's equator plane, from <c>inner</c> to <c>outer</c> (m, from its centre), with its colour (linear RGB) and greatest <c>opacity</c> (0–1).</summary>
public sealed record RingEntry(double Inner, double Outer, double[]? Colour = null, double Opacity = 0.5);

/// <summary>
/// A scripted flight plan (see <see cref="ProfileMotion"/>), starting from the frame's position, velocity,
/// orientation and angular velocity. With <c>repeat</c> it loops and must end where it started.
/// </summary>
public sealed record MotionEntry(bool Repeat, IReadOnlyList<SegmentEntry> Segments);

/// <summary>
/// One step of a flight plan, vectors in the parent's axes: <c>duration</c> with optional constant
/// <c>acceleration</c> and <c>angularAcceleration</c>, or a <c>turn</c> (rotation vector in radians,
/// from rest to rest, accelerating then decelerating) during which <c>acceleration</c> still applies.
/// </summary>
public sealed record SegmentEntry(double Duration, double[]? Acceleration, double[]? AngularAcceleration, double[]? Turn);

/// <summary>A gravity source on a frame. Type "pointMass" (gm, position) or "mascons" (mascons list).</summary>
public sealed record GravityEntry(string Type, double[]? Position, double Gm, double? InfluenceRadius, IReadOnlyList<GravityEntry>? Mascons);

public sealed record SpawnEntry(string Frame, string Marker);

/// <summary>
/// A fast travel point: <c>id</c> (unique in the system, <c>[a-z0-9-]</c>, at most 48 characters), display
/// <c>name</c>, and a walkable <c>frame</c>, with exactly one of <c>marker</c> (stand on a marker in the frame's
/// model, like the spawn) or <c>position</c> (the body centre, frame coordinates, m). Optional <c>facing</c>
/// (frame axes; default: the marker's forward, else the frame's −Z), levelled against the local up on arrival, or
/// <c>faceToward</c>, a frame whose origin to face at the moment of arrival (for a moving view, such as a body seen
/// from orbit).
/// </summary>
public sealed record TravelPointEntry(string Id, string Name, string Frame, string? Marker = null, double[]? Position = null, double[]? Facing = null, string? FaceToward = null);

/// <summary>Source-generated reading of system files: the browser build is trimmed, where reflection over the records would fail.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(SystemFile))]
internal sealed partial class SystemFileJson : JsonSerializerContext;

/// <summary>A loaded system: the frame tree plus per-frame content references.</summary>
public sealed partial record SystemDefinition(string Name, FrameTree Frames, IReadOnlyDictionary<string, FrameEntry> Entries, SpawnEntry? Spawn)
{
    /// <summary>Sort key for menus (lower first); null sorts after every ordered system.</summary>
    public int? Order { get; init; }

    /// <summary>The background sky, every default filled in; null for a plain field of stars.</summary>
    public SkyEntry? Sky { get; init; }

    /// <summary>Fast travel points, in file order. Markers are checked when a world loads the models.</summary>
    public IReadOnlyList<TravelPointEntry> TravelPoints { get; init; } = [];

    public static SystemDefinition Load(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <param name="source">Names the file in error messages.</param>
    public static SystemDefinition Parse(string json, string source = "system")
    {
        try
        {
            return ParseCore(json);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{source}: {ex.Message}", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{source}: {ex.Message}", ex);
        }
    }

    private static SystemDefinition ParseCore(string json)
    {
        var file = JsonSerializer.Deserialize(json, SystemFileJson.Default.SystemFile) ?? throw new InvalidDataException("Empty system file");
        var entries = new Dictionary<string, FrameEntry>(StringComparer.Ordinal);
        var frames = new Dictionary<string, ReferenceFrame>(StringComparer.Ordinal);
        ReferenceFrame? root = null;

        // Parents may be listed after children; resolve in dependency order.
        var pending = file.Frames.ToList();
        while (pending.Count > 0)
        {
            var ready = pending.FirstOrDefault(f => (f.Parent is null || frames.ContainsKey(f.Parent))
                    && (f.Autopilot?.Stations ?? []).All(d => d.Frame is not null && frames.ContainsKey(d.Frame)))
                ?? throw new InvalidDataException($"Unresolvable parent for frame(s): {string.Join(", ", pending.Select(f => f.Id))}");
            pending.Remove(ready);

            if (!entries.TryAdd(ready.Id, ready))
            {
                throw new InvalidDataException($"Duplicate frame id '{ready.Id}'");
            }

            if (ready.Body is { } body && (!(body.Radius > 0) || double.IsInfinity(body.Radius) || body.Luminosity is < 0 or double.NaN or double.PositiveInfinity
                || body.Temperature is <= 0 or double.NaN or double.PositiveInfinity
                || body.Colour is { } colour && (colour.Length != 3 || colour.Any(c => !(c >= 0 && c <= 1)))))
            {
                throw new InvalidDataException($"Frame '{ready.Id}': a body needs a positive radius, a non-negative luminosity, a positive temperature and a colour of three values from 0 to 1");
            }

            ValidateAppearance(ready);

            var parent = ready.Parent is null ? null : frames[ready.Parent];
            if (parent is null && root is not null)
            {
                throw new InvalidDataException($"Second root frame '{ready.Id}'");
            }

            var frame = new ReferenceFrame(ready.Id, parent, ready.Autopilot is { } autopilot ? Autopilot(ready, autopilot, parent, frames) : Motion(ready, parent), ready.Gravity?.Select(Source).ToList());
            frames[ready.Id] = frame;
            root ??= frame;
        }

        if (root is null)
        {
            throw new InvalidDataException("System has no frames");
        }

        return new SystemDefinition(file.Name, new FrameTree(root), entries, file.Spawn)
        {
            Order = file.Order,
            TravelPoints = ValidateTravelPoints(file.TravelPoints ?? [], entries),
            Sky = file.Sky is { } sky ? ValidateSky(sky) : null,
        };
    }

    private static readonly string[] SurfaceTypes = ["banded", "rocky", "ice", "eyeball", "veiled", "molten"];

    private static void ValidateAppearance(FrameEntry frame)
    {
        static bool Fraction(double v) => v is >= 0 and <= 1;
        static bool Colour(double[]? c) => c is { Length: 3 } && c.All(Fraction);

        if (frame.Body?.Surface is { } s)
        {
            if (!SurfaceTypes.Contains(s.Type))
            {
                throw new InvalidDataException($"Frame '{frame.Id}': unknown surface type '{s.Type}' (expected {string.Join(", ", SurfaceTypes)})");
            }

            if (s.Colours is not { Length: 3 } || !s.Colours.All(Colour) || !new[] { s.Detail, s.Craters, s.Caps, s.Scar, s.Lights }.All(Fraction)
                || s.Seed < 0 || s.Day is not (null or > 0 and < double.PositiveInfinity) || !(Math.Abs(s.Tilt) <= 180) || s.Locked && s.Day is not null
                || s.Atmosphere is { } air && (!Colour(air.Colour) || !Fraction(air.Density)))
            {
                throw new InvalidDataException($"Frame '{frame.Id}': a surface needs three colours of three values from 0 to 1, fractions from 0 to 1, a seed of at least 0, a tilt within ±180 degrees, and a positive day or locked, not both");
            }

            if (s.Locked && frame.Parent is null)
            {
                throw new InvalidDataException($"Frame '{frame.Id}': a locked surface needs a parent to face");
            }
        }

        if (frame.Body?.Ring is { } ring && (!(ring.Inner >= frame.Body.Radius) || !(ring.Outer > ring.Inner) || double.IsInfinity(ring.Outer) || !Colour(ring.Colour) || !Fraction(ring.Opacity)))
        {
            throw new InvalidDataException($"Frame '{frame.Id}': a ring needs an inner radius outside the body, a greater outer one, a colour of three values from 0 to 1 and an opacity from 0 to 1");
        }
    }

    private static SkyEntry ValidateSky(SkyEntry sky)
    {
        var stars = sky.Stars ?? 20000;
        var temperature = sky.StarTemperature ?? [3500, 7500];
        var clustered = sky.Clustered ?? 0.8;
        var saturation = sky.Saturation ?? 1;
        if (stars is < 0 or > 200000)
        {
            throw new InvalidDataException("Sky: stars must be from 0 to 200,000");
        }

        if (temperature.Length != 2 || !(temperature[0] > 0) || !(temperature[1] >= temperature[0]) || double.IsInfinity(temperature[1]))
        {
            throw new InvalidDataException("Sky: starTemperature must be [coolest, hottest], positive kelvin");
        }

        if (!(clustered >= 0 && clustered <= 1))
        {
            throw new InvalidDataException("Sky: clustered must be from 0 to 1");
        }

        if (!(saturation >= 0) || double.IsInfinity(saturation))
        {
            throw new InvalidDataException("Sky: saturation must be finite and at least 0");
        }

        return new SkyEntry(stars, temperature, clustered, (sky.Galaxy ?? []).Select(ValidateGalaxy).ToList(), saturation);
    }

    private static GalaxyEntry ValidateGalaxy(GalaxyEntry g, int index)
    {
        var label = $"Sky: galaxy component {index}";
        if (g.Type is not ("spheroid" or "disc"))
        {
            throw new InvalidDataException($"{label}: unknown type '{g.Type}' (expected \"spheroid\" or \"disc\")");
        }

        var pole = g.Pole ?? [0, 0, 1];
        var axisRatio = g.AxisRatio ?? 1;
        var temperature = g.Temperature ?? 5772;
        if (g.Centre is not { Length: 3 } centre || !centre.All(double.IsFinite))
        {
            throw new InvalidDataException($"{label}: needs a centre of three finite values (core or disc radii)");
        }

        if (pole.Length != 3 || !pole.All(double.IsFinite) || pole.All(c => c == 0))
        {
            throw new InvalidDataException($"{label}: pole must be three finite values, not all zero");
        }

        if (!(axisRatio > 0 && axisRatio <= 1) || g.Brightness is not (>= 0 and < double.PositiveInfinity) || !(temperature > 0) || double.IsInfinity(temperature))
        {
            throw new InvalidDataException($"{label}: needs an axisRatio from 0 (exclusive) to 1, a finite brightness ≥ 0 and a positive temperature");
        }

        return g.Type == "disc"
            ? ValidateDisc(g with { Centre = centre, Pole = pole, AxisRatio = null, Temperature = temperature }, label)
            : new GalaxyEntry(g.Type, centre, pole, axisRatio, g.Brightness, temperature);
    }

    /// <summary>The disc's own values, once those every component has are checked.</summary>
    private static GalaxyEntry ValidateDisc(GalaxyEntry g, string label)
    {
        static Vector3d Unit(double[] v) => new Vector3d(v[0], v[1], v[2]).Normalized();
        static bool Fraction(double? v) => v is >= 0 and <= 1;
        static bool Positive(double? v) => v is > 0 and < double.PositiveInfinity;

        var disc = g with
        {
            Axis = g.Axis ?? [1, 0, 0],
            ScaleLength = g.ScaleLength ?? 0.3,
            Arms = g.Arms ?? 0,
            Pitch = g.Pitch ?? 15,
            ArmTemperature = g.ArmTemperature ?? 10000,
            Bar = g.Bar ?? 0,
            Dust = g.Dust ?? 0,
            Knots = g.Knots ?? 0,
            Hii = g.Hii ?? 0,
        };
        if (disc.Axis.Length != 3 || !disc.Axis.All(double.IsFinite) || disc.Axis.All(c => c == 0) || Vector3d.Cross(Unit(disc.Axis), Unit(disc.Pole!)).Length < 1e-3)
        {
            throw new InvalidDataException($"{label}: axis must be three finite values, not all zero and not along the pole");
        }

        // In its own plane a thin disc is edge-on, and would not be seen at all.
        var pole = Unit(disc.Pole!);
        if (Math.Abs(disc.Centre![0] * pole.X + disc.Centre[1] * pole.Y + disc.Centre[2] * pole.Z) < 0.05)
        {
            throw new InvalidDataException($"{label}: the system must be at least 0.05 disc radii off the disc's plane");
        }

        if (!Positive(disc.ScaleLength) || !Positive(disc.ArmTemperature) || disc.Arms is < 0 or > 12 || disc.Knots is < 0 or > 5000
            || !(Math.Abs(disc.Pitch.Value) is > 0 and < 90) || !Fraction(disc.Bar) || !Fraction(disc.Dust) || !Fraction(disc.Hii))
        {
            throw new InvalidDataException($"{label}: needs a positive scaleLength and armTemperature, 0 to 12 arms, 0 to 5,000 knots, a pitch between 0 and ±90 degrees, and bar, dust and hii from 0 to 1");
        }

        return disc;
    }

    [GeneratedRegex("^[a-z0-9-]{1,48}$")]
    private static partial Regex TravelPointId();

    private static IReadOnlyList<TravelPointEntry> ValidateTravelPoints(IReadOnlyList<TravelPointEntry> points, IReadOnlyDictionary<string, FrameEntry> entries)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var point in points)
        {
            var label = $"Travel point '{point.Id}'";
            if (point.Id is null || !TravelPointId().IsMatch(point.Id))
            {
                throw new InvalidDataException($"{label}: ids are 1 to 48 characters of a-z, 0-9 and '-'");
            }

            if (!ids.Add(point.Id))
            {
                throw new InvalidDataException($"{label}: duplicate id");
            }

            if (string.IsNullOrWhiteSpace(point.Name))
            {
                throw new InvalidDataException($"{label}: needs a name");
            }

            if (point.Frame is null || !entries.TryGetValue(point.Frame, out var frame))
            {
                throw new InvalidDataException($"{label}: no frame '{point.Frame}'");
            }

            if (!frame.Walkable)
            {
                throw new InvalidDataException($"{label}: frame '{point.Frame}' is not walkable");
            }

            if ((point.Marker is null) == (point.Position is null))
            {
                throw new InvalidDataException($"{label}: give exactly one of marker or position");
            }

            if (point.Marker is { Length: 0 })
            {
                throw new InvalidDataException($"{label}: empty marker name");
            }

            if (point.Position is { } position && (position.Length != 3 || !position.All(double.IsFinite)))
            {
                throw new InvalidDataException($"{label}: position must be three finite numbers");
            }

            if (point.Facing is { } facing && (facing.Length != 3 || !facing.All(double.IsFinite) || Vec(facing).Length < 1e-9))
            {
                throw new InvalidDataException($"{label}: facing must be three finite numbers, not all zero");
            }

            if (point.FaceToward is { } toward)
            {
                if (point.Facing is not null)
                {
                    throw new InvalidDataException($"{label}: give facing or faceToward, not both");
                }

                if (!entries.ContainsKey(toward) || toward == point.Frame)
                {
                    throw new InvalidDataException($"{label}: faceToward names no other frame '{toward}'");
                }
            }
        }

        return points;
    }

    private static AutopilotMotion Autopilot(FrameEntry e, AutopilotEntry autopilot, ReferenceFrame? parent, IReadOnlyDictionary<string, ReferenceFrame> frames)
    {
        if (e.Motion is not null || e.Orbit is not null || e.Velocity is not null || e.Acceleration is not null || e.AngularVelocity is not null)
        {
            throw new InvalidDataException($"Frame '{e.Id}': an autopilot sets the motion; give only the docked position and orientation");
        }

        if (parent?.Motion is not KeplerMotion orbit || (autopilot.Stations ?? []).Count < 2 || autopilot.Thrust is <= 0 or double.NaN or double.PositiveInfinity
            || autopilot.Stations!.Any(d => string.IsNullOrWhiteSpace(d.Name)))
        {
            throw new InvalidDataException($"Frame '{e.Id}': an autopilot needs a parent on an orbit, two or more named stations and a positive thrust");
        }

        var orientation = e.Orientation is { Length: 4 } q ? new Quaterniond(q[0], q[1], q[2], q[3]).Normalized() : Quaterniond.Identity;
        var settings = new AutopilotSettings(Vec(e.Position), orientation) { Thrust = autopilot.Thrust ?? 4.9 };
        try
        {
            return new AutopilotMotion(parent, autopilot.Stations.Select(d => frames[d.Frame]).ToList(), orbit.Gm, settings);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"Frame '{e.Id}': {ex.Message}", ex);
        }
    }

    private static FrameMotion Motion(FrameEntry e, ReferenceFrame? parent)
    {
        var orientation = e.Orientation is { Length: 4 } q ? new Quaterniond(q[0], q[1], q[2], q[3]).Normalized() : Quaterniond.Identity;
        var spin = Vec(e.AngularVelocity);
        if (e.TidallyLocked)
        {
            if (e.AngularVelocity is not null)
            {
                throw new InvalidDataException($"Frame '{e.Id}': a tidally locked frame takes its spin from its parent's orbit; give no angular velocity");
            }

            spin = LockedSpin(e, parent);
        }

        if (e.Orbit is { } orbit)
        {
            if (e.Motion is not null || e.Acceleration is not null)
            {
                throw new InvalidDataException($"Frame '{e.Id}': an orbit takes no acceleration or motion plan");
            }

            if (parent is null)
            {
                throw new InvalidDataException($"Frame '{e.Id}': the root frame cannot orbit");
            }

            var gm = orbit.Gm ?? parent.GravitySources.Sum(TotalGm);
            try
            {
                var position = Vec(e.Position);
                var velocity = e.Velocity is null ? KeplerMotion.CircularVelocity(position, gm) : Vec(e.Velocity);
                return new KeplerMotion(position, velocity, gm, orientation, spin);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"Frame '{e.Id}': {ex.Message}", ex);
            }
        }

        if (e.Motion is not { } plan)
        {
            return new UniformMotion(Vec(e.Position), Vec(e.Velocity), Vec(e.Acceleration), orientation, spin);
        }

        if (e.Acceleration is not null)
        {
            throw new InvalidDataException($"Frame '{e.Id}': give either acceleration or a motion plan, not both");
        }

        var segments = new List<MotionSegment>();
        foreach (var step in plan.Segments ?? [])
        {
            if (step.Turn is not null)
            {
                if (step.AngularAcceleration is not null)
                {
                    throw new InvalidDataException($"Frame '{e.Id}': a turn segment sets its own angular acceleration");
                }

                segments.AddRange(MotionSegment.Turn(step.Duration, Vec(step.Turn), Vec(step.Acceleration)));
            }
            else
            {
                segments.Add(new MotionSegment(step.Duration, Vec(step.Acceleration), Vec(step.AngularAcceleration)));
            }
        }

        try
        {
            return new ProfileMotion(Vec(e.Position), Vec(e.Velocity), orientation, Vec(e.AngularVelocity), segments, plan.Repeat);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"Frame '{e.Id}': {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The spin that keeps a frame's face to what its parent orbits: the parent's mean motion, in the parent's axes.
    /// The parent must orbit without spinning (its axes then stay put while it goes round).
    /// </summary>
    private static Vector3d LockedSpin(FrameEntry e, ReferenceFrame? parent)
    {
        if (parent?.Motion is not KeplerMotion orbit || orbit.AngularVelocity != Vector3d.Zero)
        {
            throw new InvalidDataException($"Frame '{e.Id}': a tidally locked frame needs a parent on an orbit that does not spin");
        }

        return orbit.Orientation.InverseRotate(orbit.MeanMotion);
    }

    private static double TotalGm(GravitySource source) => source switch
    {
        PointMass p => p.GravitationalParameter,
        MasconCluster c => c.Mascons.Sum(m => m.GravitationalParameter),
        _ => 0,
    };

    private static GravitySource Source(GravityEntry g) => g.Type switch
    {
        "pointMass" => new PointMass(Vec(g.Position), g.Gm, g.InfluenceRadius),
        "mascons" => new MasconCluster(Vec(g.Position), (g.Mascons ?? []).Select(m => new PointMass(Vec(m.Position), m.Gm)).ToList(), g.InfluenceRadius),
        _ => throw new InvalidDataException($"Unknown gravity source type '{g.Type}'"),
    };

    private static Vector3d Vec(double[]? v) => v switch
    {
        null => Vector3d.Zero,
        { Length: 3 } => new Vector3d(v[0], v[1], v[2]),
        _ => throw new InvalidDataException("Vectors must have three components"),
    };
}
