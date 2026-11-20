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

    private static readonly string[] FingerNames = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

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
        Vector3 upperArmVec = elbow - shoulder;
        Vector3 foreArmVec = wrist - elbow;

        Quaternion armRot = upperArmVec.LengthSquared() > MinimumBoneLength * MinimumBoneLength
            ? FromToRotation(neutralUpperArmDir, upperArmVec)
            : Quaternion.Identity;

        Quaternion foreArmRot = ComputeBendQuaternion(upperArmVec, foreArmVec);

        Quaternion handRot = Quaternion.Identity;
        if (!handLandmarks.IsEmpty)
        {
            Vector3 palmAxis = handLandmarks[9] - handLandmarks[0];
            if (foreArmVec.LengthSquared() > MinimumBoneLength * MinimumBoneLength
                && palmAxis.LengthSquared() > MinimumBoneLength * MinimumBoneLength)
            {
                handRot = FromToRotation(foreArmVec, palmAxis);
            }
        }

        target[armBone] = applyClamping ? JointAngleLimits.ClampQuaternion(armBone, armRot) : armRot;
        target[foreArmBone] = applyClamping ? JointAngleLimits.ClampQuaternion(foreArmBone, foreArmRot) : foreArmRot;
        target[handBone] = applyClamping ? JointAngleLimits.ClampQuaternion(handBone, handRot) : handRot;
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
