using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Characters;

/// <summary>
/// Player intent for one tick. Axes are in [-1, 1]; <see cref="Up"/> drives the RCS thrusters along up.
/// <see cref="View"/> is the look direction and <see cref="ViewUp"/> the camera's up (it differs from
/// gravity's up only when the player has rolled while floating), both in the player's frame.
/// <see cref="Thrust"/> is the RCS strength in m/s², clamped to <see cref="CharacterSettings.MaxThrust"/>.
/// <see cref="Brake"/> (held) turns the RCS against the player's motion relative to their frame instead.
/// <see cref="Throw"/> is one-shot: throw what the player is holding along the view.
/// <see cref="Sprint"/> (held) walks at <see cref="CharacterSettings.SprintSpeed"/> instead (not crouched).
/// </summary>
public readonly record struct CharacterInput(
    double Forward,
    double Right,
    double Up,
    bool Jump,
    bool Interact,
    bool Drop,
    Vector3d View,
    Vector3d ViewUp = default,
    double Thrust = 0,
    bool Crouch = false,
    bool Brake = false,
    bool Throw = false,
    bool Sprint = false)
{
    public static readonly CharacterInput None = new(0, 0, 0, false, false, false, Vector3d.Zero, Vector3d.Zero, 0, false, false, false, false);

    /// <summary>Keeps the newest axes and view, but never loses a one-shot action that has not been consumed yet.</summary>
    public CharacterInput MergeNewer(CharacterInput newer) => newer with
    {
        Jump = Jump || newer.Jump,
        Interact = Interact || newer.Interact,
        Drop = Drop || newer.Drop,
        Throw = Throw || newer.Throw,
    };

    public CharacterInput WithoutActions() => this with { Jump = false, Interact = false, Drop = false, Throw = false };
}

public enum CharacterMode
{
    /// <summary>Standing, walking, jumping or falling under the local gravity.</summary>
    Walking,

    /// <summary>Holding a ladder: moves along it, gravity held by the ladder.</summary>
    Climbing,

    /// <summary>Gravity too weak to walk: drift, steer with the RCS thrusters, roll freely.</summary>
    Floating,

    /// <summary>Sitting in a seat: held on it, at rest in its frame, free to look around; interact or jump stands up.</summary>
    Seated,
}

public sealed record CharacterSettings
{
    public double Radius { get; init; } = 0.3;
    public double Height { get; init; } = 1.8;
    public double EyeHeight { get; init; } = 1.65;
    public double Mass { get; init; } = 80;
    public double WalkSpeed { get; init; } = 4;
    public double SprintSpeed { get; init; } = 7;
    public double GroundAcceleration { get; init; } = 30;
    public double AirAcceleration { get; init; } = 3;
    public double JumpSpeed { get; init; } = 3.2;
    public double ClimbSpeed { get; init; } = 2;
    /// <summary>Upper limit on RCS thrust (m/s²): about 2 g, enough to climb off the deck.</summary>
    public double MaxThrust { get; init; } = 20;
    public double FloatThreshold { get; init; } = 1.0;
    public double UpTurnRate { get; init; } = 2.5;

    /// <summary>How fast (rad/s) a player turns to line up with a ladder they have grabbed.</summary>
    public double LadderTurnRate { get; init; } = 4;

    /// <summary>Gravity along a ladder (m/s²) above which it decides which way is up on it; below, it is a coin toss.</summary>
    public double LadderGravityThreshold { get; init; } = 0.05;

    /// <summary>How far away (from the eye) a crate can be picked up, and how far ahead it is held.</summary>
    public double PickUpReach { get; init; } = 3.0;
    public double HoldDistance { get; init; } = 1.0;

    /// <summary>How far from the eye a seat can be sat in (to the middle of the seat, above the cushion).</summary>
    public double SeatReach { get; init; } = 2.2;

    /// <summary>Impulse of a throw (N·s): a 20 kg cargo crate leaves at 3 m/s.</summary>
    public double ThrowImpulse { get; init; } = 60;

    /// <summary>Top speed a throw gives a light object (m/s), however little it weighs.</summary>
    public double ThrowSpeed { get; init; } = 10;

    /// <summary>Length of the capsule's inner segment.</summary>
    public double SegmentLength => Height - 2 * Radius;

    /// <summary>Eye position above the body centre, along up.</summary>
    public double EyeOffset => EyeHeight - Height / 2;

    public double CrouchHeight { get; init; } = 1.1;
    public double CrouchEyeHeight { get; init; } = 0.95;
    public double CrouchSpeed { get; init; } = 1.8;

    public double HeightFor(bool crouching) => crouching ? CrouchHeight : Height;
    public double EyeOffsetFor(bool crouching) => crouching ? CrouchEyeHeight - CrouchHeight / 2 : EyeOffset;
    public double SegmentLengthFor(bool crouching) => HeightFor(crouching) - 2 * Radius;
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

    /// <summary>
    /// RCS acceleration for this tick: along up from the up axis, and also forward/right when floating
    /// (on the ground those axes walk instead). Strength is the player's thrust setting.
    /// </summary>
    public static Vector3d Rcs(CharacterInput input, Vector3d view, Vector3d up, bool floating, CharacterSettings s)
    {
        var strength = RcsStrength(input, s);
        var direction = up * input.Up;
        if (floating)
        {
            var right = Vector3d.Cross(view, up).Normalized();
            direction += view * input.Forward + right * input.Right;
        }

        if (direction.Length > 1)
        {
            direction = direction.Normalized();
        }

        return direction * strength;
    }

    /// <summary>The player's RCS strength setting (m/s²), clamped to [0, <see cref="CharacterSettings.MaxThrust"/>].</summary>
    public static double RcsStrength(CharacterInput input, CharacterSettings s) =>
        double.IsFinite(input.Thrust) ? Math.Clamp(input.Thrust, 0, s.MaxThrust) : 0;

    /// <summary>
    /// RCS acceleration that brings <paramref name="velocity"/> to rest: straight against it at up to
    /// <paramref name="strength"/>, and no more than stops it within this tick of <paramref name="dt"/> seconds,
    /// so it never overshoots. From speed v it takes v / strength seconds.
    /// </summary>
    public static Vector3d Brake(Vector3d velocity, double dt, double strength)
    {
        var speed = velocity.Length;
        if (speed == 0 || dt <= 0)
        {
            return Vector3d.Zero;
        }

        return velocity * (-Math.Min(strength, speed / dt) / speed);
    }

    /// <summary>Unit vector of <paramref name="viewUp"/> made perpendicular to <paramref name="view"/>, or null if unusable.</summary>
    public static Vector3d? CameraUp(Vector3d view, Vector3d viewUp)
    {
        var u = (viewUp - view * Vector3d.Dot(viewUp, view)).Normalized();
        return u == Vector3d.Zero ? null : u;
    }

    /// <summary>
    /// Which way is up for a player who grabs a ladder: along its climbing axis, the end away from gravity
    /// when there is gravity along the ladder (<paramref name="weight"/> is the felt static gravity),
    /// otherwise whichever end <paramref name="coinToss"/> picks (true: the axis's own direction).
    /// </summary>
    public static Vector3d LadderUp(Vector3d axis, Vector3d weight, double threshold, Func<bool> coinToss)
    {
        var a = axis.Normalized();
        var lift = -Vector3d.Dot(weight, a);
        if (Math.Abs(lift) > threshold)
        {
            return lift > 0 ? a : -a;
        }

        return coinToss() ? a : -a;
    }

    /// <summary>
    /// Whether a player at <paramref name="eye"/> looking along <paramref name="view"/> is facing the ladder:
    /// its rungs lie 0.4 m along the volume's local +X from its centre line. Facing means the rungs are
    /// within about 60° of the view, measured on the floor plane, or the player is right at them.
    /// </summary>
    public static bool FacesLadder(Vector3d eye, Vector3d view, Vector3d up, Content.OrientedBox ladder)
    {
        var rungs = ladder.Centre + ladder.AxisX * 0.4;
        var offset = rungs - eye;
        var toward = Horizontal(offset - ladder.AxisY * Vector3d.Dot(offset, ladder.AxisY), up);
        if (toward.Length < 0.25)
        {
            return true;
        }

        var heading = Horizontal(view, up).Normalized();
        return Vector3d.Dot(heading, toward.Normalized()) > 0.5;
    }

    /// <summary>
    /// How squarely a player at <paramref name="eye"/> looks at <paramref name="point"/>: the cosine of the
    /// angle off the view, or null if the point is out of <paramref name="reach"/> or the view misses a
    /// sphere of <paramref name="targetRadius"/> round it (plus <paramref name="slack"/> radians), so small
    /// things nearby are easy to target and distant ones need more care.
    /// </summary>
    public static double? Aim(Vector3d eye, Vector3d view, Vector3d point, double reach, double targetRadius = 0.4, double slack = 0.08)
    {
        var offset = point - eye;
        var distance = offset.Length;
        if (distance > reach)
        {
            return null;
        }

        if (distance < 1e-6)
        {
            return 1;
        }

        var cos = Vector3d.Dot(view.Normalized(), offset / distance);
        var maxAngle = Math.Atan2(targetRadius, distance) + slack;
        return cos >= Math.Cos(maxAngle) ? cos : null;
    }

    /// <summary>Velocity that pulls a held object toward <paramref name="target"/> while moving with its carrier.</summary>
    public static Vector3d HoldVelocity(Vector3d position, Vector3d target, Vector3d carrierVelocity, double stiffness = 12, double maxPull = 8)
    {
        var pull = (target - position) * stiffness;
        return carrierVelocity + (pull.Length > maxPull ? pull.Normalized() * maxPull : pull);
    }

    /// <summary>
    /// A throw along <paramref name="view"/>: the velocity change of the thrown object and of the thrower.
    /// The impulse is <see cref="CharacterSettings.ThrowImpulse"/>, less if that would send the object faster
    /// than <see cref="CharacterSettings.ThrowSpeed"/>; momentum is conserved, so the thrower recoils
    /// (noticeable only when floating: walking soaks it up).
    /// </summary>
    public static (Vector3d Thrown, Vector3d Recoil) Throw(Vector3d view, double objectMass, double throwerMass, CharacterSettings s)
    {
        var direction = view.Normalized();
        var impulse = Math.Min(s.ThrowImpulse, s.ThrowSpeed * objectMass);
        return (direction * (impulse / objectMass), direction * (-impulse / throwerMass));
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
    public static Vector3d Walk(Vector3d velocity, Vector3d up, Vector3d wish, bool grounded, double dt, CharacterSettings s, double? speed = null)
    {
        var vertical = up * Vector3d.Dot(velocity, up);
        var horizontal = velocity - vertical;
        var target = wish * (speed ?? s.WalkSpeed);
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
