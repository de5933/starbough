using System.Numerics;
using SharpGLTF.Schema2;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Content;

/// <summary>An oriented box in a model's (= its frame's) coordinates.</summary>
public readonly record struct OrientedBox(string Name, Vector3d Centre, Quaterniond Orientation, Vector3d HalfExtents)
{
    public bool Contains(Vector3d point)
    {
        var p = Orientation.InverseRotate(point - Centre);
        return Math.Abs(p.X) <= HalfExtents.X && Math.Abs(p.Y) <= HalfExtents.Y && Math.Abs(p.Z) <= HalfExtents.Z;
    }

    public Vector3d AxisX => Orientation.Rotate(Vector3d.UnitX);
    public Vector3d AxisY => Orientation.Rotate(Vector3d.UnitY);
    public Vector3d AxisZ => Orientation.Rotate(Vector3d.UnitZ);
}

/// <summary>A named point with orientation (empty node), e.g. a spawn point. Facing is local −Z.</summary>
public readonly record struct Marker(string Name, Vector3d Position, Quaterniond Orientation)
{
    public Vector3d Forward => Orientation.Rotate(-Vector3d.UnitZ);
    public Vector3d Up => Orientation.Rotate(Vector3d.UnitY);
}

/// <summary>
/// What the simulation needs from a .glb, read by node-name convention (see content/README.md):
/// <c>-col</c> and <c>-colonly</c> nodes become static colliders, <c>-ladder</c> nodes climbable volumes
/// (climb along local +Y), <c>-bounds</c> nodes the volume the frame owns (an entity inside it belongs to
/// the frame), and empty nodes become markers. Meshes are read as oriented boxes from their local bounds
/// and the node's world transform. A model with no bounds is unbounded: it owns all space nothing else claims.
/// </summary>
public sealed record ModelLayout(IReadOnlyList<OrientedBox> Colliders, IReadOnlyList<OrientedBox> Ladders, IReadOnlyList<Marker> Markers, IReadOnlyList<OrientedBox> Bounds)
{
    public const string ColliderSuffix = "-col";
    public const string CollisionOnlySuffix = "-colonly";
    public const string LadderSuffix = "-ladder";
    public const string BoundsSuffix = "-bounds";

    /// <summary>Markers whose names start with this (e.g. <c>Crate.003</c>) place a loose cargo crate.</summary>
    public const string CrateMarkerPrefix = "Crate";

    /// <summary>
    /// Markers whose names start with this (e.g. <c>Seat.Pilot</c>, <c>Seat.003</c>) are seats: the marker sits on the
    /// cushion, local +Y up and −Z the way a seated player faces.
    /// </summary>
    public const string SeatMarkerPrefix = "Seat";

    /// <summary>The pilot's seat (a ship's controls, later): a seat marker whose name starts with this.</summary>
    public const string PilotSeatPrefix = "Seat.Pilot";

    public static readonly ModelLayout Empty = new([], [], [], []);

    public bool IsBounded => Bounds.Count > 0;

    /// <summary>The seats (see <see cref="SeatMarkerPrefix"/>), in the model's order.</summary>
    public IEnumerable<Marker> Seats => Markers.Where(m => m.Name.StartsWith(SeatMarkerPrefix, StringComparison.Ordinal));

    /// <summary>Whether <paramref name="point"/> (model coordinates) is inside the volume this model owns. Unbounded models contain everything.</summary>
    public bool Owns(Vector3d point) => !IsBounded || Bounds.Any(b => b.Contains(point));

    public Marker? FindMarker(string name) =>
        Markers.Where(m => m.Name == name).Select(m => (Marker?)m).FirstOrDefault();

    public static ModelLayout Load(string path) => FromModel(ModelRoot.Load(path));

    public static ModelLayout FromModel(ModelRoot model)
    {
        var colliders = new List<OrientedBox>();
        var ladders = new List<OrientedBox>();
        var bounds = new List<OrientedBox>();
        var markers = new List<Marker>();

        foreach (var node in model.DefaultScene.VisualChildren.SelectMany(Flatten))
        {
            var name = node.Name ?? "";
            var world = node.WorldMatrix;
            if (!Matrix4x4.Decompose(world, out var scale, out var rotation, out var translation))
            {
                throw new InvalidDataException($"Node '{name}' has a non-decomposable transform");
            }

            var orientation = new Quaterniond(rotation.X, rotation.Y, rotation.Z, rotation.W).Normalized();
            if (node.Mesh is null)
            {
                markers.Add(new Marker(name, new Vector3d(translation.X, translation.Y, translation.Z), orientation));
                continue;
            }

            var isCollider = name.EndsWith(ColliderSuffix, StringComparison.Ordinal) || name.EndsWith(CollisionOnlySuffix, StringComparison.Ordinal);
            var isLadder = name.EndsWith(LadderSuffix, StringComparison.Ordinal);
            var isBounds = name.EndsWith(BoundsSuffix, StringComparison.Ordinal);
            if (!isCollider && !isLadder && !isBounds)
            {
                continue;
            }

            var (min, max) = MeshBounds(node.Mesh);
            var localCentre = (min + max) / 2;
            var centre = Vector3.Transform(localCentre, world);
            var half = (max - min) / 2 * scale;
            var box = new OrientedBox(name, new Vector3d(centre.X, centre.Y, centre.Z), orientation, new Vector3d(half.X, half.Y, half.Z));
            (isLadder ? ladders : isBounds ? bounds : colliders).Add(box);
        }

        return new ModelLayout(colliders, ladders, markers, bounds);
    }

    private static IEnumerable<Node> Flatten(Node node) => node.VisualChildren.SelectMany(Flatten).Prepend(node);

    private static (Vector3 Min, Vector3 Max) MeshBounds(Mesh mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var primitive in mesh.Primitives)
        {
            foreach (var p in primitive.GetVertexAccessor("POSITION").AsVector3Array())
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }

        return (min, max);
    }
}
