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
    IReadOnlyList<GravityEntry>? Gravity);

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

    private static UniformMotion Motion(FrameEntry e) => new(
        Vec(e.Position), Vec(e.Velocity), Vec(e.Acceleration),
        e.Orientation is { Length: 4 } q ? new Quaterniond(q[0], q[1], q[2], q[3]).Normalized() : Quaterniond.Identity,
        Vec(e.AngularVelocity));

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
