using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace Starbough.ContentTool;

using SkinnedVertex = VertexBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>;

/// <summary>
/// Writes <see cref="AvatarLayout"/> to .glb: one skinned mesh (each box's vertices bound wholly to its joint), the
/// joints as a node hierarchy under an <c>Armature</c> node, and one animation per clip that keys every joint's
/// rotation and the hips' translation, so blending clips never falls back to the rest pose for some joints.
/// </summary>
public static class AvatarWriter
{
    private static readonly Dictionary<string, Vector4> Colours = new()
    {
        ["Suit"] = new(0.20f, 0.60f, 0.90f, 1),
        ["SuitDark"] = new(0.16f, 0.22f, 0.30f, 1),
        ["Visor"] = new(0.90f, 0.10f, 0.10f, 1), // the client makes it glow
    };

    public static void Write(string path)
    {
        var armature = new NodeBuilder("Armature");
        var joints = new Dictionary<string, NodeBuilder>(StringComparer.Ordinal);
        foreach (var joint in AvatarLayout.Joints)
        {
            var parent = joint.Parent is null ? armature : joints[joint.Parent];
            var node = parent.CreateNode(joint.Name);
            node.LocalTransform = new SharpGLTF.Transforms.AffineTransform(Vector3.One, Quaternion.Identity, joint.Offset);
            joints[joint.Name] = node;
        }

        foreach (var clip in AvatarLayout.Clips)
        {
            for (var i = 0; i <= clip.Samples; i++)
            {
                var t = clip.Duration * i / clip.Samples;
                var pose = clip.Pose(i == clip.Samples ? 0 : t); // the loop closes exactly
                foreach (var joint in AvatarLayout.Joints)
                {
                    joints[joint.Name].UseRotation(clip.Name).SetPoint(t, pose.RotationOf(joint.Name));
                }

                joints["Hips"].UseTranslation(clip.Name).SetPoint(t, pose.Hips);
            }
        }

        var order = AvatarLayout.Joints.Select(j => j.Name).ToList();
        var mesh = new MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>("Avatar");
        var materials = Colours.ToDictionary(c => c.Key, c => Material(c.Key, c.Value));
        foreach (var part in AvatarLayout.Parts)
        {
            AddBox(mesh.UsePrimitive(materials[part.Material]), part.Centre, part.Size, order.IndexOf(part.Joint));
        }

        var scene = new SceneBuilder("Avatar");
        scene.AddSkinnedMesh(mesh, Matrix4x4.Identity, order.Select(n => joints[n]).ToArray());
        var gltf = scene.ToGltf2();
        gltf.Asset.Generator = "Starbough.ContentTool";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        gltf.SaveGLB(path);
    }

    private static MaterialBuilder Material(string name, Vector4 colour) =>
        new MaterialBuilder(name)
            .WithMetallicRoughnessShader()
            .WithChannelParam(KnownChannel.BaseColor, KnownProperty.RGBA, colour)
            .WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.MetallicFactor, 0.1f)
            .WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.RoughnessFactor, 0.7f);

    private static void AddBox(IPrimitiveBuilder primitive, Vector3 centre, Vector3 size, int joint)
    {
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var u = MathF.Abs(n.Y) < 0.9f ? Vector3.Cross(n, Vector3.UnitY) : Vector3.Cross(n, Vector3.UnitX);
            var v = Vector3.Cross(n, u);
            SkinnedVertex V(float a, float b) =>
                new(new VertexPositionNormal(centre + (n * 0.5f + u * a + v * b) * size, n), default(VertexEmpty), new VertexJoints4(joint));
            primitive.AddQuadrangle(V(-0.5f, -0.5f), V(0.5f, -0.5f), V(0.5f, 0.5f), V(-0.5f, 0.5f));
        }
    }
}
