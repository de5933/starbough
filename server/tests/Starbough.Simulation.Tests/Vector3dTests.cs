using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests;

public class Vector3dTests
{
    [Fact]
    public void Cross_of_unit_axes_follows_right_hand_rule()
    {
        Assert.Equal(Vector3d.UnitZ, Vector3d.Cross(Vector3d.UnitX, Vector3d.UnitY));
        Assert.Equal(Vector3d.UnitX, Vector3d.Cross(Vector3d.UnitY, Vector3d.UnitZ));
        Assert.Equal(Vector3d.UnitY, Vector3d.Cross(Vector3d.UnitZ, Vector3d.UnitX));
    }

    [Fact]
    public void Normalized_has_unit_length()
    {
        var v = new Vector3d(3, 4, 12).Normalized();
        Assert.Equal(1.0, v.Length, 12);
    }

    [Fact]
    public void Normalized_zero_is_zero()
    {
        Assert.Equal(Vector3d.Zero, Vector3d.Zero.Normalized());
    }

    [Fact]
    public void Dot_of_perpendicular_vectors_is_zero()
    {
        Assert.Equal(0.0, Vector3d.Dot(new Vector3d(1, 2, 0), new Vector3d(-2, 1, 5)));
    }
}
