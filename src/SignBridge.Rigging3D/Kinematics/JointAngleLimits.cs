using System.Numerics;

namespace SignBridge.Rigging3D.Kinematics;

/// <summary>
/// Anatomical Euler rotation limits in degrees for humanoid upper-limb and hand joints.
/// </summary>
public readonly record struct JointRotationBounds(
    float MinPitchDeg,
    float MaxPitchDeg,
    float MinYawDeg,
    float MaxYawDeg,
    float MinRollDeg,
    float MaxRollDeg);

/// <summary>
/// Enforces biomechanical angle clamping per joint to prevent hyperextension and finger mesh intersections.
/// </summary>
public static class JointAngleLimits
{
    private const float DegreesToRadians = MathF.PI / 180f;
    private const float RadiansToDegrees = 180f / MathF.PI;
    private const float MinimumQuaternionLengthSquared = 1e-12f;

    private static readonly JointRotationBounds ShoulderArmBounds = new(-70f, 175f, -90f, 90f, -95f, 95f);
    private static readonly JointRotationBounds ElbowForeArmBounds = new(0f, 145f, -15f, 15f, -85f, 85f);
    private static readonly JointRotationBounds WristHandBounds = new(-75f, 75f, -35f, 35f, -45f, 45f);
    private static readonly JointRotationBounds ThumbRootBounds = new(-35f, 75f, -45f, 45f, -45f, 45f);
    private static readonly JointRotationBounds ThumbFlexBounds = new(0f, 85f, -12f, 12f, -12f, 12f);
    private static readonly JointRotationBounds FingerMcpBounds = new(-15f, 95f, -25f, 25f, -15f, 15f);
    private static readonly JointRotationBounds FingerPipBounds = new(0f, 110f, -8f, 8f, -8f, 8f);
    private static readonly JointRotationBounds FingerDipBounds = new(0f, 80f, -5f, 5f, -5f, 5f);
    private static readonly JointRotationBounds TorsoHeadBounds = new(-45f, 45f, -70f, 70f, -40f, 40f);

    /// <summary>
    /// Returns anatomical pitch/yaw/roll bounds for <paramref name="boneName"/>.
    /// </summary>
    public static JointRotationBounds GetBoundsForBone(string boneName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(boneName);

        if (boneName.EndsWith("ForeArm", StringComparison.Ordinal))
        {
            return ElbowForeArmBounds;
        }

        if (boneName.EndsWith("Arm", StringComparison.Ordinal))
        {
            return ShoulderArmBounds;
        }

        if (boneName.EndsWith("Hand", StringComparison.Ordinal))
        {
            return WristHandBounds;
        }

        if (boneName.Contains("Thumb1", StringComparison.Ordinal))
        {
            return ThumbRootBounds;
        }

        if (boneName.Contains("Thumb2", StringComparison.Ordinal)
            || boneName.Contains("Thumb3", StringComparison.Ordinal))
        {
            return ThumbFlexBounds;
        }

        if (boneName.EndsWith('1') && boneName.Contains("Hand", StringComparison.Ordinal))
        {
            return FingerMcpBounds;
        }

        if (boneName.EndsWith('2') && boneName.Contains("Hand", StringComparison.Ordinal))
        {
            return FingerPipBounds;
        }

        if (boneName.EndsWith('3') && boneName.Contains("Hand", StringComparison.Ordinal))
        {
            return FingerDipBounds;
        }

        return TorsoHeadBounds;
    }

    /// <summary>
    /// Builds a unit <see cref="Quaternion"/> from pitch (X), yaw (Y) and roll (Z) angles in degrees.
    /// </summary>
    public static Quaternion CreateFromEulerDegrees(float pitchDeg, float yawDeg, float rollDeg)
    {
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(
            yawDeg * DegreesToRadians,
            pitchDeg * DegreesToRadians,
            rollDeg * DegreesToRadians));
    }

    /// <summary>
    /// Extracts pitch (X), yaw (Y) and roll (Z) angles in degrees matching <see cref="CreateFromEulerDegrees"/>.
    /// </summary>
    public static (float PitchDeg, float YawDeg, float RollDeg) ToEulerDegrees(Quaternion rotation)
    {
        if (!IsFiniteValidQuaternion(rotation))
        {
            throw new ArgumentException("Quaternion must be finite and non-zero.", nameof(rotation));
        }

        Quaternion n = Quaternion.Normalize(rotation);
        double x = n.X;
        double y = n.Y;
        double z = n.Z;
        double w = n.W;

        double sinPitch = Math.Clamp(2.0 * ((w * x) - (y * z)), -1.0, 1.0);
        double pitchRad = Math.Asin(sinPitch);

        double yawRad;
        double rollRad;

        if (Math.Abs(sinPitch) >= 0.99999)
        {
            yawRad = Math.Atan2(-2.0 * ((x * z) - (w * y)), 1.0 - (2.0 * ((y * y) + (z * z))));
            rollRad = 0.0;
        }
        else
        {
            yawRad = Math.Atan2(2.0 * ((w * y) + (x * z)), 1.0 - (2.0 * ((x * x) + (y * y))));
            rollRad = Math.Atan2(2.0 * ((w * z) + (x * y)), 1.0 - (2.0 * ((x * x) + (z * z))));

            // When pitch exceeds ±90° (e.g., elbow/PIP flexion in [90°, 145°]), Asin folds to [-90°, 90°]
            // and flips yaw and roll by ±180°; unwrap when roll is in the flipped hemisphere.
            if (Math.Abs(rollRad) > Math.PI * 0.5)
            {
                pitchRad = pitchRad >= 0.0 ? Math.PI - pitchRad : -Math.PI - pitchRad;
                yawRad = WrapRadiansPi(yawRad + Math.PI);
                rollRad = WrapRadiansPi(rollRad + Math.PI);
            }
        }

        return (
            (float)(pitchRad * RadiansToDegrees),
            (float)(yawRad * RadiansToDegrees),
            (float)(rollRad * RadiansToDegrees));
    }

    /// <summary>
    /// Clamps <paramref name="rotation"/> to biomechanical limits defined for <paramref name="boneName"/>.
    /// </summary>
    public static Quaternion ClampQuaternion(string boneName, Quaternion rotation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(boneName);
        if (!IsFiniteValidQuaternion(rotation))
        {
            throw new ArgumentException("Quaternion must be finite and non-zero.", nameof(rotation));
        }

        JointRotationBounds bounds = GetBoundsForBone(boneName);
        (float pitchDeg, float yawDeg, float rollDeg) = ToEulerDegrees(rotation);

        float clampedPitch = Math.Clamp(pitchDeg, bounds.MinPitchDeg, bounds.MaxPitchDeg);
        float clampedYaw = Math.Clamp(yawDeg, bounds.MinYawDeg, bounds.MaxYawDeg);
        float clampedRoll = Math.Clamp(rollDeg, bounds.MinRollDeg, bounds.MaxRollDeg);

        return CreateFromEulerDegrees(clampedPitch, clampedYaw, clampedRoll);
    }

    private static double WrapRadiansPi(double radians)
    {
        return Math.IEEERemainder(radians, 2.0 * Math.PI);
    }

    private static bool IsFiniteValidQuaternion(Quaternion q)
    {
        return float.IsFinite(q.X)
            && float.IsFinite(q.Y)
            && float.IsFinite(q.Z)
            && float.IsFinite(q.W)
            && q.LengthSquared() > MinimumQuaternionLengthSquared;
    }
}
