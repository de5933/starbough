using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.Physics;

namespace Starbough.Simulation.Tests.Physics;

/// <summary>Triangle-mesh colliders (<c>-colmesh</c>): one-sided, colliding on the side the content winds counter-clockwise from.</summary>
public class MeshColliderTests
{
    private const double Dt = 1.0 / 60;

    /// <summary>Earth-like gravity (−Y) near the origin: a point mass 1,000 km below.</summary>
    private static GravityField Downward()
    {
        var root = new ReferenceFrame("system", null, gravitySources: [new PointMass(new Vector3d(0, -1e6, 0), 9.81e12)]);
        return GravityField.For(new FrameTree(root), root, 0);
    }

    /// <summary>A 20 m square of ground at y = 0, wound counter-clockwise seen from above (+Y), or from below.</summary>
    private static ColliderMesh Ground(bool fromAbove)
    {
        Vector3d[] corners = [new(-10, 0, -10), new(-10, 0, 10), new(10, 0, 10), new(10, 0, -10)];
        int[] up = [0, 1, 2, 0, 2, 3];
        int[] down = [0, 2, 1, 0, 3, 2];
        return new ColliderMesh("Ground-colmesh", corners, fromAbove ? up : down);
    }

    [Fact]
    public void A_ball_dropped_on_ground_wound_toward_it_comes_to_rest_on_top()
    {
        using var space = new FramePhysicsSpace([], [Ground(fromAbove: true)]) { Gravity = Downward() };
        var ball = space.AddSphere(new Vector3d(0, 2, 0), Vector3d.Zero, 0.25, 1);
        for (var i = 0; i < 240; i++)
        {
            space.Step(Dt);
        }

        var (p, v, _) = space.GetState(ball);
        Assert.InRange(p.Y, 0.24, 0.27);
        Assert.True(v.Length < 0.05, $"ball should be at rest, speed {v.Length}");
    }

    [Fact]
    public void Ground_wound_the_other_way_lets_a_ball_through()
    {
        using var space = new FramePhysicsSpace([], [Ground(fromAbove: false)]) { Gravity = Downward() };
        var ball = space.AddSphere(new Vector3d(0, 2, 0), Vector3d.Zero, 0.25, 1);
        for (var i = 0; i < 120; i++)
        {
            space.Step(Dt);
        }

        Assert.True(space.GetState(ball).Position.Y < -1);
    }

    [Fact]
    public void A_ray_cast_down_finds_mesh_ground()
    {
        using var space = new FramePhysicsSpace([], [Ground(fromAbove: true)]);
        var hit = space.RayCast(new Vector3d(1, 5, 1), new Vector3d(0, -1, 0), 10);
        Assert.NotNull(hit);
        Assert.Equal(5, hit.Value.Distance, 3);
        Assert.True(Math.Abs(hit.Value.Normal.Y) > 0.999);
    }
}
