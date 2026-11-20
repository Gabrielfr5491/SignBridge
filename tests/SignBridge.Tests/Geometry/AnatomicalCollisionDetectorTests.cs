using System.Numerics;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Geometry;

public sealed class AnatomicalCollisionDetectorTests
{
    private const float BoundaryEpsilon = 0.01f;

    [Fact]
    public void Options_DefaultsAndValidation_EnforcePositiveRadiiAndValidPainThreshold()
    {
        AnatomicalCollisionOptions defaults = AnatomicalCollisionOptions.Default;
        defaults.HeadRadius.Should().Be(0.35f);
        defaults.LeftChestRadius.Should().Be(0.30f);
        defaults.RightChestRadius.Should().Be(0.30f);
        defaults.AbdomenRadius.Should().Be(0.35f);
        defaults.PainAlertThreshold.Should().Be(0.45f);

        Action badRadius = () => (defaults with { HeadRadius = 0f }).Validate();
        Action badThresholdZero = () => (defaults with { PainAlertThreshold = 0f }).Validate();
        Action badThresholdAboveOne = () => (defaults with { PainAlertThreshold = 1.01f }).Validate();

        badRadius.Should().Throw<ArgumentOutOfRangeException>();
        badThresholdZero.Should().Throw<ArgumentOutOfRangeException>();
        badThresholdAboveOne.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(AnatomicalRegion.Head, 0f, 1f, 0f)]
    [InlineData(AnatomicalRegion.LeftChest, -1f, 0f, 0f)]
    [InlineData(AnatomicalRegion.RightChest, 1f, 0f, 0f)]
    [InlineData(AnatomicalRegion.Abdomen, 0f, -1f, 0f)]
    public void DetectRegion_BoundaryDistances_ClassifyInsideOnBoundaryAndOutsideCorrectly(
        AnatomicalRegion region,
        float dirX,
        float dirY,
        float dirZ)
    {
        var detector = new AnatomicalCollisionDetector();
        AnatomicalBodyAnchors anchors = AnatomicalBodyAnchors.Default;
        AnatomicalCollisionOptions options = AnatomicalCollisionOptions.Default;

        (Vector3 center, float radius) = region switch
        {
            AnatomicalRegion.Head => (anchors.HeadCenter, options.HeadRadius),
            AnatomicalRegion.LeftChest => (anchors.LeftChestCenter, options.LeftChestRadius),
            AnatomicalRegion.RightChest => (anchors.RightChestCenter, options.RightChestRadius),
            AnatomicalRegion.Abdomen => (anchors.AbdomenCenter, options.AbdomenRadius),
            _ => throw new ArgumentOutOfRangeException(nameof(region)),
        };

        Vector3 unitOutward = Vector3.Normalize(new Vector3(dirX, dirY, dirZ));

        AnatomicalCollisionResult inside = detector.DetectRegion(center + (unitOutward * (radius - BoundaryEpsilon)));
        inside.IsColliding.Should().BeTrue();
        inside.Region.Should().Be(region);

        AnatomicalCollisionResult onBoundary = detector.DetectRegion(center + (unitOutward * radius));
        onBoundary.IsColliding.Should().BeTrue();
        onBoundary.Region.Should().Be(region);
        onBoundary.Distance.Should().BeApproximately(radius, 1e-4f);

        AnatomicalCollisionResult outside = detector.DetectRegion(center + (unitOutward * (radius + BoundaryEpsilon)));
        outside.IsColliding.Should().BeFalse();
        outside.Region.Should().Be(AnatomicalRegion.None);
    }

    [Fact]
    public void DetectRegion_OverlappingRegions_PicksRegionWithSmallestNormalizedDistance()
    {
        var options = new AnatomicalCollisionOptions(
            HeadRadius: 0.35f,
            LeftChestRadius: 0.40f,
            RightChestRadius: 0.40f,
            AbdomenRadius: 0.35f,
            PainAlertThreshold: 0.45f);
        var detector = new AnatomicalCollisionDetector(options);
        AnatomicalBodyAnchors anchors = AnatomicalBodyAnchors.Default;

        // Place hand slightly toward LeftChest from chest midpoint so LeftChest wins by normalized ratio
        Vector3 handNearLeft = anchors.LeftChestCenter + new Vector3(0.10f, 0f, 0f);
        AnatomicalCollisionResult result = detector.DetectRegion(handNearLeft, anchors);

        result.IsColliding.Should().BeTrue();
        result.Region.Should().Be(AnatomicalRegion.LeftChest);
    }

    [Fact]
    public void FromNormalizedPose_ProducesConsistentTorsoAndHeadAnchors()
    {
        AnatomicalBodyAnchors anchors = AnatomicalBodyAnchors.FromNormalizedPose(
            head: new Vector3(0f, 0.72f, 0.04f),
            leftShoulder: new Vector3(-0.5f, 0f, 0f),
            rightShoulder: new Vector3(0.5f, 0f, 0f),
            leftHip: new Vector3(-0.35f, -1.2f, 0f),
            rightHip: new Vector3(0.35f, -1.2f, 0f));

        anchors.HeadCenter.Y.Should().BeGreaterThan(0f);
        anchors.LeftChestCenter.X.Should().BeLessThan(0f);
        anchors.RightChestCenter.X.Should().BeGreaterThan(0f);
        anchors.LeftChestCenter.Y.Should().BeLessThan(0f);
        anchors.AbdomenCenter.Y.Should().BeLessThan(anchors.LeftChestCenter.Y);
    }

    [Fact]
    public void ComputePainScore_WeightsBlendshapesAndClampsUnsafeChannels()
    {
        FacialPainBlendshapes neutral = FacialPainBlendshapes.FromAverages(0f, 0f, 0f);
        FacialPainBlendshapes maximal = FacialPainBlendshapes.FromAverages(1f, 1f, 1f);
        FacialPainBlendshapes mixed = new(
            BrowDownLeft: 0.8f,
            BrowDownRight: 0.6f,
            EyeSquintLeft: 0.5f,
            EyeSquintRight: 0.5f,
            MouthStretchLeft: 0.4f,
            MouthStretchRight: 0.4f);
        FacialPainBlendshapes unsafeValues = new(
            BrowDownLeft: 1.8f,
            BrowDownRight: -0.5f,
            EyeSquintLeft: float.NaN,
            EyeSquintRight: 0.5f,
            MouthStretchLeft: float.PositiveInfinity,
            MouthStretchRight: 0.4f);

        AnatomicalCollisionDetector.ComputePainScore(neutral).Should().Be(0f);
        AnatomicalCollisionDetector.ComputePainScore(maximal).Should().Be(1f);

        // 0.40 * 0.7 + 0.35 * 0.5 + 0.25 * 0.4 = 0.28 + 0.175 + 0.10 = 0.555
        AnatomicalCollisionDetector.ComputePainScore(mixed).Should().BeApproximately(0.555f, 1e-4f);

        // Clamped: BrowDown avg = (1 + 0)/2 = 0.5, EyeSquint avg = (0 + 0.5)/2 = 0.25, MouthStretch avg = (0 + 0.4)/2 = 0.20
        // Score = 0.40 * 0.5 + 0.35 * 0.25 + 0.25 * 0.20 = 0.20 + 0.0875 + 0.05 = 0.3375
        AnatomicalCollisionDetector.ComputePainScore(unsafeValues).Should().BeApproximately(0.3375f, 1e-4f);
    }

    [Fact]
    public void EvaluateTriageSupport_EnforcesPainThresholdAndPermanentNonDiagnosisDisclaimer()
    {
        var detector = new AnatomicalCollisionDetector();
        Vector3 leftChestHand = AnatomicalBodyAnchors.Default.LeftChestCenter;

        FacialPainBlendshapes exactThresholdPain = FacialPainBlendshapes.FromAverages(0.45f, 0.45f, 0.45f);
        FacialPainBlendshapes justBelowThresholdPain = FacialPainBlendshapes.FromAverages(0.449f, 0.449f, 0.449f);

        MedicalTriageEvaluation triggered = detector.EvaluateTriageSupport(leftChestHand, exactThresholdPain);
        triggered.ShouldAlert.Should().BeTrue();
        triggered.Collision.Region.Should().Be(AnatomicalRegion.LeftChest);
        triggered.PainScore.Should().BeApproximately(0.45f, 1e-4f);
        triggered.RequiresHumanConfirmation.Should().BeTrue();
        triggered.Disclaimer.Should().Contain("não realiza diagnóstico");
        triggered.SuggestedPrompt.Should().Contain("dor torácica esquerda");
        triggered.SuggestedPrompt.Should().Contain("confirmar com o paciente");

        MedicalTriageEvaluation belowThreshold = detector.EvaluateTriageSupport(leftChestHand, justBelowThresholdPain);
        belowThreshold.ShouldAlert.Should().BeFalse();
        belowThreshold.RequiresHumanConfirmation.Should().BeTrue();
        belowThreshold.Disclaimer.Should().Contain("não realiza diagnóstico");
        belowThreshold.SuggestedPrompt.Should().BeNull();

        MedicalTriageEvaluation farAway = detector.EvaluateTriageSupport(
            new Vector3(5f, 5f, 5f),
            FacialPainBlendshapes.FromAverages(1f, 1f, 1f));
        farAway.ShouldAlert.Should().BeFalse();
        farAway.Collision.Region.Should().Be(AnatomicalRegion.None);
        farAway.SuggestedPrompt.Should().BeNull();
    }

    [Theory]
    [InlineData(AnatomicalRegion.Head, "cabeça")]
    [InlineData(AnatomicalRegion.LeftChest, "torácica esquerda")]
    [InlineData(AnatomicalRegion.RightChest, "torácica direita")]
    [InlineData(AnatomicalRegion.Abdomen, "abdominal")]
    public void EvaluateTriageSupport_AllRegions_GenerateExpectedSupportPrompts(
        AnatomicalRegion region,
        string expectedFragment)
    {
        var detector = new AnatomicalCollisionDetector();
        AnatomicalBodyAnchors anchors = AnatomicalBodyAnchors.Default;
        Vector3 targetCenter = region switch
        {
            AnatomicalRegion.Head => anchors.HeadCenter,
            AnatomicalRegion.LeftChest => anchors.LeftChestCenter,
            AnatomicalRegion.RightChest => anchors.RightChestCenter,
            AnatomicalRegion.Abdomen => anchors.AbdomenCenter,
            _ => throw new ArgumentOutOfRangeException(nameof(region)),
        };

        MedicalTriageEvaluation evaluation = detector.EvaluateTriageSupport(
            targetCenter,
            FacialPainBlendshapes.FromAverages(0.8f, 0.8f, 0.8f),
            anchors);

        evaluation.ShouldAlert.Should().BeTrue();
        evaluation.Collision.Region.Should().Be(region);
        evaluation.SuggestedPrompt.Should().Contain(expectedFragment);
    }

    [Fact]
    public void DetectRegion_NonFiniteHandPosition_ThrowsArgumentException()
    {
        var detector = new AnatomicalCollisionDetector();
        Action act = () => detector.DetectRegion(new Vector3(float.NaN, 0f, 0f));
        act.Should().Throw<ArgumentException>();
    }
}

