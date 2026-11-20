using System.Numerics;
using SignBridge.Core.Geometry;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Tests.Rigging3D;

public sealed class BoneKinematicsCalculatorTests
{
    [Fact]
    public void JointAngleLimits_ClampsElbowAndFingerHyperextensionAndOverflexion()
    {
        Quaternion hyperextendedElbow = JointAngleLimits.CreateFromEulerDegrees(-35f, 0f, 0f);
        Quaternion clampedElbow = JointAngleLimits.ClampQuaternion(HumanoidBoneNames.LeftForeArm, hyperextendedElbow);
        (float pitch, _, _) = JointAngleLimits.ToEulerDegrees(clampedElbow);
        pitch.Should().BeApproximately(0f, 1e-2f);

        Quaternion overflexedDip = JointAngleLimits.CreateFromEulerDegrees(125f, 20f, 0f);
        Quaternion clampedDip = JointAngleLimits.ClampQuaternion("RightHandIndex3", overflexedDip);
        (float dipPitch, float dipYaw, _) = JointAngleLimits.ToEulerDegrees(clampedDip);
        dipPitch.Should().BeApproximately(80f, 1e-2f);
        MathF.Abs(dipYaw).Should().BeLessThanOrEqualTo(5.05f);

        // Idempotence: already-valid joint rotation remains identical
        Quaternion validPip = JointAngleLimits.CreateFromEulerDegrees(65f, 0f, 0f);
        Quaternion reClamped = JointAngleLimits.ClampQuaternion("LeftHandMiddle2", validPip);
        BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(validPip, reClamped).Should().BeLessThan(1e-3f);
    }

    [Fact]
    public void ComputeHandBones_FlatExtendedHand_Produces15NearIdentityUnitQuaternions()
    {
        Vector3[] flatHand = CreateFlatOpenHand();

        IReadOnlyDictionary<string, Quaternion> left = BoneKinematicsCalculator.ComputeHandBones(flatHand, isLeftHand: true);
        IReadOnlyDictionary<string, Quaternion> right = BoneKinematicsCalculator.ComputeHandBones(flatHand, isLeftHand: false);

        left.Should().HaveCount(15);
        right.Should().HaveCount(15);

        foreach (string expectedBone in HumanoidBoneNames.LeftHandBoneNames)
        {
            left.Should().ContainKey(expectedBone);
            Quaternion q = left[expectedBone];
            q.Length().Should().BeApproximately(1.0f, 1e-4f);
            BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q, Quaternion.Identity).Should().BeLessThan(1e-2f);
        }

        foreach (string expectedBone in HumanoidBoneNames.RightHandBoneNames)
        {
            right.Should().ContainKey(expectedBone);
        }
    }

    [Fact]
    public void ComputeHandBones_BentIndexFinger_AppliesAnatomicalClampingAtDipAndPip()
    {
        Vector3[] bentHand = CreateFlatOpenHand();
        // Keep Index MCP (5) at (0.02, 0.08, 0), PIP (6) along +Y at (0.02, 0.12, 0),
        // bend DIP (7) 90 degrees toward +Z, and bend TIP (8) another 90 degrees downward (-Y)
        bentHand[5] = new Vector3(0.02f, 0.08f, 0.00f);
        bentHand[6] = new Vector3(0.02f, 0.12f, 0.00f);
        bentHand[7] = new Vector3(0.02f, 0.12f, 0.04f);
        bentHand[8] = new Vector3(0.02f, 0.09f, 0.04f);

        IReadOnlyDictionary<string, Quaternion> unclamped = BoneKinematicsCalculator.ComputeHandBones(
            bentHand,
            isLeftHand: false,
            applyAnatomicalClamping: false);
        IReadOnlyDictionary<string, Quaternion> clamped = BoneKinematicsCalculator.ComputeHandBones(
            bentHand,
            isLeftHand: false,
            applyAnatomicalClamping: true);

        float unclampedPipDeg = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(
            unclamped["RightHandIndex2"],
            Quaternion.Identity);
        float unclampedDipDeg = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(
            unclamped["RightHandIndex3"],
            Quaternion.Identity);
        float clampedDipDeg = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(
            clamped["RightHandIndex3"],
            Quaternion.Identity);

        unclampedPipDeg.Should().BeApproximately(90f, 0.5f);
        unclampedDipDeg.Should().BeApproximately(90f, 0.5f);
        clampedDipDeg.Should().BeApproximately(80f, 0.5f);
    }

    [Fact]
    public void ComputeFromLandmarks_FullUpperBodyPose_ComputesArmsAndBothHandsAndValidatesInputs()
    {
        Vector3[] pose = new Vector3[33];
        pose[11] = new Vector3(-0.5f, 0.0f, 0.0f); // LeftShoulder
        pose[12] = new Vector3(0.5f, 0.0f, 0.0f);  // RightShoulder
        pose[13] = new Vector3(-0.7f, -0.5f, 0.1f); // LeftElbow
        pose[14] = new Vector3(0.7f, -0.4f, 0.3f);  // RightElbow
        pose[15] = new Vector3(-0.6f, -0.2f, 0.5f); // LeftWrist
        pose[16] = new Vector3(0.6f, 0.1f, 0.7f);   // RightWrist

        Vector3[] leftHand = CreateFlatOpenHand();
        Vector3[] rightHand = CreateFlatOpenHand();

        IReadOnlyDictionary<string, Quaternion> bones = BoneKinematicsCalculator.ComputeFromLandmarks(
            pose,
            leftHand,
            rightHand);

        bones.Should().ContainKeys(
            HumanoidBoneNames.LeftArm,
            HumanoidBoneNames.LeftForeArm,
            HumanoidBoneNames.LeftHand,
            HumanoidBoneNames.RightArm,
            HumanoidBoneNames.RightForeArm,
            HumanoidBoneNames.RightHand);
        bones.Count.Should().Be(36); // 3 left arm + 3 right arm + 15 left hand + 15 right hand

        Action shortHand = () => BoneKinematicsCalculator.ComputeHandBones(new Vector3[10], isLeftHand: true);
        Action nanLandmark = () =>
        {
            Vector3[] invalid = CreateFlatOpenHand();
            invalid[0] = new Vector3(float.NaN, 0f, 0f);
            BoneKinematicsCalculator.ComputeHandBones(invalid, isLeftHand: true);
        };

        shortHand.Should().Throw<ArgumentException>();
        nanLandmark.Should().Throw<ArgumentException>();
    }

    private static Vector3[] CreateFlatOpenHand()
    {
        Vector3[] hand = new Vector3[21];
        hand[0] = Vector3.Zero;

        // Straight +Y fingers so all consecutive segment vectors match (+Y -> zero bend)
        for (int finger = 0; finger < 5; finger++)
        {
            int baseIdx = 1 + (finger * 4);
            hand[baseIdx + 0] = new Vector3(0f, 0.06f, 0f);
            hand[baseIdx + 1] = new Vector3(0f, 0.10f, 0f);
            hand[baseIdx + 2] = new Vector3(0f, 0.13f, 0f);
            hand[baseIdx + 3] = new Vector3(0f, 0.16f, 0f);
        }

        return hand;
    }
}
