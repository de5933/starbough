using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Frames;

public class RigidStateConversionTests
{
    private static readonly ReferenceFrame Root = new("system", null);
    private static readonly ReferenceFrame Station = new("station", Root);
    private static readonly ReferenceFrame Ring = new("ring", Station, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, 0.31321)));

    private static readonly ReferenceFrame Ship = new("ship", Station, new ProfileMotion(
        new Vector3d(0, 0, 12.6), Vector3d.Zero, Quaterniond.FromAxisAngle(Vector3d.UnitX, Math.PI / 2), Vector3d.Zero,
        [MotionSegment.Coast(5), .. MotionSegment.Turn(10, new Vector3d(Math.PI, 0, 0), new Vector3d(0, 0, 3))], repeat: false));

    [Fact]
    public void Body_at_rest_on_the_ring_spins_with_it_seen_from_the_station()
    {
        const double t = 4;
        var onDeck = new RigidState(new Vector3d(0, 99, 0), Vector3d.Zero, Quaterniond.Identity, Vector3d.Zero);

        var seen = FrameTree.Convert(onDeck, FrameKinematics.Of(Ring, t), FrameKinematics.Of(Station, t));

        TestMath.Close(new Vector3d(0, 0, 0.31321), seen.AngularVelocity, 1e-15);
        TestMath.Close(Quaterniond.FromAxisAngle(Vector3d.UnitZ, 0.31321 * t).Rotate(Vector3d.UnitX), seen.Orientation.Rotate(Vector3d.UnitX), 1e-12);
        Assert.Equal(99 * 0.31321, seen.Velocity.Length, 12);
    }

    [Fact]
    public void Reparenting_preserves_inertial_position_velocity_orientation_and_spin()
    {
        const double t = 9.3; // mid-flip, mid-burn
        var body = new RigidState(new Vector3d(0.4, -0.2, 6.4), new Vector3d(0.1, 0.05, 0.6),
            Quaterniond.FromAxisAngle(new Vector3d(1, 2, 3), 0.8), new Vector3d(0.3, -0.1, 0.2));
        var ring = FrameKinematics.Of(Ring, t);
        var ship = FrameKinematics.Of(Ship, t);

        var inShip = FrameTree.Convert(body, ring, ship);
        var before = ring.ToRoot(body);
        var after = ship.ToRoot(inShip);

        TestMath.Close(before.Position, after.Position, 1e-12);
        TestMath.Close(before.Velocity, after.Velocity, 1e-12);
        TestMath.Close(before.AngularVelocity, after.AngularVelocity, 1e-12);
        TestMath.Close(before.Orientation.Rotate(Vector3d.UnitX), after.Orientation.Rotate(Vector3d.UnitX), 1e-12);
        TestMath.Close(before.Orientation.Rotate(Vector3d.UnitY), after.Orientation.Rotate(Vector3d.UnitY), 1e-12);

        var back = FrameTree.Convert(inShip, ship, ring);
        TestMath.Close(body.Position, back.Position, 1e-12);
        TestMath.Close(body.Velocity, back.Velocity, 1e-12);
        TestMath.Close(body.AngularVelocity, back.AngularVelocity, 1e-12);
    }

    [Fact]
    public void Rotation_between_frames_maps_axes()
    {
        const double t = 0; // ship docked: its +Y is the station's +Z
        var r = FrameTree.Rotation(FrameKinematics.Of(Ship, t), FrameKinematics.Of(Station, t));
        TestMath.Close(Vector3d.UnitZ, r.Rotate(Vector3d.UnitY), 1e-15);
    }
}
