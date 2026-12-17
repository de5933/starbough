using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Frames;

/// <summary>Position and velocity of a point relative to some frame, in that frame's axes.</summary>
public readonly record struct KinematicState(Vector3d Position, Vector3d Velocity);
