using System.Numerics;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;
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
/// A static triangle-mesh collider in a model's (= its frame's) coordinates: <see cref="Indices"/> in threes, each
/// triangle wound counter-clockwise seen from the side it collides on (outside, for a closed rock).
/// </summary>
public sealed record ColliderMesh(string Name, IReadOnlyList<Vector3d> Vertices, IReadOnlyList<int> Indices)
{
    public int TriangleCount => Indices.Count / 3;

    public (Vector3d A, Vector3d B, Vector3d C) Triangle(int i) => (Vertices[Indices[3 * i]], Vertices[Indices[3 * i + 1]], Vertices[Indices[3 * i + 2]]);
}

/// <summary>
/// What the simulation needs from a .glb, read by node-name convention (see content/README.md):
/// <c>-col</c> and <c>-colonly</c> nodes become static colliders, <c>-colmesh</c> nodes static triangle-mesh
/// colliders (irregular surfaces such as rock), <c>-ladder</c> nodes climbable volumes (climb along local +Y),
/// <c>-bounds</c> nodes the volume the frame owns (an entity inside it belongs to the frame), <c>-door</c> nodes sliding
/// doors (drawn, and solid where they are: see <see cref="Doors"/>), and empty nodes become markers. Apart from <c>-colmesh</c>, meshes are read as oriented boxes from their local bounds and the
/// node's world transform. A model with no bounds is unbounded: it owns all space nothing else claims.
/// </summary>
public sealed record ModelLayout(IReadOnlyList<OrientedBox> Colliders, IReadOnlyList<OrientedBox> Ladders, IReadOnlyList<Marker> Markers, IReadOnlyList<OrientedBox> Bounds)
{
    /// <summary>Triangle-mesh colliders (<c>-colmesh</c> nodes).</summary>
    public IReadOnlyList<ColliderMesh> MeshColliders { get; init; } = [];

    /// <summary>
    /// Sliding doors (<c>-door</c> nodes), closed, named without the suffix. A door opens by sliding along its local +X
    /// by its own width (its X extent); doors named <c>Airlock.&lt;name&gt;.…</c> are one airlock's (see <c>World.Door</c>).
    /// </summary>
    public IReadOnlyList<OrientedBox> Doors { get; init; } = [];

    public const string ColliderSuffix = "-col";
    public const string CollisionOnlySuffix = "-colonly";
    public const string LadderSuffix = "-ladder";
    public const string BoundsSuffix = "-bounds";
    public const string MeshColliderSuffix = "-colmesh";
    public const string DoorSuffix = "-door";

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

    /// <summary>
    /// Reads a <c>.glb</c> file's bytes, for hosts with no file system (the browser). Unvalidated, which is far quicker:
    /// it is for this repository's content, which the tests and the server load through <see cref="Load"/>.
    /// </summary>
    public static ModelLayout Parse(byte[] glb) => FromModel(ModelRoot.ParseGLB(glb, new ReadSettings { Validation = ValidationMode.Skip }));

    public static ModelLayout FromModel(ModelRoot model)
    {
        var colliders = new List<OrientedBox>();
        var ladders = new List<OrientedBox>();
        var bounds = new List<OrientedBox>();
        var markers = new List<Marker>();
        var meshes = new List<ColliderMesh>();
        var doors = new List<OrientedBox>();

        foreach (var (node, world) in model.DefaultScene.VisualChildren.SelectMany(n => Flatten(n, Matrix4x4.Identity)))
        {
            var name = node.Name ?? "";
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

            if (name.EndsWith(MeshColliderSuffix, StringComparison.Ordinal))
            {
                meshes.Add(ReadMesh(name, node.Mesh, world));
                continue;
            }

            var isCollider = name.EndsWith(ColliderSuffix, StringComparison.Ordinal) || name.EndsWith(CollisionOnlySuffix, StringComparison.Ordinal);
            var isLadder = name.EndsWith(LadderSuffix, StringComparison.Ordinal);
            var isBounds = name.EndsWith(BoundsSuffix, StringComparison.Ordinal);
            var isDoor = name.EndsWith(DoorSuffix, StringComparison.Ordinal);
            if (!isCollider && !isLadder && !isBounds && !isDoor)
            {
                continue;
            }

            var (min, max) = MeshBounds(node.Mesh);
            var localCentre = (min + max) / 2;
            var centre = Vector3.Transform(localCentre, world);
            var half = (max - min) / 2 * scale;
            var box = new OrientedBox(isDoor ? name[..^DoorSuffix.Length] : name, new Vector3d(centre.X, centre.Y, centre.Z), orientation, new Vector3d(half.X, half.Y, half.Z));
            (isDoor ? doors : isLadder ? ladders : isBounds ? bounds : colliders).Add(box);
        }

        return new ModelLayout(colliders, ladders, markers, bounds) { MeshColliders = meshes, Doors = doors };
    }

    /// <summary>Every triangle of every primitive of <paramref name="mesh"/>, transformed by <paramref name="world"/>.</summary>
    private static ColliderMesh ReadMesh(string name, Mesh mesh, Matrix4x4 world)
    {
        var vertices = new List<Vector3d>();
        var indices = new List<int>();
        foreach (var primitive in mesh.Primitives)
        {
            var offset = vertices.Count;
            foreach (var p in primitive.GetVertexAccessor("POSITION").AsVector3Array())
            {
                var w = Vector3.Transform(p, world);
                vertices.Add(new Vector3d(w.X, w.Y, w.Z));
            }

            foreach (var (a, b, c) in primitive.GetTriangleIndices())
            {
                indices.Add(offset + a);
                indices.Add(offset + b);
                indices.Add(offset + c);
            }
        }

        return new ColliderMesh(name, vertices, indices);
    }

    /// <summary>
    /// The node and everything under it, with their world transforms. (<c>Node.WorldMatrix</c> would search every node for
    /// the parent, each time: half a minute in the browser for a model of 16,000 nodes.)
    /// </summary>
    private static IEnumerable<(Node Node, Matrix4x4 World)> Flatten(Node node, Matrix4x4 parent)
    {
        var world = node.LocalMatrix * parent;
        return node.VisualChildren.SelectMany(n => Flatten(n, world)).Prepend((node, world));
    }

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
