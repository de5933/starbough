using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Transforms;

namespace Starbough.ContentTool;

public static class GlbWriter
{
    private static readonly Dictionary<string, Vector4> Colours = new()
    {
        ["DeckA"] = new(0.50f, 0.53f, 0.56f, 1),
        ["DeckB"] = new(0.36f, 0.39f, 0.43f, 1),
        ["Wall"] = new(0.62f, 0.60f, 0.55f, 1),
        ["Ceiling"] = new(0.55f, 0.75f, 0.95f, 0.25f), // glazed: the stars wheel past overhead
        ["Hub"] = new(0.45f, 0.55f, 0.65f, 1),
        ["Spoke"] = new(0.55f, 0.50f, 0.42f, 1),
        ["Ladder"] = new(0.95f, 0.75f, 0.15f, 1),
        ["Hull"] = new(0.70f, 0.72f, 0.74f, 1),
        ["ShipDeck"] = new(0.32f, 0.36f, 0.40f, 1),
        ["Glass"] = new(0.55f, 0.75f, 0.95f, 0.2f),
        ["Engine"] = new(0.25f, 0.22f, 0.20f, 1),
        ["Cargo"] = new(0.20f, 0.45f, 0.35f, 1),
        ["Ballast"] = new(0.40f, 0.36f, 0.32f, 1), // quarried rock in a shell
        ["Chair"] = new(0.55f, 0.18f, 0.16f, 1),
        ["Console"] = new(0.18f, 0.20f, 0.24f, 1),
        ["Rock"] = new(0.42f, 0.38f, 0.34f, 1), // carbonaceous rubble: dark grey-brown
        ["Raft"] = new(0.58f, 0.56f, 0.50f, 1), // pier rafts and the bridge
        ["Pier"] = new(0.50f, 0.52f, 0.56f, 1),
        ["Gate"] = new(0.30f, 0.34f, 0.42f, 1), // the gate chamber
        ["Regolith"] = new(0.36f, 0.34f, 0.33f, 1), // Ereshkigal's ground: keep its body "colour" in enlil.system.json the same
        ["Concrete"] = new(0.55f, 0.54f, 0.52f, 1), // sintered regolith: ramp, cut walls, cover slabs
        ["HallWall"] = new(0.72f, 0.70f, 0.64f, 1),
        ["HallFloor"] = new(0.38f, 0.42f, 0.46f, 1),
        ["Pad"] = new(0.48f, 0.48f, 0.46f, 1),
        ["Radiator"] = new(0.85f, 0.87f, 0.88f, 1),
        ["Door"] = new(0.62f, 0.52f, 0.28f, 1), // sliding doors and hatches: a worn safety ochre
        // Materials whose names end in "Glow" glow (the client makes them emissive): lamp heads and beacons.
        ["LampGlow"] = new(1.0f, 0.95f, 0.85f, 1),
        ["BeaconGlow"] = new(1.0f, 0.2f, 0.15f, 1),
        ["Bounds"] = new(1, 0, 1, 0.1f), // never drawn: the client hides -bounds nodes
        // Materials whose names end in "Outside" are a pane's outer face: opaque, but the client lets sunlight
        // through them and the sun be seen through them, as through the glass behind.
        ["GlassOutside"] = new(0.16f, 0.21f, 0.27f, 1),
        ["CeilingOutside"] = new(0.16f, 0.21f, 0.27f, 1),
    };

    /// <summary>The suffix of a pane's outer-face material (see <see cref="Pane"/>).</summary>
    public const string OutsideSuffix = "Outside";

    public static void Write(BoxModel model, string sceneName, string path)
    {
        var cubes = new Dictionary<string, MeshBuilder<VertexPositionNormal>>();
        var panes = new Dictionary<(string, int, int), MeshBuilder<VertexPositionNormal>>();
        var scene = new SceneBuilder(sceneName);

        foreach (var box in model.Boxes)
        {
            if (Transparent(box) && Drawn(box))
            {
                AddPane(scene, box, cubes, panes);
                continue;
            }

            scene.AddRigidMesh(Cube(cubes, box.Material), new NodeBuilder(box.Name) { LocalTransform = new AffineTransform(box.Size, box.Rotation, box.Position) });
        }

        foreach (var surface in model.Surfaces)
        {
            scene.AddRigidMesh(Surface(surface), new NodeBuilder(surface.Name));
        }

        foreach (var marker in model.Markers)
        {
            scene.AddNode(new NodeBuilder(marker.Name) { LocalTransform = new AffineTransform(Vector3.One, marker.Rotation, marker.Position) });
        }

        var gltf = scene.ToGltf2();
        gltf.Asset.Generator = "Starbough.ContentTool";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        gltf.SaveGLB(path);
    }

    private static MeshBuilder<VertexPositionNormal> Cube(Dictionary<string, MeshBuilder<VertexPositionNormal>> cubes, string material)
    {
        if (!cubes.TryGetValue(material, out var mesh))
        {
            mesh = UnitCube(material, Material(material));
            cubes[material] = mesh;
        }

        return mesh;
    }

    /// <summary>
    /// A pane (a see-through box, such as a window), drawn flat for speed: one quad in the box's middle plane across
    /// its thinnest axis, see-through on the face toward <see cref="BoxNode.Inside"/> and opaque on the other (the
    /// <c>…Outside</c> material), so from outside a station its windows are drawn as solid. A <c>-col</c> pane keeps
    /// its full thickness as an invisible <c>-colonly</c> box: the server reads colliders from mesh bounds.
    /// </summary>
    private static void AddPane(SceneBuilder scene, BoxNode box, Dictionary<string, MeshBuilder<VertexPositionNormal>> cubes,
        Dictionary<(string, int, int), MeshBuilder<VertexPositionNormal>> panes)
    {
        var axis = box.Size.X <= box.Size.Y && box.Size.X <= box.Size.Z ? 0 : box.Size.Y <= box.Size.Z ? 1 : 2;
        var inside = Vector3.Transform(box.Inside, Quaternion.Inverse(box.Rotation));
        var along = axis switch { 0 => inside.X, 1 => inside.Y, _ => inside.Z };
        if (MathF.Abs(along) < 0.5f * box.Inside.Length())
        {
            throw new InvalidOperationException($"Pane '{box.Name}' needs an Inside along its thinnest axis");
        }

        var sign = along > 0 ? 1 : -1;
        var name = box.Name;
        if (name.EndsWith("-col", StringComparison.Ordinal))
        {
            name = name[..^"-col".Length];
            scene.AddRigidMesh(Cube(cubes, box.Material),
                new NodeBuilder($"{name}-colonly") { LocalTransform = new AffineTransform(box.Size, box.Rotation, box.Position) });
        }

        if (!panes.TryGetValue((box.Material, axis, sign), out var mesh))
        {
            mesh = Pane(box.Material, axis, sign);
            panes[(box.Material, axis, sign)] = mesh;
        }

        var scale = box.Size;
        scale[axis] = 1; // the quad is flat already; a zero scale would not decompose
        scene.AddRigidMesh(mesh, new NodeBuilder(name) { LocalTransform = new AffineTransform(scale, box.Rotation, box.Position) });
    }

    /// <summary>
    /// A unit quad through the origin across local axis <paramref name="axis"/>: its face toward
    /// <paramref name="sign"/> along that axis in <paramref name="material"/>, the other in the opaque outside material.
    /// </summary>
    private static MeshBuilder<VertexPositionNormal> Pane(string material, int axis, int sign)
    {
        var mesh = new MeshBuilder<VertexPositionNormal>($"{material}Pane");
        var n = FaceNormals[2 * axis] * sign;
        AddFace(mesh.UsePrimitive(Material(material)), n, 0);
        AddFace(mesh.UsePrimitive(Material(material + OutsideSuffix)), -n, 0);
        return mesh;
    }

    private static MaterialBuilder Material(string name) =>
        new MaterialBuilder(name)
            .WithAlpha(Colours[name].W < 1 ? AlphaMode.BLEND : AlphaMode.OPAQUE)
            .WithMetallicRoughnessShader()
            .WithChannelParam(KnownChannel.BaseColor, KnownProperty.RGBA, Colours[name])
            .WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.MetallicFactor, 0.1f)
            .WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.RoughnessFactor, 0.8f);

    /// <summary>A surface's triangles, with each vertex's normal the area-weighted mean of its triangles'.</summary>
    private static MeshBuilder<VertexPositionNormal> Surface(SurfaceNode surface)
    {
        var normals = new Vector3[surface.Vertices.Count];
        for (var i = 0; i < surface.Indices.Count; i += 3)
        {
            var (a, b, c) = (surface.Indices[i], surface.Indices[i + 1], surface.Indices[i + 2]);
            var n = Vector3.Cross(surface.Vertices[b] - surface.Vertices[a], surface.Vertices[c] - surface.Vertices[a]);
            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
        }

        var mesh = new MeshBuilder<VertexPositionNormal>(surface.Name);
        var prim = mesh.UsePrimitive(Material(surface.Material));
        VertexPositionNormal V(int i) => new(surface.Vertices[i], Vector3.Normalize(normals[i]));
        for (var i = 0; i < surface.Indices.Count; i += 3)
        {
            prim.AddTriangle(V(surface.Indices[i]), V(surface.Indices[i + 1]), V(surface.Indices[i + 2]));
        }

        return mesh;
    }

    /// <summary>A cube's faces, in <see cref="UnitCube"/>'s order: +X, −X, +Y, −Y, +Z, −Z.</summary>
    private static readonly Vector3[] FaceNormals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

    /// <summary>Nodes the client never draws: their faces neither show nor hide anything.</summary>
    private static bool Drawn(BoxNode box) => !(box.Name.EndsWith("-colonly", StringComparison.Ordinal) || box.Name.EndsWith("-ladder", StringComparison.Ordinal) || box.Name.EndsWith("-bounds", StringComparison.Ordinal));

    private static bool Transparent(BoxNode box) => Colours[box.Material].W < 1;

    /// <summary>A cube spanning ±0.5 on each axis; node scale gives the box its size.</summary>
    private static MeshBuilder<VertexPositionNormal> UnitCube(string name, MaterialBuilder material)
    {
        var mesh = new MeshBuilder<VertexPositionNormal>(name);
        var prim = mesh.UsePrimitive(material);
        foreach (var n in FaceNormals)
        {
            AddFace(prim, n, 0.5f);
        }

        return mesh;
    }

    /// <summary>A unit square facing <paramref name="n"/> (a unit axis), <paramref name="offset"/> along it, wound counter-clockwise seen from <paramref name="n"/>.</summary>
    private static void AddFace(PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexEmpty, VertexEmpty> prim, Vector3 n, float offset)
    {
        var u = MathF.Abs(n.Y) < 0.9f ? Vector3.Cross(n, Vector3.UnitY) : Vector3.Cross(n, Vector3.UnitX);
        var v = Vector3.Cross(n, u);
        var c = n * offset;
        VertexPositionNormal V(Vector3 p) => new(p, n);
        prim.AddQuadrangle(V(c - u * 0.5f - v * 0.5f), V(c + u * 0.5f - v * 0.5f), V(c + u * 0.5f + v * 0.5f), V(c - u * 0.5f + v * 0.5f));
    }
}
