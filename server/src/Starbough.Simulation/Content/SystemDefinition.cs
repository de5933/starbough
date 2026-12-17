using System.Text.Json;
using System.Text.Json.Serialization;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Content;

/// <summary>JSON shape of a <c>*.system.json</c> file. Units: metres, seconds, kilograms.</summary>
public sealed record SystemFile(string Name, IReadOnlyList<FrameEntry> Frames, SpawnEntry? Spawn);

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
    BodyEntry? Body = null);

/// <summary>
/// A sphere centred on the frame's origin, for light and shadow: <c>radius</c> (m) and, if it shines, its
/// <c>luminosity</c> (W). A body without luminosity only occludes. It has no gravity: give the frame a gravity source for that.
/// </summary>
public sealed record BodyEntry(double Radius, double? Luminosity = null);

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

/// <summary>A loaded system: the frame tree plus per-frame content references.</summary>
public sealed record SystemDefinition(string Name, FrameTree Frames, IReadOnlyDictionary<string, FrameEntry> Entries, SpawnEntry? Spawn)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    public static SystemDefinition Load(string path) => Parse(File.ReadAllText(path));

    public static SystemDefinition Parse(string json)
    {
        var file = JsonSerializer.Deserialize<SystemFile>(json, Options) ?? throw new InvalidDataException("Empty system file");
        var entries = new Dictionary<string, FrameEntry>(StringComparer.Ordinal);
        var frames = new Dictionary<string, ReferenceFrame>(StringComparer.Ordinal);
        ReferenceFrame? root = null;

        // Parents may be listed after children; resolve in dependency order.
        var pending = file.Frames.ToList();
        while (pending.Count > 0)
        {
            var ready = pending.FirstOrDefault(f => f.Parent is null || frames.ContainsKey(f.Parent))
                ?? throw new InvalidDataException($"Unresolvable parent for frame(s): {string.Join(", ", pending.Select(f => f.Id))}");
            pending.Remove(ready);

            if (!entries.TryAdd(ready.Id, ready))
            {
                throw new InvalidDataException($"Duplicate frame id '{ready.Id}'");
            }

            if (ready.Body is { } body && (!(body.Radius > 0) || double.IsInfinity(body.Radius) || body.Luminosity is < 0 or double.NaN or double.PositiveInfinity))
            {
                throw new InvalidDataException($"Frame '{ready.Id}': a body needs a positive radius and a non-negative luminosity");
            }

            var parent = ready.Parent is null ? null : frames[ready.Parent];
            if (parent is null && root is not null)
            {
                throw new InvalidDataException($"Second root frame '{ready.Id}'");
            }

            var frame = new ReferenceFrame(ready.Id, parent, Motion(ready), ready.Gravity?.Select(Source).ToList());
            frames[ready.Id] = frame;
            root ??= frame;
        }

        if (root is null)
        {
            throw new InvalidDataException("System has no frames");
        }

        return new SystemDefinition(file.Name, new FrameTree(root), entries, file.Spawn);
    }

    private static FrameMotion Motion(FrameEntry e)
    {
        var orientation = e.Orientation is { Length: 4 } q ? new Quaterniond(q[0], q[1], q[2], q[3]).Normalized() : Quaterniond.Identity;
        if (e.Motion is not { } plan)
        {
            return new UniformMotion(Vec(e.Position), Vec(e.Velocity), Vec(e.Acceleration), orientation, Vec(e.AngularVelocity));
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
