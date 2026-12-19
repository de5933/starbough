using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>A joint of the avatar's skeleton: its parent and its rest offset from the parent (no rest rotation).</summary>
public sealed record AvatarJoint(string Name, string? Parent, Vector3 Offset);

/// <summary>A box of the avatar's body, in model space at rest, moving rigidly with one joint.</summary>
public sealed record AvatarPart(string Name, string Joint, string Material, Vector3 Centre, Vector3 Size);

/// <summary>A pose: rotations (Euler degrees, X pitch, Y yaw, Z roll, in the parent's axes) per joint, and where the hips are.</summary>
public sealed class AvatarPose
{
    public Dictionary<string, Vector3> Rotations { get; } = new(StringComparer.Ordinal);
    public Vector3 Hips { get; set; } = AvatarLayout.HipsRest;

    public AvatarPose Rotate(string joint, float pitch = 0, float yaw = 0, float roll = 0)
    {
        Rotations[joint] = new Vector3(pitch, yaw, roll);
        return this;
    }

    public Quaternion RotationOf(string joint)
    {
        var e = Rotations.TryGetValue(joint, out var r) ? r * (MathF.PI / 180) : Vector3.Zero;
        return Quaternion.CreateFromYawPitchRoll(e.Y, e.X, e.Z);
    }
}

/// <summary>A looping animation clip, sampled <see cref="Samples"/> times over <see cref="Duration"/> seconds (the last sample repeats the first).</summary>
public sealed record AvatarClip(string Name, float Duration, int Samples, Func<float, AvatarPose> Pose);

/// <summary>
/// The player's avatar: a 1.8 m figure of boxes on a humanoid skeleton, origin between the feet, up +Y, facing −Z
/// (its right hand at +X). Joint names follow the usual humanoid convention (<c>Hips</c>, <c>UpperLeg.L</c>, …) so a
/// Blender model can replace it; so do the clip names the client plays (see client/src/scene/avatar.ts).
///
/// Rotation signs, for a limb hanging along −Y: positive pitch (about +X) swings it forward (toward −Z); for a part
/// above its joint (the torso, the head) positive pitch tips it back. Positive roll (about +Z) swings a hanging limb
/// toward +X: outward for the right side, inward for the left.
/// </summary>
public static class AvatarLayout
{
    public const float Height = 1.8f;

    /// <summary>Rest position of the hips joint above the feet.</summary>
    public static readonly Vector3 HipsRest = new(0, 0.95f, 0);

    public static readonly AvatarJoint[] Joints =
    [
        new("Hips", null, HipsRest),
        new("Spine", "Hips", new Vector3(0, 0.12f, 0)),
        new("Chest", "Spine", new Vector3(0, 0.18f, 0)),
        new("Neck", "Chest", new Vector3(0, 0.25f, 0)),
        new("Head", "Neck", new Vector3(0, 0.08f, 0)),
        new("UpperArm.L", "Chest", new Vector3(-0.23f, 0.20f, 0)),
        new("LowerArm.L", "UpperArm.L", new Vector3(0, -0.30f, 0)),
        new("Hand.L", "LowerArm.L", new Vector3(0, -0.27f, 0)),
        new("UpperArm.R", "Chest", new Vector3(0.23f, 0.20f, 0)),
        new("LowerArm.R", "UpperArm.R", new Vector3(0, -0.30f, 0)),
        new("Hand.R", "LowerArm.R", new Vector3(0, -0.27f, 0)),
        new("UpperLeg.L", "Hips", new Vector3(-0.10f, -0.05f, 0)),
        new("LowerLeg.L", "UpperLeg.L", new Vector3(0, -0.43f, 0)),
        new("Foot.L", "LowerLeg.L", new Vector3(0, -0.42f, 0)),
        new("UpperLeg.R", "Hips", new Vector3(0.10f, -0.05f, 0)),
        new("LowerLeg.R", "UpperLeg.R", new Vector3(0, -0.43f, 0)),
        new("Foot.R", "LowerLeg.R", new Vector3(0, -0.42f, 0)),
    ];

    public static readonly AvatarPart[] Parts = BuildParts();

    private static AvatarPart[] BuildParts()
    {
        var parts = new List<AvatarPart>
        {
            new("Pelvis", "Hips", "Suit", new Vector3(0, 0.92f, 0), new Vector3(0.32f, 0.16f, 0.2f)),
            new("Abdomen", "Spine", "SuitDark", new Vector3(0, 1.12f, 0), new Vector3(0.28f, 0.2f, 0.17f)),
            new("Torso", "Chest", "Suit", new Vector3(0, 1.33f, 0), new Vector3(0.40f, 0.30f, 0.22f)),
            new("Pack", "Chest", "SuitDark", new Vector3(0, 1.31f, 0.16f), new Vector3(0.30f, 0.34f, 0.12f)),
            new("NeckRing", "Neck", "SuitDark", new Vector3(0, 1.53f, 0), new Vector3(0.14f, 0.07f, 0.14f)),
            new("Helmet", "Head", "Suit", new Vector3(0, 1.675f, 0), new Vector3(0.24f, 0.25f, 0.26f)),
            new("Visor", "Head", "Visor", new Vector3(0, 1.665f, -0.135f), new Vector3(0.20f, 0.09f, 0.02f)),
        };
        foreach (var (side, x) in new[] { ("L", -1f), ("R", 1f) })
        {
            parts.Add(new($"UpperArm.{side}", $"UpperArm.{side}", "Suit", new Vector3(x * 0.23f, 1.30f, 0), new Vector3(0.10f, 0.30f, 0.10f)));
            parts.Add(new($"LowerArm.{side}", $"LowerArm.{side}", "Suit", new Vector3(x * 0.23f, 1.015f, 0), new Vector3(0.09f, 0.27f, 0.09f)));
            parts.Add(new($"Hand.{side}", $"Hand.{side}", "SuitDark", new Vector3(x * 0.23f, 0.83f, 0), new Vector3(0.08f, 0.10f, 0.06f)));
            parts.Add(new($"UpperLeg.{side}", $"UpperLeg.{side}", "Suit", new Vector3(x * 0.10f, 0.685f, 0), new Vector3(0.13f, 0.43f, 0.14f)));
            parts.Add(new($"LowerLeg.{side}", $"LowerLeg.{side}", "Suit", new Vector3(x * 0.10f, 0.26f, 0), new Vector3(0.11f, 0.42f, 0.12f)));
            parts.Add(new($"Foot.{side}", $"Foot.{side}", "SuitDark", new Vector3(x * 0.10f, 0.03f, -0.05f), new Vector3(0.11f, 0.06f, 0.26f)));
        }

        return [.. parts];
    }

    /// <summary>Model-space rest position of a joint.</summary>
    public static Vector3 RestPosition(string joint)
    {
        var j = Joints.Single(x => x.Name == joint);
        return j.Parent is null ? j.Offset : RestPosition(j.Parent) + j.Offset;
    }

    private const float Tau = 2 * MathF.PI;

    // Crouched leg: thigh forward, knee bent back, foot turned to stay flat. The hips height puts the soles on the floor:
    // hip joint = 0.43 cos(thigh) + 0.42 cos(thigh + knee) + 0.05 (ankle) above it.
    private const float CrouchThigh = 80, CrouchKnee = -130;
    private static float CrouchHipsY(float thigh, float knee) =>
        0.43f * MathF.Cos(thigh * MathF.PI / 180) + 0.42f * MathF.Cos((thigh + knee) * MathF.PI / 180) + 0.05f + 0.05f;

    /// <summary>The clips, by the names the client plays. Reference speeds (m/s at playback rate 1) are in the client.</summary>
    public static readonly AvatarClip[] Clips =
    [
        // Standing: slow breathing, arms a little out from the sides.
        new("Idle", 4, 16, t =>
        {
            var breath = (1 - MathF.Cos(Tau * t / 4)) / 2;
            return new AvatarPose()
                .Rotate("Chest", pitch: 1.5f * breath)
                .Rotate("Head", pitch: -1.5f * breath)
                .Rotate("UpperArm.L", pitch: 2, roll: -6).Rotate("LowerArm.L", pitch: 10)
                .Rotate("UpperArm.R", pitch: 2, roll: 6).Rotate("LowerArm.R", pitch: 10);
        }),

        // One stride each side per second, about 2 m: legs swing ±25°, the knee folds on the forward swing, arms
        // swing opposite, the hips dip as the legs spread and the chest twists against them.
        new("Walk", 1, 24, t =>
        {
            var p = Tau * t;
            var s = MathF.Sin(p);
            var c = MathF.Cos(p);
            return new AvatarPose { Hips = HipsRest - new Vector3(0, 0.04f * s * s, 0) }
                .Rotate("Spine", pitch: -4)
                .Rotate("Chest", yaw: 6 * s)
                .Rotate("UpperLeg.L", pitch: 25 * s).Rotate("LowerLeg.L", pitch: -(5 + 50 * MathF.Max(0, c)))
                .Rotate("Foot.L", pitch: 10 * MathF.Max(0, -c))
                .Rotate("UpperLeg.R", pitch: -25 * s).Rotate("LowerLeg.R", pitch: -(5 + 50 * MathF.Max(0, -c)))
                .Rotate("Foot.R", pitch: 10 * MathF.Max(0, c))
                .Rotate("UpperArm.L", pitch: -22 * s, roll: -5).Rotate("LowerArm.L", pitch: 20 + 10 * MathF.Max(0, -s))
                .Rotate("UpperArm.R", pitch: 22 * s, roll: 5).Rotate("LowerArm.R", pitch: 20 + 10 * MathF.Max(0, s));
        }),

        // Crouched still: deep knees, the back leaning forward, the head up.
        new("Crouch", 4, 16, t =>
        {
            var breath = (1 - MathF.Cos(Tau * t / 4)) / 2;
            return CrouchPose(CrouchThigh, CrouchKnee, CrouchThigh, CrouchKnee)
                .Rotate("Chest", pitch: 1.5f * breath);
        }),

        // Crouched walk: short, shuffling strides, about 1 m a cycle.
        new("CrouchWalk", 1, 24, t =>
        {
            var p = Tau * t;
            var s = MathF.Sin(p);
            var c = MathF.Cos(p);
            var pose = CrouchPose(CrouchThigh + 15 * s, CrouchKnee - 15 * MathF.Max(0, c), CrouchThigh - 15 * s, CrouchKnee - 15 * MathF.Max(0, -c));
            return pose
                .Rotate("UpperArm.L", pitch: 20 - 15 * s, roll: -8).Rotate("UpperArm.R", pitch: 20 + 15 * s, roll: 8);
        }),

        // On a ladder (facing it): hands up on the rungs, hand over hand, knees up in turn, about 0.7 m a cycle.
        new("Climb", 1, 24, t =>
        {
            var s = MathF.Sin(Tau * t);
            static AvatarPose Leg(AvatarPose pose, string side, float thigh) =>
                pose.Rotate($"UpperLeg.{side}", pitch: thigh).Rotate($"LowerLeg.{side}", pitch: -1.6f * thigh).Rotate($"Foot.{side}", pitch: 0.6f * thigh);
            var pose = new AvatarPose()
                .Rotate("Spine", pitch: -5)
                .Rotate("Head", pitch: 15)
                .Rotate("UpperArm.L", pitch: 145 + 25 * s, roll: 10).Rotate("LowerArm.L", pitch: 35 - 25 * s)
                .Rotate("UpperArm.R", pitch: 145 - 25 * s, roll: -10).Rotate("LowerArm.R", pitch: 35 + 25 * s);
            return Leg(Leg(pose, "L", 40 - 30 * s), "R", 40 + 30 * s);
        }),

        // Seated, origin on the cushion: thighs level, shins down to the floor (0.45 m below the cushion), hands on the knees.
        new("Sit", 4, 16, t =>
        {
            var breath = (1 - MathF.Cos(Tau * t / 4)) / 2;
            return new AvatarPose { Hips = new Vector3(0, 0.08f, 0.06f) }
                .Rotate("Spine", pitch: -3)
                .Rotate("Chest", pitch: 1.5f * breath)
                .Rotate("UpperLeg.L", pitch: 90, roll: -3).Rotate("LowerLeg.L", pitch: -90)
                .Rotate("UpperLeg.R", pitch: 90, roll: 3).Rotate("LowerLeg.R", pitch: -90)
                .Rotate("UpperArm.L", pitch: 30, roll: -4).Rotate("LowerArm.L", pitch: 50)
                .Rotate("UpperArm.R", pitch: 30, roll: 4).Rotate("LowerArm.R", pitch: 50);
        }),

        // Weightless: arms drifting out, knees loose, a slow sway.
        new("Float", 6, 24, t =>
        {
            var s = MathF.Sin(Tau * t / 6);
            var c = MathF.Cos(Tau * t / 6);
            return new AvatarPose()
                .Rotate("Spine", pitch: -4)
                .Rotate("UpperArm.L", pitch: 15 + 6 * s, roll: -(40 + 6 * c)).Rotate("LowerArm.L", pitch: 25 + 5 * c)
                .Rotate("UpperArm.R", pitch: 15 - 6 * s, roll: 40 + 6 * s).Rotate("LowerArm.R", pitch: 25 + 5 * s)
                .Rotate("UpperLeg.L", pitch: 12 + 8 * s, roll: -6).Rotate("LowerLeg.L", pitch: -30 - 6 * c)
                .Rotate("UpperLeg.R", pitch: 4 - 8 * s, roll: 6).Rotate("LowerLeg.R", pitch: -22 + 6 * c)
                .Rotate("Foot.L", pitch: -15).Rotate("Foot.R", pitch: -15);
        }),
    ];

    private static AvatarPose CrouchPose(float thighL, float kneeL, float thighR, float kneeR)
    {
        var hipsY = MathF.Max(CrouchHipsY(thighL, kneeL), CrouchHipsY(thighR, kneeR)); // the stance foot on the floor, the other lifted
        return new AvatarPose { Hips = new Vector3(0, hipsY, 0.05f) }
            .Rotate("Spine", pitch: -40)
            .Rotate("Neck", pitch: 20)
            .Rotate("Head", pitch: 15)
            .Rotate("UpperLeg.L", pitch: thighL, roll: -8).Rotate("LowerLeg.L", pitch: kneeL).Rotate("Foot.L", pitch: -(thighL + kneeL))
            .Rotate("UpperLeg.R", pitch: thighR, roll: 8).Rotate("LowerLeg.R", pitch: kneeR).Rotate("Foot.R", pitch: -(thighR + kneeR))
            .Rotate("UpperArm.L", pitch: 25, roll: -8).Rotate("LowerArm.L", pitch: 35)
            .Rotate("UpperArm.R", pitch: 25, roll: 8).Rotate("LowerArm.R", pitch: 35);
    }
}
