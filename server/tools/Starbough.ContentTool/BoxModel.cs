using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>A box node: unit cube scaled to <see cref="Size"/>. Name suffixes follow content/README.md.</summary>
public sealed record BoxNode(string Name, string Material, Vector3 Position, Quaternion Rotation, Vector3 Size)
{
    /// <summary>
    /// For a pane (a box of see-through material, such as a window): the model-space direction of the side it is seen
    /// through from, along its thinnest axis. <see cref="GlbWriter"/> draws a pane flat, see-through from this side
    /// and opaque from the other. Unused for opaque boxes.
    /// </summary>
    public Vector3 Inside { get; init; }
}

/// <summary>An empty node (spawn points and other markers).</summary>
public sealed record MarkerNode(string Name, Vector3 Position, Quaternion Rotation);

/// <summary>
/// A triangle mesh in model coordinates (an irregular surface such as rock): <see cref="Indices"/> in threes, wound
/// counter-clockwise seen from outside. Written with smooth normals.
/// </summary>
public sealed record SurfaceNode(string Name, string Material, IReadOnlyList<Vector3> Vertices, IReadOnlyList<int> Indices);

/// <summary>A placeholder model built from boxes and markers, written to .glb by <see cref="GlbWriter"/>.</summary>
public sealed record BoxModel(IReadOnlyList<BoxNode> Boxes, IReadOnlyList<MarkerNode> Markers)
{
    /// <summary>Triangle meshes, besides the boxes.</summary>
    public IReadOnlyList<SurfaceNode> Surfaces { get; init; } = [];

    /// <summary>Rotation whose local X, Y, Z axes map to the given orthonormal right-handed vectors.</summary>
    public static Quaternion Basis(Vector3 x, Vector3 y, Vector3 z) =>
        Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1)));
}
