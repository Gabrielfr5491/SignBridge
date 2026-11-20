using System.Numerics;
using FsCheck.Xunit;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Geometry;

public sealed class BiomechanicalTutorEvaluatorTests
{
    private const float IdentityToleranceDegrees = 1e-3f;

    [Fact]
    public void ComputeAngularErrorDegrees_IdentityAndAntipodalQuaternions_ReturnZeroWithinTolerance()
    {
        Quaternion[] samples =
        [
            Quaternion.Identity,
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.75f),
            Quaternion.CreateFromYawPitchRoll(1.1f, -0.45f, 2.2f),
            new Quaternion(2f, -4f, 6f, 8f), // non-unit scaled quaternion
        ];

        foreach (Quaternion q in samples)
        {
            float selfError = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q, q);
            float antipodalError = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q, -q);

            selfError.Should().BeInRange(0f, IdentityToleranceDegrees);
            antipodalError.Should().BeInRange(0f, IdentityToleranceDegrees);
        }
    }

    [Fact]
    public void ComputeAngularErrorDegrees_IsSymmetricAndStrictlyMonotonicAroundFixedAxis()
    {
        Quaternion baseline = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.4f);
        float[] testAnglesDeg = [0f, 10f, 20f, 45f, 90f, 150f, 180f];
        float previousError = -1f;

        foreach (float angleDeg in testAnglesDeg)
        {
            Quaternion delta = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angleDeg * (MathF.PI / 180f));
            Quaternion rotated = Quaternion.Multiply(baseline, delta);

            float forwardError = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(baseline, rotated);
            float reverseError = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(rotated, baseline);

            forwardError.Should().BeApproximately(angleDeg, 1e-2f);
            reverseError.Should().BeApproximately(forwardError, 1e-3f);
            forwardError.Should().BeGreaterThan(previousError);
            previousError = forwardError;
        }
    }

    [Theory]
    [InlineData(0.0f, TutorErrorBand.Green, TutorPalette.GreenHex)]
    [InlineData(14.99f, TutorErrorBand.Green, TutorPalette.GreenHex)]
    [InlineData(15.00f, TutorErrorBand.Amber, TutorPalette.AmberHex)]
    [InlineData(25.00f, TutorErrorBand.Amber, TutorPalette.AmberHex)]
    [InlineData(25.01f, TutorErrorBand.Red, TutorPalette.RedHex)]
    public void ClassifyBand_ExactThresholds_MapToExpectedBandAndHex(
        float angularErrorDegrees,
        TutorErrorBand expectedBand,
        string expectedHex)
    {
        TutorErrorBand band = BiomechanicalTutorEvaluator.ClassifyBand(angularErrorDegrees);
        band.Should().Be(expectedBand);
        BiomechanicalTutorEvaluator.GetBandColorHex(band).Should().Be(expectedHex);
    }

    [Theory]
    [InlineData(0.0f, TutorErrorBand.Green, TutorPalette.GreenHex, false)]
    [InlineData(14.9f, TutorErrorBand.Green, TutorPalette.GreenHex, false)]
    [InlineData(15.1f, TutorErrorBand.Amber, TutorPalette.AmberHex, false)]
    [InlineData(24.9f, TutorErrorBand.Amber, TutorPalette.AmberHex, false)]
    [InlineData(25.1f, TutorErrorBand.Red, TutorPalette.RedHex, true)]
    public void EvaluateJoint_ColorBandRanges_ProduceExpectedBandHexAndOptionalHint(
        float angleDegrees,
        TutorErrorBand expectedBand,
        string expectedHex,
        bool expectHint)
    {
        Quaternion target = Quaternion.Identity;
        Quaternion student = Quaternion.CreateFromAxisAngle(Vector3.UnitX, angleDegrees * (MathF.PI / 180f));

        JointEvaluationResult result = BiomechanicalTutorEvaluator.EvaluateJoint(
            "RightIndexProximal",
            student,
            target);

        result.JointName.Should().Be("RightIndexProximal");
        result.AngularErrorDegrees.Should().BeApproximately(angleDegrees, 1e-2f);
        result.Band.Should().Be(expectedBand);
        result.ColorHex.Should().Be(expectedHex);

        if (expectHint)
        {
            result.Hint.Should().NotBeNullOrWhiteSpace();
            result.Hint.Should().Contain("RightIndexProximal");
        }
        else
        {
            result.Hint.Should().BeNull();
        }
    }

    [Fact]
    public void EvaluatePose_ComputesAggregatesAndSupportsLeftHandedMirroring()
    {
        Quaternion targetRightIndex = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 40f * (MathF.PI / 180f));
        Quaternion targetRightThumb = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 10f * (MathF.PI / 180f));

        Dictionary<string, Quaternion> targetPose = new()
        {
            ["RightIndexProximal"] = targetRightIndex,
            ["RightThumbProximal"] = targetRightThumb,
        };

        // Right-handed student misses RightIndexProximal by ~30 deg (Red) and matches RightThumbProximal (Green)
        Dictionary<string, Quaternion> rightHandedStudent = new()
        {
            ["RightIndexProximal"] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 10f * (MathF.PI / 180f)),
            ["RightThumbProximal"] = targetRightThumb,
        };

        PoseEvaluationResult rightResult = BiomechanicalTutorEvaluator.EvaluatePose(
            rightHandedStudent,
            targetPose,
            mirrorTargetForLeftHanded: false);

        rightResult.Joints.Should().HaveCount(2);
        rightResult.WorstJointName.Should().Be("RightIndexProximal");
        rightResult.MaxErrorDegrees.Should().BeApproximately(30f, 1e-2f);
        rightResult.AverageErrorDegrees.Should().BeApproximately(15f, 1e-2f);
        rightResult.OverallBand.Should().Be(TutorErrorBand.Red);
        rightResult.OverallColorHex.Should().Be(TutorPalette.RedHex);

        // Left-handed student mirrors across sagittal plane on Left* joints -> 0.0 deg Green match
        Dictionary<string, Quaternion> leftHandedStudent = new()
        {
            ["LeftIndexProximal"] = CoordinateAxisConverter.MirrorHorizontal(targetRightIndex),
            ["LeftThumbProximal"] = CoordinateAxisConverter.MirrorHorizontal(targetRightThumb),
        };

        PoseEvaluationResult leftResult = BiomechanicalTutorEvaluator.EvaluatePose(
            leftHandedStudent,
            targetPose,
            mirrorTargetForLeftHanded: true);

        leftResult.MaxErrorDegrees.Should().BeLessThan(IdentityToleranceDegrees);
        leftResult.OverallBand.Should().Be(TutorErrorBand.Green);
        leftResult.OverallColorHex.Should().Be(TutorPalette.GreenHex);
    }

    [Fact]
    public void Evaluator_InvalidInputsAndMissingJoints_ThrowAppropriateExceptions()
    {
        Action zeroQuat = () => BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(default, Quaternion.Identity);
        Action nanError = () => BiomechanicalTutorEvaluator.ClassifyBand(-0.1f);
        Action unknownBand = () => BiomechanicalTutorEvaluator.GetBandColorHex((TutorErrorBand)99);
        Action blankJoint = () => BiomechanicalTutorEvaluator.EvaluateJoint(" ", Quaternion.Identity, Quaternion.Identity);
        Action emptyTargets = () => BiomechanicalTutorEvaluator.EvaluatePose(
            new Dictionary<string, Quaternion>(),
            new Dictionary<string, Quaternion>());
        Action missingJoint = () => BiomechanicalTutorEvaluator.EvaluatePose(
            new Dictionary<string, Quaternion>(),
            new Dictionary<string, Quaternion> { ["LeftWrist"] = Quaternion.Identity });

        zeroQuat.Should().Throw<ArgumentException>();
        nanError.Should().Throw<ArgumentOutOfRangeException>();
        unknownBand.Should().Throw<ArgumentOutOfRangeException>();
        blankJoint.Should().Throw<ArgumentException>();
        emptyTargets.Should().Throw<ArgumentException>();
        missingJoint.Should().Throw<KeyNotFoundException>();
    }

    [Property(MaxTest = 200)]
    public void Property_AngularErrorSatisfiesMetricAndAntipodalAxioms(
        short x1,
        short y1,
        short z1,
        short w1,
        short x2,
        short y2,
        short z2,
        short w2,
        short x3,
        short y3,
        short z3,
        short w3)
    {
        Quaternion q1 = ToUnitQuaternion(x1, y1, z1, w1);
        Quaternion q2 = ToUnitQuaternion(x2, y2, z2, w2);
        Quaternion q3 = ToUnitQuaternion(x3, y3, z3, w3);

        float self = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q1, q1);
        float antipodal = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q1, -q1);
        float d12 = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q1, q2);
        float d21 = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q2, q1);
        float d23 = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q2, q3);
        float d13 = BiomechanicalTutorEvaluator.ComputeAngularErrorDegrees(q1, q3);

        Assert.InRange(self, 0f, IdentityToleranceDegrees);
        Assert.InRange(antipodal, 0f, IdentityToleranceDegrees);
        Assert.InRange(d12, 0f, 180.001f);
        Assert.True(MathF.Abs(d12 - d21) <= IdentityToleranceDegrees);
        Assert.True(d13 <= d12 + d23 + 1e-2f);
    }

    private static Quaternion ToUnitQuaternion(short x, short y, short z, short w)
    {
        float safeW = (x == 0 && y == 0 && z == 0 && w == 0) ? 1.0f : w / 1000f;
        return Quaternion.Normalize(new Quaternion(x / 1000f, y / 1000f, z / 1000f, safeW));
    }
}
