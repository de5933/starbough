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
        ["Regolith"] = new(0.36f, 0.34f, 0.33f, 1), // Ereshkigal's ground
        ["Concrete"] = new(0.55f, 0.54f, 0.52f, 1), // sintered regolith: ramp, cut walls, cover slabs
        ["HallWall"] = new(0.72f, 0.70f, 0.64f, 1),
        ["HallFloor"] = new(0.38f, 0.42f, 0.46f, 1),
        ["Pad"] = new(0.48f, 0.48f, 0.46f, 1),
        ["Radiator"] = new(0.85f, 0.87f, 0.88f, 1),
        // Materials whose names end in "Glow" glow (the client makes them emissive): lamp heads and beacons.
        ["LampGlow"] = new(1.0f, 0.95f, 0.85f, 1),
        ["BeaconGlow"] = new(1.0f, 0.2f, 0.15f, 1),
        ["Bounds"] = new(1, 0, 1, 0.1f), // never drawn: the client hides -bounds nodes
    };

    public static void Write(BoxModel model, string sceneName, string path)
    {
        var meshes = new Dictionary<(string, int), MeshBuilder<VertexPositionNormal>>();
        var scene = new SceneBuilder(sceneName);
        var hidden = HiddenFaces(model.Boxes);

        for (var b = 0; b < model.Boxes.Count; b++)
        {
            var box = model.Boxes[b];
            var key = (box.Material, hidden[b]);
            if (!meshes.TryGetValue(key, out var mesh))
            {
                mesh = UnitCube(box.Material, Material(box.Material), hidden[b]);
                meshes[key] = mesh;
            }

            var node = new NodeBuilder(box.Name) { LocalTransform = new AffineTransform(box.Size, box.Rotation, box.Position) };
            scene.AddRigidMesh(mesh, node);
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

    private static MaterialBuilder Material(string name) =>
        new MaterialBuilder(name)
            .WithAlpha(Colours[name].W < 1 ? AlphaMode.BLEND : AlphaMode.OPAQUE)
            .WithDoubleSide(Colours[name].W < 1)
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

    /// <summary>
    /// For each box, a bit mask (bit i: face i in <see cref="FaceNormals"/> order) of the faces to leave out: the faces
    /// of transparent boxes (glass) that lie in the same plane as another drawn box's face and overlap it, which would
    /// otherwise flicker against it (z-fighting). A glass pane's edges against its window frame, two panes' shared
    /// edge. A box keeps at least one pair of opposite faces, so its mesh still spans the whole box (the server reads
    /// colliders from mesh bounds).
    /// </summary>
    public static int[] HiddenFaces(IReadOnlyList<BoxNode> boxes)
    {
        var faces = boxes.Select(Faces).ToArray();
        var masks = new int[boxes.Count];
        for (var a = 0; a < boxes.Count; a++)
        {
            if (!Transparent(boxes[a]) || !Drawn(boxes[a])) continue;
            for (var i = 0; i < 6; i++)
            {
                for (var b = 0; b < boxes.Count; b++)
                {
                    if (b == a || !Drawn(boxes[b])) continue;
                    if (faces[b].Any(f => Overlap(faces[a][i], f)))
                    {
                        masks[a] |= 1 << i;
                        break;
                    }
                }
            }

            var keepsAPair = Enumerable.Range(0, 3).Any(axis => (masks[a] & (3 << (2 * axis))) == 0);
            if (!keepsAPair) masks[a] = 0;
        }

        return masks;
    }

    private readonly record struct Face(Vector3 Centre, Vector3 Normal, Vector3 U, Vector3 V);

    /// <summary>A box's six faces in model coordinates: centre, outward normal, and half-extent vectors across it.</summary>
    private static Face[] Faces(BoxNode box)
    {
        Vector3 Axis(Vector3 unit) => Vector3.Transform(unit, box.Rotation);
        var half = box.Size / 2;
        var x = Axis(Vector3.UnitX) * half.X;
        var y = Axis(Vector3.UnitY) * half.Y;
        var z = Axis(Vector3.UnitZ) * half.Z;
        return
        [
            new(box.Position + x, Vector3.Normalize(x), y, z), new(box.Position - x, -Vector3.Normalize(x), y, z),
            new(box.Position + y, Vector3.Normalize(y), x, z), new(box.Position - y, -Vector3.Normalize(y), x, z),
            new(box.Position + z, Vector3.Normalize(z), x, y), new(box.Position - z, -Vector3.Normalize(z), x, y),
        ];
    }

    /// <summary>Whether two faces lie in one plane (either way round) and share some area, not just an edge.</summary>
    private static bool Overlap(Face a, Face b)
    {
        if (MathF.Abs(Vector3.Dot(a.Normal, b.Normal)) < 0.99999f) return false;
        var gap = b.Centre - a.Centre;
        if (MathF.Abs(Vector3.Dot(gap, a.Normal)) > 2e-3f) return false;
        // Separating axes: the rectangles' edge directions.
        foreach (var axis in new[] { a.U, a.V, b.U, b.V })
        {
            var w = Vector3.Normalize(axis);
            var reach = MathF.Abs(Vector3.Dot(a.U, w)) + MathF.Abs(Vector3.Dot(a.V, w)) + MathF.Abs(Vector3.Dot(b.U, w)) + MathF.Abs(Vector3.Dot(b.V, w));
            if (MathF.Abs(Vector3.Dot(gap, w)) >= reach - 1e-3f) return false;
        }

        return true;
    }

    /// <summary>A cube spanning ±0.5 on each axis, less the faces in <paramref name="hidden"/>; node scale gives the box its size.</summary>
    private static MeshBuilder<VertexPositionNormal> UnitCube(string name, MaterialBuilder material, int hidden = 0)
    {
        var mesh = new MeshBuilder<VertexPositionNormal>(name);
        var prim = mesh.UsePrimitive(material);
        for (var f = 0; f < FaceNormals.Length; f++)
        {
            if ((hidden & (1 << f)) != 0) continue;
            var n = FaceNormals[f];
            var u = MathF.Abs(n.Y) < 0.9f ? Vector3.Cross(n, Vector3.UnitY) : Vector3.Cross(n, Vector3.UnitX);
            var v = Vector3.Cross(n, u);
            var c = n * 0.5f;
            VertexPositionNormal V(Vector3 p) => new(p, n);
            var a = V(c - u * 0.5f - v * 0.5f);
            var b = V(c + u * 0.5f - v * 0.5f);
            var d = V(c + u * 0.5f + v * 0.5f);
            var e = V(c - u * 0.5f + v * 0.5f);
            prim.AddQuadrangle(a, b, d, e);
        }

        return mesh;
    }
}
