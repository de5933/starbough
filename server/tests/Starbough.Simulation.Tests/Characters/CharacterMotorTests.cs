using Starbough.Simulation.Characters;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Characters;

public class CharacterMotorTests
{
    private static readonly CharacterSettings Settings = new();

    [Fact]
    public void LadderUp_points_away_from_gravity_along_the_ladder()
    {
        var axis = new Vector3d(0, -1, 0);
        // Gravity toward +y (down the ladder's axis reversed): up is −y, the axis's own way.
        Assert.Equal(axis, CharacterMotor.LadderUp(axis, new Vector3d(0.3, 2, 0), 0.05, () => throw new InvalidOperationException("no coin needed")));
        Assert.Equal(-axis, CharacterMotor.LadderUp(axis, new Vector3d(0, -2, 0), 0.05, () => throw new InvalidOperationException("no coin needed")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LadderUp_without_gravity_along_the_ladder_tosses_a_coin(bool heads)
    {
        var axis = Vector3d.UnitY;
        var expected = heads ? axis : -axis;
        Assert.Equal(expected, CharacterMotor.LadderUp(axis, Vector3d.Zero, 0.05, () => heads));
        Assert.Equal(expected, CharacterMotor.LadderUp(axis, new Vector3d(5, 0.01, 0), 0.05, () => heads)); // across it
    }

    [Fact]
    public void SteerUp_turns_by_at_most_the_given_angle()
    {
        var up = CharacterMotor.SteerUp(Vector3d.UnitY, Vector3d.UnitX, 0.1);
        Assert.Equal(0.1, Math.Acos(Vector3d.Dot(up, Vector3d.UnitY)), 9);
        Assert.Equal(1, up.Length, 12);
        Assert.Equal(Vector3d.UnitX, CharacterMotor.SteerUp(new Vector3d(0.999, 0.04, 0).Normalized(), Vector3d.UnitX, 0.1));
    }

    [Fact]
    public void Wish_direction_ignores_looking_up_or_down()
    {
        var wish = CharacterMotor.WishDirection(new Vector3d(0, 0.9, -0.3), Vector3d.UnitY, 1, 0);
        TestMath.Close(-Vector3d.UnitZ, wish, 1e-12);
        var strafe = CharacterMotor.WishDirection(-Vector3d.UnitZ, Vector3d.UnitY, 0, 1);
        TestMath.Close(Vector3d.UnitX, strafe, 1e-12);
    }

    [Fact]
    public void Walking_keeps_vertical_velocity_and_accelerates_horizontally_at_a_bounded_rate()
    {
        var v = CharacterMotor.Walk(new Vector3d(0, -2, 0), Vector3d.UnitY, Vector3d.UnitX, grounded: true, dt: 0.01, Settings);
        TestMath.Close(new Vector3d(Settings.GroundAcceleration * 0.01, -2, 0), v, 1e-12);
    }

    [Fact]
    public void Airborne_without_input_is_ballistic()
    {
        var v0 = new Vector3d(1.3, 2, -0.4);
        Assert.Equal(v0, CharacterMotor.Walk(v0, Vector3d.UnitY, Vector3d.Zero, grounded: false, dt: 0.01, Settings));
    }

    [Fact]
    public void Actions_survive_merging_until_consumed()
    {
        var a = CharacterInput.None with { Jump = true };
        var merged = a.MergeNewer(CharacterInput.None with { Forward = 1 });
        Assert.True(merged.Jump);
        Assert.Equal(1, merged.Forward);
        Assert.False(merged.WithoutActions().Jump);
    }

    [Fact]
    public void Rcs_thrust_is_clamped_and_only_steers_sideways_when_floating()
    {
        var input = CharacterInput.None with { Forward = 1, Up = 1, Thrust = 1000 };
        var view = -Vector3d.UnitZ;
        var walking = CharacterMotor.Rcs(input, view, Vector3d.UnitY, floating: false, Settings);
        TestMath.Close(Vector3d.UnitY * Settings.MaxThrust, walking, 1e-12);

        var floating = CharacterMotor.Rcs(input with { Thrust = 2 }, view, Vector3d.UnitY, floating: true, Settings);
        TestMath.Close(new Vector3d(0, 1, -1).Normalized() * 2, floating, 1e-12);
    }
}
