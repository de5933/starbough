using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests;

internal static class TestMath
{
    public static void Close(Vector3d expected, Vector3d actual, double tolerance)
    {
        var error = (expected - actual).Length;
        Assert.True(error <= tolerance, $"expected {expected}, got {actual} (error {error:G3} > {tolerance:G3})");
    }
}
