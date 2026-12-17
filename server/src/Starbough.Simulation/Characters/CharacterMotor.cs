using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Characters;

/// <summary>Player intent for one tick. Axes are in [-1, 1]; <see cref="View"/> is the look direction in the player's frame.</summary>
public readonly record struct CharacterInput(
    double Forward,
    double Right,
    double Up,
    bool Jump,
    bool Interact,
    bool Drop,
    Vector3d View)
{
    public static readonly CharacterInput None = new(0, 0, 0, false, false, false, Vector3d.Zero);

    /// <summary>Keeps the newest axes and view, but never loses a one-shot action that has not been consumed yet.</summary>
    public CharacterInput MergeNewer(CharacterInput newer) => newer with
    {
        Jump = Jump || newer.Jump,
        Interact = Interact || newer.Interact,
        Drop = Drop || newer.Drop,
    };

    public CharacterInput WithoutActions() => this with { Jump = false, Interact = false, Drop = false };
}

public enum CharacterMode
{
    /// <summary>Standing, walking, jumping or falling under the local gravity.</summary>
    Walking,

    /// <summary>Holding a ladder: moves along it, gravity held by the ladder.</summary>
    Climbing,

    /// <summary>Gravity too weak to walk: drift, with a small suit thruster.</summary>
    Floating,
}

public sealed record CharacterSettings
{
    public double Radius { get; init; } = 0.3;
    public double Height { get; init; } = 1.8;
    public double EyeHeight { get; init; } = 1.65;
    public double Mass { get; init; } = 80;
    public double WalkSpeed { get; init; } = 4;
    public double GroundAcceleration { get; init; } = 30;
    public double AirAcceleration { get; init; } = 3;
    public double JumpSpeed { get; init; } = 3.2;
    public double ClimbSpeed { get; init; } = 2;
    public double FloatThrust { get; init; } = 1.5;
    public double FloatThreshold { get; init; } = 1.0;
    public double UpTurnRate { get; init; } = 2.5;

    /// <summary>Length of the capsule's inner segment.</summary>
    public double SegmentLength => Height - 2 * Radius;

    /// <summary>Eye position above the body centre, along up.</summary>
    public double EyeOffset => EyeHeight - Height / 2;
}

/// <summary>Pure movement rules for the character controller, independent of the physics engine.</summary>
public static class CharacterMotor
{
    /// <summary>Rotates <paramref name="current"/> toward <paramref name="target"/> by at most <paramref name="maxAngle"/> radians.</summary>
    public static Vector3d SteerUp(Vector3d current, Vector3d target, double maxAngle)
    {
        var a = current.Normalized();
        var b = target.Normalized();
        if (b == Vector3d.Zero)
        {
            return a;
        }

        var angle = Math.Acos(Math.Clamp(Vector3d.Dot(a, b), -1, 1));
        if (angle <= maxAngle)
        {
            return b;
        }

        return Quaterniond.Slerp(Quaterniond.Identity, Quaterniond.FromTo(a, b), maxAngle / angle).Rotate(a).Normalized();
    }

    /// <summary>Removes the component of <paramref name="v"/> along unit vector <paramref name="up"/>.</summary>
    public static Vector3d Horizontal(Vector3d v, Vector3d up) => v - up * Vector3d.Dot(v, up);

    /// <summary>
    /// Desired horizontal direction (length ≤ 1) from look direction and stick axes. Right = forward × up.
    /// </summary>
    public static Vector3d WishDirection(Vector3d view, Vector3d up, double forward, double right)
    {
        var f = Horizontal(view, up).Normalized();
        if (f == Vector3d.Zero)
        {
            return Vector3d.Zero;
        }

        var r = Vector3d.Cross(f, up);
        var wish = f * forward + r * right;
        return wish.Length > 1 ? wish.Normalized() : wish;
    }

    /// <summary>
    /// Walking velocity: the horizontal part approaches <c>wish × WalkSpeed</c> at a bounded acceleration
    /// (strong on the ground, weak in the air); the vertical part is left to gravity.
    /// </summary>
    public static Vector3d Walk(Vector3d velocity, Vector3d up, Vector3d wish, bool grounded, double dt, CharacterSettings s)
    {
        var vertical = up * Vector3d.Dot(velocity, up);
        var horizontal = velocity - vertical;
        var target = wish * s.WalkSpeed;
        if (!grounded && wish == Vector3d.Zero)
        {
            return velocity; // airborne with no input: ballistic, so jumps curve under Coriolis
        }

        var delta = target - horizontal;
        var maxDelta = (grounded ? s.GroundAcceleration : s.AirAcceleration) * dt;
        if (delta.Length > maxDelta)
        {
            delta = delta.Normalized() * maxDelta;
        }

        return vertical + horizontal + delta;
    }
}
