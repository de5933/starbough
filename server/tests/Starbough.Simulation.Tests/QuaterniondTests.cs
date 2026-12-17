using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests;

public class QuaterniondTests
{
    [Fact]
    public void Quarter_turn_about_z_maps_x_to_y()
    {
        var q = Quaterniond.FromAxisAngle(Vector3d.UnitZ, Math.PI / 2);
        TestMath.Close(Vector3d.UnitY, q.Rotate(Vector3d.UnitX), 1e-15);
        TestMath.Close(Vector3d.UnitX, q.InverseRotate(Vector3d.UnitY), 1e-15);
    }

    [Fact]
    public void Product_applies_right_operand_first()
    {
        var a = Quaterniond.FromAxisAngle(Vector3d.UnitZ, Math.PI / 2);
        var b = Quaterniond.FromAxisAngle(Vector3d.UnitX, Math.PI / 2);
        var v = new Vector3d(0.3, -1.2, 2.5);
        TestMath.Close(a.Rotate(b.Rotate(v)), (a * b).Rotate(v), 1e-14);
    }

    [Theory]
    [InlineData(1, 0, 0, 0, 1, 0)]
    [InlineData(0, 0, 1, 0, 0, -1)]
    [InlineData(0.2, -0.7, 0.3, -0.5, 0.1, 0.9)]
    public void FromTo_takes_one_direction_onto_another(double ax, double ay, double az, double bx, double by, double bz)
    {
        var a = new Vector3d(ax, ay, az).Normalized();
        var b = new Vector3d(bx, by, bz).Normalized();
        TestMath.Close(b, Quaterniond.FromTo(a, b).Rotate(a), 1e-12);
    }
}
