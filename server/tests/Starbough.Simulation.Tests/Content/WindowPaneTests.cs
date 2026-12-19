using System.Numerics;
using SharpGLTF.Schema2;
using Starbough.Simulation.Content;

namespace Starbough.Simulation.Tests.Content;

/// <summary>
/// Windows in the generated models are drawn flat (one quad, see-through glass facing in, an opaque <c>…Outside</c>
/// face out) while their colliders keep the pane's thickness.
/// </summary>
public class WindowPaneTests
{
    [Theory]
    [InlineData("ship.glb")]
    [InlineData("ring.glb")]
    public void Glass_panes_are_flat_and_face_the_inside_with_an_opaque_outside(string file)
    {
        var model = ModelRoot.Load(ContentPaths.Model(file));
        var panes = model.LogicalNodes.Where(n => n.Mesh?.Primitives.Any(p => p.Material?.Name == "Glass") == true && !n.Name.EndsWith("-colonly", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(panes);
        foreach (var node in panes)
        {
            var glass = node.Mesh.Primitives.Single(p => p.Material.Name == "Glass");
            var outside = node.Mesh.Primitives.Single(p => p.Material.Name == "GlassOutside");
            Assert.Equal(AlphaMode.OPAQUE, outside.Material.Alpha);
            Assert.False(glass.Material.DoubleSided);

            var world = node.WorldMatrix;
            var n = Vector3.Normalize(Vector3.TransformNormal(glass.GetVertexAccessor("NORMAL").AsVector3Array()[0], world));
            var out_ = Vector3.Normalize(Vector3.TransformNormal(outside.GetVertexAccessor("NORMAL").AsVector3Array()[0], world));
            Assert.Equal(-1, Vector3.Dot(n, out_), 4);

            var points = node.Mesh.Primitives.SelectMany(p => p.GetVertexAccessor("POSITION").AsVector3Array()).Select(p => Vector3.Transform(p, world)).ToList();
            var centre = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Count;
            Assert.All(points, p => Assert.Equal(0, Vector3.Dot(p - centre, n), 3)); // zero thickness

            // Every glass pane in these models faces the frame's origin side: the hull's axis, the deck's centre line.
            Assert.True(Vector3.Dot(n, centre) < 0, $"{file} {node.Name}: glass faces away from the inside");
        }

        var colliders = ModelLayout.Load(ContentPaths.Model(file)).Colliders;
        foreach (var node in panes.Where(p => p.Name.StartsWith("Window", StringComparison.Ordinal)))
        {
            var box = Assert.Single(colliders, c => c.Name == $"{node.Name}-colonly");
            Assert.True(Math.Min(box.HalfExtents.X, Math.Min(box.HalfExtents.Y, box.HalfExtents.Z)) > 0.01);
        }
    }
}
