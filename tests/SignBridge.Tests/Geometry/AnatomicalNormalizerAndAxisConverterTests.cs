using System.Numerics;
using FsCheck.Xunit;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Geometry;

public sealed class AnatomicalNormalizerAndAxisConverterTests
{
    private const float Tolerance = 1e-4f;

    [Fact]
    public void MediaPipeToGltf_KnownSyntheticPoses_TransformsToRightHandedYUpZForward()
    {
        Vector3 raisedArmMp = new(0.12f, -0.55f, 0.05f);
        Vector3 forwardHandMp = new(-0.08f, 0.10f, -0.45f);

        Vector3 raisedArmGltf = CoordinateAxisConverter.MediaPipeToGltf(raisedArmMp);
        Vector3 forwardHandGltf = CoordinateAxisConverter.MediaPipeToGltf(forwardHandMp);

        raisedArmGltf.X.Should().BeApproximately(0.12f, Tolerance);
        raisedArmGltf.Y.Should().BeApproximately(0.55f, Tolerance);
        raisedArmGltf.Z.Should().BeApproximately(-0.05f, Tolerance);

        forwardHandGltf.X.Should().BeApproximately(-0.08f, Tolerance);
        forwardHandGltf.Y.Should().BeApproximately(-0.10f, Tolerance);
        forwardHandGltf.Z.Should().BeApproximately(0.45f, Tolerance);

        CoordinateAxisConverter.MediaPipeToGltfMatrix.GetDeterminant().Should().BeApproximately(1.0f, 1e-6f);
        Vector3 transformedViaMatrix = Vector3.Transform(forwardHandMp, CoordinateAxisConverter.MediaPipeToGltfMatrix);
        Vector3.Distance(transformedViaMatrix, forwardHandGltf).Should().BeLessThan(1e-6f);
        Vector3.Distance(CoordinateAxisConverter.GltfToMediaPipe(forwardHandGltf), forwardHandMp).Should().BeLessThan(1e-6f);
    }

    [Fact]
    public void MediaPipeToGltf_BatchSpan_TransformsAllPointsAndRejectsUndersizedDestination()
    {
        Vector3[] source =
        [
            new(0.1f, -0.2f, -0.3f),
            new(-0.4f, 0.5f, 0.6f),
        ];
        Vector3[] destination = new Vector3[2];

        CoordinateAxisConverter.MediaPipeToGltf(source, destination);

        destination[0].Should().Be(new Vector3(0.1f, 0.2f, 0.3f));
        destination[1].Should().Be(new Vector3(-0.4f, -0.5f, -0.6f));

        Vector3[] tooSmall = new Vector3[1];
        Action act = () => CoordinateAxisConverter.MediaPipeToGltf(source, tooSmall);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MirrorHorizontal_PreservesMirroredVectorRotationRelationship()
    {
        Vector3 point = new(0.35f, 0.40f, -0.25f);
        Vector3 mirroredPoint = CoordinateAxisConverter.MirrorHorizontal(point);
        mirroredPoint.Should().Be(new Vector3(-0.35f, 0.40f, -0.25f));

        Quaternion rotation = Quaternion.CreateFromYawPitchRoll(0.6f, -0.35f, 0.8f);
        Quaternion mirroredRotation = CoordinateAxisConverter.MirrorHorizontal(rotation);

        Vector3 rotatedOriginal = Vector3.Transform(point, rotation);
        Vector3 rotatedMirrored = Vector3.Transform(mirroredPoint, mirroredRotation);

        Vector3.Distance(rotatedMirrored, CoordinateAxisConverter.MirrorHorizontal(rotatedOriginal))
            .Should().BeLessThan(1e-5f);
    }

    [Fact]
    public void MirrorHorizontal_InvalidQuaternion_ThrowsArgumentException()
    {
        Action zeroAct = () => CoordinateAxisConverter.MirrorHorizontal(default(Quaternion));
        zeroAct.Should().Throw<ArgumentException>();

        Action nanAct = () => CoordinateAxisConverter.MirrorHorizontal(new Quaternion(float.NaN, 0f, 0f, 1f));
        nanAct.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void NormalizePoint_SyntheticPose_Scale2xAndTranslation_IsStrictlyInvariant()
    {
        Vector3 leftShoulder = new(-0.20f, 0.40f, 0.05f);
        Vector3 rightShoulder = new(0.20f, 0.40f, 0.05f);
        Vector3 hand = new(0.10f, 0.80f, 0.45f);

        Vector3 origin = AnatomicalNormalizer.ComputeOrigin(leftShoulder, rightShoulder);
        float span = AnatomicalNormalizer.ComputeShoulderSpan(leftShoulder, rightShoulder);
        origin.Should().Be(new Vector3(0f, 0.40f, 0.05f));
        span.Should().BeApproximately(0.40f, Tolerance);

        Vector3 normBase = AnatomicalNormalizer.NormalizePoint(hand, leftShoulder, rightShoulder);
        Vector3 normLeft = AnatomicalNormalizer.NormalizePoint(leftShoulder, leftShoulder, rightShoulder);
        Vector3 normRight = AnatomicalNormalizer.NormalizePoint(rightShoulder, leftShoulder, rightShoulder);

        Vector3.Distance(normLeft, new Vector3(-0.5f, 0f, 0f)).Should().BeLessThan(Tolerance);
        Vector3.Distance(normRight, new Vector3(0.5f, 0f, 0f)).Should().BeLessThan(Tolerance);
        Vector3.Distance(normBase, new Vector3(0.25f, 1.0f, 1.0f)).Should().BeLessThan(Tolerance);

        Vector3 offset = new(1.75f, -0.90f, 2.30f);
        const float scale = 2.0f;

        Vector3 scaledLeft = (leftShoulder * scale) + offset;
        Vector3 scaledRight = (rightShoulder * scale) + offset;
        Vector3 scaledHand = (hand * scale) + offset;

        Vector3 normScaled = AnatomicalNormalizer.NormalizePoint(scaledHand, scaledLeft, scaledRight);
        Vector3.Distance(normScaled, normBase).Should().BeLessThan(Tolerance);
    }

    [Fact]
    public void NormalizePoint_DegenerateShoulderSpan_ThrowsArgumentException()
    {
        Vector3 leftShoulder = new(0.1f, 0.2f, 0.3f);
        Vector3 almostIdentical = new(0.1f + 1e-5f, 0.2f, 0.3f);
        Vector3 point = new(0.5f, 0.6f, 0.7f);

        Action act = () => AnatomicalNormalizer.NormalizePoint(point, leftShoulder, almostIdentical);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void NormalizePoints_AndFlatMediaPipePose_WorkEndToEndAndValidateLength()
    {
        Vector3 leftShoulder = new(-0.2f, 0f, 0f);
        Vector3 rightShoulder = new(0.2f, 0f, 0f);
        Vector3[] points = [leftShoulder, rightShoulder, new(0f, 0.4f, 0.4f)];
        Vector3[] normalized = new Vector3[3];

        AnatomicalNormalizer.NormalizePoints(points, leftShoulder, rightShoulder, normalized);
        normalized[0].Should().Be(new Vector3(-0.5f, 0f, 0f));
        normalized[2].Should().Be(new Vector3(0f, 1.0f, 1.0f));

        Vector3[] tooSmall = new Vector3[2];
        Action smallAct = () => AnatomicalNormalizer.NormalizePoints(points, leftShoulder, rightShoulder, tooSmall);
        smallAct.Should().Throw<ArgumentException>();

        float[] flatPose = new float[33 * 3];
        // MediaPipe index 11 (left shoulder) and index 12 (right shoulder) in meters
        flatPose[(AnatomicalNormalizer.LeftShoulderPoseIndex * 3) + 0] = -0.20f;
        flatPose[(AnatomicalNormalizer.LeftShoulderPoseIndex * 3) + 1] = -0.10f;
        flatPose[(AnatomicalNormalizer.LeftShoulderPoseIndex * 3) + 2] = 0.00f;
        flatPose[(AnatomicalNormalizer.RightShoulderPoseIndex * 3) + 0] = 0.20f;
        flatPose[(AnatomicalNormalizer.RightShoulderPoseIndex * 3) + 1] = -0.10f;
        flatPose[(AnatomicalNormalizer.RightShoulderPoseIndex * 3) + 2] = 0.00f;
        // Wrist index 16: 0.4m forward (-Z in MediaPipe) and 0.4m up (-Y in MediaPipe) relative to shoulders
        flatPose[(16 * 3) + 0] = 0.20f;
        flatPose[(16 * 3) + 1] = -0.50f;
        flatPose[(16 * 3) + 2] = -0.40f;

        Vector3[] poseGltf = AnatomicalNormalizer.NormalizeFlatMediaPipePoseToGltf(flatPose);
        poseGltf.Should().HaveCount(33);
        Vector3.Distance(poseGltf[11], new Vector3(-0.5f, 0f, 0f)).Should().BeLessThan(Tolerance);
        Vector3.Distance(poseGltf[12], new Vector3(0.5f, 0f, 0f)).Should().BeLessThan(Tolerance);
        Vector3.Distance(poseGltf[16], new Vector3(0.5f, 1.0f, 1.0f)).Should().BeLessThan(Tolerance);

        Action shortAct = () => AnatomicalNormalizer.NormalizeFlatMediaPipePoseToGltf(new float[10]);
        shortAct.Should().Throw<ArgumentException>();

        Action nonDivisibleAct = () => AnatomicalNormalizer.NormalizeFlatMediaPipePoseToGltf(new float[40]);
        nonDivisibleAct.Should().Throw<ArgumentException>();
    }

    [Property(MaxTest = 200)]
    public void Property_NormalizationIsInvariantUnderUniformScaleAndTranslation(
        short px,
        short py,
        short pz,
        short dx,
        short dy,
        short dz,
        ushort rawScale,
        short tx,
        short ty,
        short tz)
    {
        Vector3 leftShoulder = new(-0.20f, 0.10f, 0.05f);
        Vector3 delta = new(
            0.25f + (Math.Abs((int)dx) % 500) / 1000f,
            (dy % 300) / 1000f,
            (dz % 300) / 1000f);
        Vector3 rightShoulder = leftShoulder + delta;
        Vector3 point = new(px / 2000f, py / 2000f, pz / 2000f);

        float scale = 0.25f + (rawScale % 500) / 100f;
        Vector3 translation = new(tx / 2000f, ty / 2000f, tz / 2000f);

        Vector3 baseline = AnatomicalNormalizer.NormalizePoint(point, leftShoulder, rightShoulder);
        Vector3 transformed = AnatomicalNormalizer.NormalizePoint(
            (point * scale) + translation,
            (leftShoulder * scale) + translation,
            (rightShoulder * scale) + translation);

        float error = Vector3.Distance(baseline, transformed);
        Assert.True(error < 1e-3f, $"Expected affine invariance error < 1e-3, got {error}");

        Vector3 normLeft = AnatomicalNormalizer.NormalizePoint(leftShoulder, leftShoulder, rightShoulder);
        Vector3 normRight = AnatomicalNormalizer.NormalizePoint(rightShoulder, leftShoulder, rightShoulder);
        float shoulderDistance = Vector3.Distance(normLeft, normRight);
        Assert.InRange(shoulderDistance, 1.0f - 1e-4f, 1.0f + 1e-4f);
    }
}

