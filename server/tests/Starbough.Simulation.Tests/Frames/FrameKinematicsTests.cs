using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Frames;

public class FrameKinematicsTests
{
    private static readonly ReferenceFrame Root = new("system", null);

    [Fact]
    public void Point_at_rest_on_spinning_frame_moves_at_omega_cross_r_inertially()
    {
        const double omega = 0.3;
        var ring = new ReferenceFrame("ring", Root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, omega)));
        var t = 2.0;

        var inertial = FrameTree.Convert(new KinematicState(new Vector3d(100, 0, 0), Vector3d.Zero), ring, Root, t);

        var angle = omega * t;
        TestMath.Close(new Vector3d(100 * Math.Cos(angle), 100 * Math.Sin(angle), 0), inertial.Position, 1e-12);
        TestMath.Close(new Vector3d(-100 * omega * Math.Sin(angle), 100 * omega * Math.Cos(angle), 0), inertial.Velocity, 1e-12);
    }

    [Fact]
    public void Convert_round_trips_between_nested_moving_frames()
    {
        var station = new ReferenceFrame("station", Root,
            new UniformMotion(new Vector3d(1e7, -3e6, 2e5), new Vector3d(120, 40, -7), new Vector3d(0.1, 0, 0.02),
                Quaterniond.FromAxisAngle(new Vector3d(1, 2, 3), 0.7), new Vector3d(0, 0.001, 0)));
        var ring = new ReferenceFrame("ring", station, UniformMotion.Spinning(new Vector3d(5, 0, 0), new Vector3d(0, 0, 0.31)));
        var ship = new ReferenceFrame("ship", Root, new UniformMotion(new Vector3d(1e7, -3e6, 2.1e5), Vector3d.Zero, new Vector3d(0, 9.81, 0), Quaterniond.Identity, Vector3d.Zero));
        var s = new KinematicState(new Vector3d(97.5, 3.2, -1.1), new Vector3d(1.5, -0.4, 0.2));

        var back = FrameTree.Convert(FrameTree.Convert(s, ring, ship, 12.5), ship, ring, 12.5);

        TestMath.Close(s.Position, back.Position, 1e-6);
        TestMath.Close(s.Velocity, back.Velocity, 1e-9);
    }

    [Fact]
    public void Coaxial_nested_spins_add()
    {
        var outer = new ReferenceFrame("outer", Root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, 0.2)));
        var inner = new ReferenceFrame("inner", outer, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, 0.1)));

        var k = FrameKinematics.Of(inner, 3.0);

        TestMath.Close(new Vector3d(0, 0, 0.3), k.AngularVelocity, 1e-15);
        TestMath.Close(Vector3d.Zero, k.AngularAcceleration, 1e-15);
        TestMath.Close(new Vector3d(0, 0, 0.9), Rotation(k.Orientation), 1e-12);
    }

    [Fact]
    public void Origin_offset_on_spinning_parent_has_centripetal_acceleration()
    {
        const double omega = 0.5;
        var parent = new ReferenceFrame("p", Root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, omega)));
        var child = new ReferenceFrame("c", parent, UniformMotion.Fixed(new Vector3d(10, 0, 0)));

        var k = FrameKinematics.Of(child, 0);

        TestMath.Close(new Vector3d(-omega * omega * 10, 0, 0), k.Acceleration, 1e-12);
        TestMath.Close(new Vector3d(0, omega * 10, 0), k.Velocity, 1e-12);
    }

    [Fact]
    public void Tilted_spin_on_spinning_parent_has_gyroscopic_angular_acceleration()
    {
        // Child spins about x while the parent spins about z: Ω̇ = Ωp × ω.
        var parent = new ReferenceFrame("p", Root, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0, 0, 0.4)));
        var child = new ReferenceFrame("c", parent, UniformMotion.Spinning(Vector3d.Zero, new Vector3d(0.7, 0, 0)));

        var k = FrameKinematics.Of(child, 0);

        TestMath.Close(new Vector3d(0, 0.28, 0), k.AngularAcceleration, 1e-12);
    }

    private static Vector3d Rotation(Quaterniond q)
    {
        var angle = 2 * Math.Acos(Math.Clamp(q.W, -1, 1));
        var s = Math.Sqrt(1 - q.W * q.W);
        return s < 1e-12 ? Vector3d.Zero : new Vector3d(q.X, q.Y, q.Z) / s * angle;
    }
}
