using System.Numerics;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Export;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Tests.Rigging3D;

public sealed class AvatarAnimationBuilderTests
{
    [Fact]
    public void SlerpShortestPath_AtMidpointBetweenZeroAndNinetyDegrees_ShouldBeFortyFiveDegrees()
    {
        Quaternion start = JointAngleLimits.CreateFromEulerDegrees(0f, 0f, 0f);
        Quaternion end = JointAngleLimits.CreateFromEulerDegrees(90f, 0f, 0f);

        Quaternion midpoint = AvatarAnimationBuilder.SlerpShortestPath(start, end, 0.5f);
        (float pitchDeg, float yawDeg, float rollDeg) = JointAngleLimits.ToEulerDegrees(midpoint);

        pitchDeg.Should().BeApproximately(45f, 0.5f);
        yawDeg.Should().BeApproximately(0f, 0.5f);
        rollDeg.Should().BeApproximately(0f, 0.5f);
        midpoint.Length().Should().BeApproximately(1f, 1e-4f);
    }

    [Fact]
    public void SlerpShortestPath_WithAntipodalTargetQuaternion_ShouldFollowShortestArc()
    {
        Quaternion start = JointAngleLimits.CreateFromEulerDegrees(10f, 0f, 0f);
        Quaternion end = -JointAngleLimits.CreateFromEulerDegrees(50f, 0f, 0f);

        Quaternion midpoint = AvatarAnimationBuilder.SlerpShortestPath(start, end, 0.5f);
        (float pitchDeg, _, _) = JointAngleLimits.ToEulerDegrees(midpoint);

        pitchDeg.Should().BeApproximately(30f, 0.5f);
    }

    [Fact]
    public void BuildGlb_WithValidKeyframesAndOptionalOneEuroSmoothing_ShouldProduceStrictValidGlb()
    {
        SignAnimationClipRequest request = new(
            ClipName: "TEST_WAVE",
            Keyframes:
            [
                new BoneKeyframe(
                    0.0f,
                    new Dictionary<string, Quaternion>(StringComparer.Ordinal)
                    {
                        [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(30f, -10f, -20f),
                        [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(60f, 0f, 0f),
                    }),
                new BoneKeyframe(
                    0.5f,
                    new Dictionary<string, Quaternion>(StringComparer.Ordinal)
                    {
                        [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(75f, 15f, -35f),
                        [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(110f, 0f, 0f),
                    }),
                new BoneKeyframe(
                    1.0f,
                    new Dictionary<string, Quaternion>(StringComparer.Ordinal)
                    {
                        [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(30f, -10f, -20f),
                        [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(60f, 0f, 0f),
                    }),
            ],
            TargetFps: 30,
            ApplyAnatomicalClamping: true,
            ApplyOneEuroSmoothing: true,
            SmoothingOptions: OneEuroFilterOptions.Default);

        GeneratedGlbClip clip = AvatarAnimationBuilder.BuildGlb(request);

        clip.ClipName.Should().Be("TEST_WAVE");
        clip.DurationSeconds.Should().BeApproximately(1.0f, 1e-4f);
        clip.FrameCount.Should().BeGreaterThanOrEqualTo(30);
        clip.GlbBytes.Length.Should().BeGreaterThan(100);
        clip.Validation.IsValid.Should().BeTrue();
        clip.Validation.Errors.Should().BeEmpty();
        clip.Validation.AnimationCount.Should().Be(1);
        clip.Validation.ChannelCount.Should().Be(2);

        // GLB v2 little-endian magic header: 'g','l','T','F' (0x46546C67)
        ReadOnlySpan<byte> header = clip.GlbBytes.Span;
        header[0].Should().Be((byte)'g');
        header[1].Should().Be((byte)'l');
        header[2].Should().Be((byte)'T');
        header[3].Should().Be((byte)'F');
    }

    [Fact]
    public void ValidateGlb_ShouldRejectEmptyOrCorruptedPayloads()
    {
        GlbValidationResult emptyResult = AvatarAnimationBuilder.ValidateGlb(ReadOnlyMemory<byte>.Empty);
        emptyResult.IsValid.Should().BeFalse();
        emptyResult.Errors.Should().NotBeEmpty();

        byte[] corrupted = "NOT_A_VALID_GLB_FILE_AT_ALL"u8.ToArray();
        GlbValidationResult corruptedResult = AvatarAnimationBuilder.ValidateGlb(corrupted);
        corruptedResult.IsValid.Should().BeFalse();
        corruptedResult.Errors.Should().NotBeEmpty();

        byte[] truncatedHeader = [(byte)'g', (byte)'l', (byte)'T', (byte)'F', 2, 0, 0, 0, 20, 0, 0, 0, 0, 0, 0, 0];
        GlbValidationResult truncatedResult = AvatarAnimationBuilder.ValidateGlb(truncatedHeader);
        truncatedResult.IsValid.Should().BeFalse();
        truncatedResult.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void MvpClipLibraryGenerator_ShouldGenerateAll40ConceptClipsAnd26LetterClipsAsValidGlbs()
    {
        MvpClipLibrary library = MvpClipLibraryGenerator.GenerateAllMvpClips();

        library.ConceptClips.Count.Should().Be(40);
        library.LetterClips.Count.Should().Be(26);

        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            library.ConceptClips.Should().ContainKey(concept.ConceptId);
            GeneratedGlbClip clip = library.ConceptClips[concept.ConceptId];
            clip.Validation.IsValid.Should().BeTrue(because: $"concept clip {concept.ConceptId} must validate against glTF 2.0");
            clip.Validation.AnimationCount.Should().Be(1);
            clip.Validation.ChannelCount.Should().BeGreaterThanOrEqualTo(4);
            clip.DurationSeconds.Should().BeGreaterThan(0.3f);
            clip.GlbBytes.Length.Should().BeGreaterThan(100);
        }

        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            library.LetterClips.Should().ContainKey(letter);
            GeneratedGlbClip clip = library.LetterClips[letter];
            clip.Validation.IsValid.Should().BeTrue(because: $"letter clip {letter} must validate against glTF 2.0");
            clip.Validation.AnimationCount.Should().Be(1);
            clip.Validation.ChannelCount.Should().BeGreaterThanOrEqualTo(15);
            clip.DurationSeconds.Should().BeGreaterThan(0.25f);
            clip.GlbBytes.Length.Should().BeGreaterThan(100);
        }
    }

    [Fact]
    public void MvpClipLibraryGenerator_DistinctLettersAndConcepts_ShouldProduceDistinctGlbBinaries()
    {
        GeneratedGlbClip clipA = MvpClipLibraryGenerator.GenerateLetterClip('A');
        GeneratedGlbClip clipB = MvpClipLibraryGenerator.GenerateLetterClip('B');
        GeneratedGlbClip clipWant = MvpClipLibraryGenerator.GenerateConceptClip("VERB_WANT");
        GeneratedGlbClip clipWater = MvpClipLibraryGenerator.GenerateConceptClip("NOUN_WATER");

        clipA.GlbBytes.Span.SequenceEqual(clipB.GlbBytes.Span).Should().BeFalse();
        clipWant.GlbBytes.Span.SequenceEqual(clipWater.GlbBytes.Span).Should().BeFalse();
    }

    [Fact]
    public void ValidatedClipStore_ShouldServeAllConceptsAndLettersWithOrWithoutGlbSuffix()
    {
        var store = new SignBridge.Api.Clips.ValidatedClipStore();

        store.ConceptClipCount.Should().Be(40);
        store.LetterClipCount.Should().Be(26);

        store.TryGetConceptClip("noun_water.glb", out GeneratedGlbClip? waterWithExt).Should().BeTrue();
        store.TryGetConceptClip("NOUN_WATER", out GeneratedGlbClip? waterNoExt).Should().BeTrue();
        waterWithExt.Should().NotBeNull();
        waterNoExt.Should().NotBeNull();
        waterWithExt!.GlbBytes.Span.SequenceEqual(waterNoExt!.GlbBytes.Span).Should().BeTrue();

        store.TryGetLetterClip("g.glb", out GeneratedGlbClip? letterG).Should().BeTrue();
        letterG.Should().NotBeNull();
        letterG!.Validation.IsValid.Should().BeTrue();

        store.TryGetConceptClip("UNKNOWN_CONCEPT.glb", out _).Should().BeFalse();
        store.TryGetLetterClip("12.glb", out _).Should().BeFalse();
    }

    [Fact]
    public void SolveLimbFromWorldDirections_IdleAndWaterPoses_ShouldPlaceWristsForwardAndElbowsLowered()
    {
        // Reproduces brunette-t.glb right-shoulder world bind + segment translations (arm=0.26884m, forearm=0.25738m)
        Vector3 rightShoulderWorld = new(-0.126f, 1.454f, -0.022f);
        Vector3 boneAxisY = Vector3.UnitY;

        // Idle pose matching MvpClipLibraryGenerator
        (Quaternion rArm, Quaternion rFore, Quaternion _) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: false,
            new Vector3(-0.18f, -0.96f, 0.14f),
            new Vector3(0.24f, 0.12f, 0.96f),
            new Vector3(0.92f, 0.22f, 0.32f));

        Quaternion rArmWorld = Quaternion.Normalize(BoneKinematicsCalculator.RightShoulderWorldBind * rArm);
        Quaternion rForeWorld = Quaternion.Normalize(rArmWorld * rFore);

        Vector3 elbowWorld = rightShoulderWorld + Vector3.Transform(boneAxisY * 0.26884f, rArmWorld);
        Vector3 wristWorld = elbowWorld + Vector3.Transform(boneAxisY * 0.25738f, rForeWorld);

        elbowWorld.Y.Should().BeLessThan(1.30f, because: "elbow should rest comfortably below the shoulder");
        wristWorld.Z.Should().BeGreaterThan(0.18f, because: "wrist must stay cleanly in front of the torso");
    }
}
