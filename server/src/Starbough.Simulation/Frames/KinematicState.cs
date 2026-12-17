using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>Position and velocity of a point relative to some frame, in that frame's axes.</summary>
public readonly record struct KinematicState(Vector3d Position, Vector3d Velocity);

/// <summary>
/// Full state of a rigid body relative to some frame, in that frame's axes. <see cref="Orientation"/> maps the
/// body's axes into the frame's; <see cref="AngularVelocity"/> is the body's spin relative to the frame.
/// </summary>
public readonly record struct RigidState(Vector3d Position, Vector3d Velocity, Quaterniond Orientation, Vector3d AngularVelocity)
{
    public KinematicState Point => new(Position, Velocity);
}
