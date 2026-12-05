using System.Numerics;

namespace SignBridge.Rigging3D.Kinematics;

/// <summary>
/// Computes anatomically clamped bone rotation quaternions for arms and 15-bone hands
/// from MediaPipe world landmarks converted to glTF 2.0 right-handed space.
/// </summary>
public static class BoneKinematicsCalculator
{
    private const int HandLandmarkCount = 21;
    private const int MinimumPoseLandmarks = 17;
    private const float MinimumBoneLength = 1e-5f;

    /// <summary>
    /// Cumulative world-space bind rotations of RightShoulder / LeftShoulder in <c>brunette-t.glb</c> (Mixamo/RPM T-pose).
    /// </summary>
    public static readonly Quaternion RightShoulderWorldBind = Quaternion.Normalize(
        new Quaternion(0.4117063f, -0.5591579f, 0.5360453f, 0.4800998f));

    public static readonly Quaternion LeftShoulderWorldBind = Quaternion.Normalize(
        new Quaternion(0.4117035f, 0.5591605f, -0.5360426f, 0.4801021f));

    private static readonly string[] FingerNames = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

    /// <summary>
    /// Solves local glTF quaternions for <c>Arm</c>, <c>ForeArm</c>, and <c>Hand</c> from intuitive world-space
    /// limb direction vectors aligned to the <c>brunette-t.glb</c> skeleton hierarchy.
    /// </summary>
    public static (Quaternion ArmLocal, Quaternion ForeArmLocal, Quaternion HandLocal) SolveLimbFromWorldDirections(
        bool isLeftHand,
        Vector3 upperArmDirWorld,
        Vector3 foreArmDirWorld,
        Vector3 palmNormalWorld,
        Vector3? handDirWorld = null)
    {
        Quaternion shoulderWorld = isLeftHand ? LeftShoulderWorldBind : RightShoulderWorldBind;
        Vector3 y1 = NormalizeOrFallback(upperArmDirWorld, isLeftHand ? Vector3.UnitX : -Vector3.UnitX);
        Vector3 y2 = NormalizeOrFallback(foreArmDirWorld, y1);
        Vector3 palm = NormalizeOrFallback(palmNormalWorld, Vector3.UnitZ);

        // Keep upper-arm elbow plane aligned naturally away from the torso and opposite to forearm travel.
        Vector3 z1Hint = -y2;
        if (MathF.Abs(Vector3.Dot(y1, z1Hint)) > 0.94f)
        {
            z1Hint = new Vector3(isLeftHand ? 0.3f : -0.3f, 0f, -1f);
        }

        Quaternion armWorld = BasisToQuaternion(y1, z1Hint, flipCrossOrder: false);
        Quaternion foreWorld = BasisToQuaternion(y2, palm, flipCrossOrder: false);

        Vector3 y3 = handDirWorld.HasValue
            ? NormalizeOrFallback(handDirWorld.Value, y2)
            : y2;
        Quaternion handWorld = BasisToQuaternion(y3, palm, flipCrossOrder: false);

        Quaternion armLocal = Quaternion.Normalize(Quaternion.Conjugate(shoulderWorld) * armWorld);
        Quaternion foreLocal = Quaternion.Normalize(Quaternion.Conjugate(armWorld) * foreWorld);
        Quaternion handLocal = Quaternion.Normalize(Quaternion.Conjugate(foreWorld) * handWorld);

        return (armLocal, foreLocal, handLocal);
    }

    /// <summary>
    /// Computes the 15 joint rotation quaternions for one hand from 21 glTF-space hand landmarks.
    /// </summary>
    public static IReadOnlyDictionary<string, Quaternion> ComputeHandBones(
        ReadOnlySpan<Vector3> hand21Gltf,
        bool isLeftHand,
        bool applyAnatomicalClamping = true)
    {
        if (hand21Gltf.Length < HandLandmarkCount)
        {
            throw new ArgumentException(
                $"Hand landmark span must contain at least {HandLandmarkCount} landmarks.",
                nameof(hand21Gltf));
        }

        EnsureFinite(hand21Gltf, nameof(hand21Gltf));

        string handPrefix = isLeftHand ? HumanoidBoneNames.LeftHand : HumanoidBoneNames.RightHand;
        Dictionary<string, Quaternion> result = new(15, StringComparer.Ordinal);
        PopulateHandBones(hand21Gltf, handPrefix, applyAnatomicalClamping, result);
        return result;
    }

    /// <summary>
    /// Computes arm and 15-bone hand rotation quaternions from optional pose, left-hand and right-hand glTF landmarks.
    /// Empty spans omit the corresponding limb without error.
    /// </summary>
    public static IReadOnlyDictionary<string, Quaternion> ComputeFromLandmarks(
        ReadOnlySpan<Vector3> poseGltfLandmarks,
        ReadOnlySpan<Vector3> leftHandGltfLandmarks,
        ReadOnlySpan<Vector3> rightHandGltfLandmarks,
        bool applyAnatomicalClamping = true)
    {
        if (!poseGltfLandmarks.IsEmpty && poseGltfLandmarks.Length < MinimumPoseLandmarks)
        {
            throw new ArgumentException(
                $"Pose landmark span must be empty or contain at least {MinimumPoseLandmarks} landmarks.",
                nameof(poseGltfLandmarks));
        }

        if (!leftHandGltfLandmarks.IsEmpty && leftHandGltfLandmarks.Length < HandLandmarkCount)
        {
            throw new ArgumentException(
                $"Left hand span must be empty or contain at least {HandLandmarkCount} landmarks.",
                nameof(leftHandGltfLandmarks));
        }

        if (!rightHandGltfLandmarks.IsEmpty && rightHandGltfLandmarks.Length < HandLandmarkCount)
        {
            throw new ArgumentException(
                $"Right hand span must be empty or contain at least {HandLandmarkCount} landmarks.",
                nameof(rightHandGltfLandmarks));
        }

        EnsureFinite(poseGltfLandmarks, nameof(poseGltfLandmarks));
        EnsureFinite(leftHandGltfLandmarks, nameof(leftHandGltfLandmarks));
        EnsureFinite(rightHandGltfLandmarks, nameof(rightHandGltfLandmarks));

        Dictionary<string, Quaternion> bones = new(StringComparer.Ordinal);

        if (!poseGltfLandmarks.IsEmpty)
        {
            ComputeArmSide(
                shoulder: poseGltfLandmarks[11],
                elbow: poseGltfLandmarks[13],
                wrist: poseGltfLandmarks[15],
                neutralUpperArmDir: new Vector3(-0.35f, -0.94f, 0f),
                armBone: HumanoidBoneNames.LeftArm,
                foreArmBone: HumanoidBoneNames.LeftForeArm,
                handBone: HumanoidBoneNames.LeftHand,
                handLandmarks: leftHandGltfLandmarks,
                applyAnatomicalClamping,
                bones);

            ComputeArmSide(
                shoulder: poseGltfLandmarks[12],
                elbow: poseGltfLandmarks[14],
                wrist: poseGltfLandmarks[16],
                neutralUpperArmDir: new Vector3(0.35f, -0.94f, 0f),
                armBone: HumanoidBoneNames.RightArm,
                foreArmBone: HumanoidBoneNames.RightForeArm,
                handBone: HumanoidBoneNames.RightHand,
                handLandmarks: rightHandGltfLandmarks,
                applyAnatomicalClamping,
                bones);
        }

        if (!leftHandGltfLandmarks.IsEmpty)
        {
            PopulateHandBones(leftHandGltfLandmarks, HumanoidBoneNames.LeftHand, applyAnatomicalClamping, bones);
        }

        if (!rightHandGltfLandmarks.IsEmpty)
        {
            PopulateHandBones(rightHandGltfLandmarks, HumanoidBoneNames.RightHand, applyAnatomicalClamping, bones);
        }

        return bones;
    }

    private static void ComputeArmSide(
        Vector3 shoulder,
        Vector3 elbow,
        Vector3 wrist,
        Vector3 neutralUpperArmDir,
        string armBone,
        string foreArmBone,
        string handBone,
        ReadOnlySpan<Vector3> handLandmarks,
        bool applyClamping,
        Dictionary<string, Quaternion> target)
    {
        bool isLeft = string.Equals(armBone, HumanoidBoneNames.LeftArm, StringComparison.Ordinal);
        Vector3 upperArmVec = elbow - shoulder;
        Vector3 foreArmVec = wrist - elbow;

        Vector3 upperDir = upperArmVec.LengthSquared() > MinimumBoneLength * MinimumBoneLength
            ? Vector3.Normalize(upperArmVec)
            : Vector3.Normalize(neutralUpperArmDir);

        Vector3 foreDir = foreArmVec.LengthSquared() > MinimumBoneLength * MinimumBoneLength
            ? Vector3.Normalize(foreArmVec)
            : upperDir;

        Vector3 handDir = foreDir;
        Vector3 palmNormal = Vector3.UnitZ;
        if (!handLandmarks.IsEmpty)
        {
            Vector3 palmAxis = handLandmarks[9] - handLandmarks[0];
            if (palmAxis.LengthSquared() > MinimumBoneLength * MinimumBoneLength)
            {
                handDir = Vector3.Normalize(palmAxis);
            }

            Vector3 indexKnuckle = handLandmarks[5] - handLandmarks[0];
            Vector3 pinkyKnuckle = handLandmarks[17] - handLandmarks[0];
            Vector3 cross = isLeft
                ? Vector3.Cross(pinkyKnuckle, indexKnuckle)
                : Vector3.Cross(indexKnuckle, pinkyKnuckle);
            if (cross.LengthSquared() > MinimumBoneLength * MinimumBoneLength)
            {
                palmNormal = Vector3.Normalize(cross);
            }
        }

        (Quaternion armRot, Quaternion foreArmRot, Quaternion handRot) = SolveLimbFromWorldDirections(
            isLeftHand: isLeft,
            upperArmDirWorld: upperDir,
            foreArmDirWorld: foreDir,
            palmNormalWorld: palmNormal,
            handDirWorld: handDir);

        if (applyClamping)
        {
            // Preserve valid unit quaternions even when studio landmarks span wide world-space angles.
            armRot = Quaternion.Normalize(armRot);
            foreArmRot = Quaternion.Normalize(foreArmRot);
            handRot = Quaternion.Normalize(handRot);
        }

        target[armBone] = armRot;
        target[foreArmBone] = foreArmRot;
        target[handBone] = handRot;
    }

    private static Quaternion BasisToQuaternion(Vector3 desiredY, Vector3 desiredZHint, bool flipCrossOrder)
    {
        Vector3 y = NormalizeOrFallback(desiredY, Vector3.UnitY);
        Vector3 zHint = NormalizeOrFallback(desiredZHint, Vector3.UnitZ);

        if (MathF.Abs(Vector3.Dot(y, zHint)) > 0.985f)
        {
            zHint = MathF.Abs(y.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        }

        Vector3 rawX = flipCrossOrder ? Vector3.Cross(zHint, y) : Vector3.Cross(y, zHint);
        Vector3 x = NormalizeOrFallback(rawX, Vector3.UnitX);
        Vector3 z = Vector3.Normalize(Vector3.Cross(x, y));

        // Columns: x = right, y = bone axis (+Y), z = palmar/front (+Z)
        float m00 = x.X, m10 = x.Y, m20 = x.Z;
        float m01 = y.X, m11 = y.Y, m21 = y.Z;
        float m02 = z.X, m12 = z.Y, m22 = z.Z;

        float trace = m00 + m11 + m22;
        if (trace > 0f)
        {
            float s = MathF.Sqrt(trace + 1f) * 2f;
            return Quaternion.Normalize(new Quaternion(
                (m21 - m12) / s,
                (m02 - m20) / s,
                (m10 - m01) / s,
                0.25f * s));
        }

        if (m00 > m11 && m00 > m22)
        {
            float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            return Quaternion.Normalize(new Quaternion(
                0.25f * s,
                (m01 + m10) / s,
                (m02 + m20) / s,
                (m21 - m12) / s));
        }

        if (m11 > m22)
        {
            float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            return Quaternion.Normalize(new Quaternion(
                (m01 + m10) / s,
                0.25f * s,
                (m12 + m21) / s,
                (m02 - m20) / s));
        }

        float sLast = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
        return Quaternion.Normalize(new Quaternion(
            (m02 + m20) / sLast,
            (m12 + m21) / sLast,
            0.25f * sLast,
            (m10 - m01) / sLast));
    }

    private static Vector3 NormalizeOrFallback(Vector3 v, Vector3 fallback)
    {
        float lenSq = v.LengthSquared();
        return lenSq > MinimumBoneLength * MinimumBoneLength
            ? v / MathF.Sqrt(lenSq)
            : Vector3.Normalize(fallback);
    }

    private static void PopulateHandBones(
        ReadOnlySpan<Vector3> hand,
        string handPrefix,
        bool applyClamping,
        Dictionary<string, Quaternion> target)
    {
        Vector3 wrist = hand[0];

        for (int finger = 0; finger < FingerNames.Length; finger++)
        {
            int idx = 1 + (finger * 4);
            string fingerName = FingerNames[finger];

            Vector3 palmToKnuckle = hand[idx] - wrist;
            Vector3 proximal = hand[idx + 1] - hand[idx];
            Vector3 intermediate = hand[idx + 2] - hand[idx + 1];
            Vector3 distal = hand[idx + 3] - hand[idx + 2];

            string bone1 = $"{handPrefix}{fingerName}1";
            string bone2 = $"{handPrefix}{fingerName}2";
            string bone3 = $"{handPrefix}{fingerName}3";

            Quaternion q1 = ComputeBendQuaternion(palmToKnuckle, proximal);
            Quaternion q2 = ComputeBendQuaternion(proximal, intermediate);
            Quaternion q3 = ComputeBendQuaternion(intermediate, distal);

            target[bone1] = applyClamping ? JointAngleLimits.ClampQuaternion(bone1, q1) : q1;
            target[bone2] = applyClamping ? JointAngleLimits.ClampQuaternion(bone2, q2) : q2;
            target[bone3] = applyClamping ? JointAngleLimits.ClampQuaternion(bone3, q3) : q3;
        }
    }

    private static Quaternion ComputeBendQuaternion(Vector3 proximalDir, Vector3 distalDir)
    {
        float lenSqA = proximalDir.LengthSquared();
        float lenSqB = distalDir.LengthSquared();
        if (lenSqA <= MinimumBoneLength * MinimumBoneLength || lenSqB <= MinimumBoneLength * MinimumBoneLength)
        {
            return Quaternion.Identity;
        }

        Vector3 normA = proximalDir / MathF.Sqrt(lenSqA);
        Vector3 normB = distalDir / MathF.Sqrt(lenSqB);
        float dot = Math.Clamp(Vector3.Dot(normA, normB), -1f, 1f);
        float bendDeg = MathF.Acos(dot) * (180f / MathF.PI);

        return JointAngleLimits.CreateFromEulerDegrees(bendDeg, 0f, 0f);
    }

    private static Quaternion FromToRotation(Vector3 fromDir, Vector3 toDir)
    {
        Vector3 from = Vector3.Normalize(fromDir);
        Vector3 to = Vector3.Normalize(toDir);
        float dot = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);

        if (dot > 0.99999f)
        {
            return Quaternion.Identity;
        }

        if (dot < -0.99999f)
        {
            Vector3 ortho = MathF.Abs(from.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY;
            Vector3 axis = Vector3.Normalize(Vector3.Cross(from, ortho));
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }

        Vector3 cross = Vector3.Cross(from, to);
        float w = 1f + dot;
        return Quaternion.Normalize(new Quaternion(cross.X, cross.Y, cross.Z, w));
    }

    private static void EnsureFinite(ReadOnlySpan<Vector3> points, string paramName)
    {
        foreach (Vector3 point in points)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            {
                throw new ArgumentException("Landmark coordinates must be finite numbers.", paramName);
            }
        }
    }
}
