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
    };

    public static void Write(RingModel model, string path)
    {
        var meshes = new Dictionary<string, MeshBuilder<VertexPositionNormal>>();
        var scene = new SceneBuilder("Ring");

        foreach (var box in model.Boxes)
        {
            if (!meshes.TryGetValue(box.Material, out var mesh))
            {
                mesh = UnitCube(box.Material, Material(box.Material));
                meshes[box.Material] = mesh;
            }

            var node = new NodeBuilder(box.Name) { LocalTransform = new AffineTransform(box.Size, box.Rotation, box.Position) };
            scene.AddRigidMesh(mesh, node);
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

    /// <summary>A cube spanning ±0.5 on each axis; node scale gives the box its size.</summary>
    private static MeshBuilder<VertexPositionNormal> UnitCube(string name, MaterialBuilder material)
    {
        var mesh = new MeshBuilder<VertexPositionNormal>(name);
        var prim = mesh.UsePrimitive(material);
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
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
