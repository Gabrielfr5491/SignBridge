using System.Numerics;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Rigging3D.Export;

/// <summary>
/// Procedurally generates SignBridge's initial in-house library of 66 strictly validated glTF 2.0 (<c>.glb</c>)
/// animation clips: all 40 closed-vocabulary MVP concepts and all 26 manual alphabet letters (<c>A–Z</c>).
/// Clips begin and end in a consistent sign-ready neutral pose so Three.js <c>crossFadeTo(0.22)</c> blends cleanly.
/// </summary>
/// <remarks>
/// These initial kinematic clips are authored programmatically by SignBridge (no third-party motion files) to
/// validate the end-to-end rigging and Via 2 playback pipeline; natural signing motion captures are refined via
/// the <c>/training</c> studio (Etapa 7) and reviewed with Deaf signers (Etapa 9).
/// </remarks>
public static class MvpClipLibraryGenerator
{
    private sealed record HandCurlProfile(
        float ThumbCurl,
        float IndexCurl,
        float MiddleCurl,
        float RingCurl,
        float PinkyCurl,
        float WristPitch = 0f,
        float WristYaw = 0f,
        float WristRoll = 0f);

    private sealed record ConceptMotionSpec(
        float RightArmPitch,
        float RightArmYaw,
        float RightArmRoll,
        float RightForeArmPitch,
        float RightForeArmRoll,
        float LeftArmPitch,
        float LeftArmYaw,
        float LeftArmRoll,
        float LeftForeArmPitch,
        float LeftForeArmRoll,
        HandCurlProfile RightHand,
        HandCurlProfile LeftHand,
        float SecondaryDeltaPitch = 0f,
        float SecondaryDeltaYaw = 0f,
        float SecondaryDeltaForeArm = 0f,
        float HeadPitch = 0f,
        float HeadYaw = 0f);

    private static readonly HandCurlProfile RelaxedHand = new(18f, 22f, 25f, 28f, 30f);
    private static readonly HandCurlProfile OpenPalmHand = new(5f, 4f, 4f, 5f, 6f);
    private static readonly HandCurlProfile PointIndexHand = new(55f, 4f, 82f, 85f, 85f);
    private static readonly HandCurlProfile ClawHand = new(32f, 52f, 56f, 58f, 58f);
    private static readonly HandCurlProfile ClosedFistHand = new(50f, 86f, 88f, 88f, 88f);
    private static readonly HandCurlProfile WShapeHand = new(58f, 6f, 6f, 6f, 82f, WristPitch: 8f, WristRoll: -12f);
    private static readonly HandCurlProfile FlatPinchHand = new(38f, 46f, 46f, 65f, 70f, WristPitch: 12f);

    private static readonly Dictionary<string, ConceptMotionSpec> ConceptSpecs = BuildConceptSpecs();
    private static readonly Dictionary<char, HandCurlProfile> LetterProfiles = BuildLetterProfiles();

    /// <summary>
    /// Generates all 40 MVP concept clips and all 26 manual alphabet letter clips.
    /// </summary>
    public static MvpClipLibrary GenerateAllMvpClips(int targetFps = 30)
    {
        Dictionary<string, GeneratedGlbClip> concepts = new(MvpSemanticSeedCatalog.Concepts.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            concepts[concept.ConceptId] = GenerateConceptClip(concept.ConceptId, targetFps);
        }

        Dictionary<char, GeneratedGlbClip> letters = new(26);
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            letters[letter] = GenerateLetterClip(letter, targetFps);
        }

        return new MvpClipLibrary(concepts, letters);
    }

    /// <summary>
    /// Exports all 66 strictly validated MVP concept and alphabet <c>.glb</c> files to <paramref name="outputDirectory"/>.
    /// </summary>
    public static IReadOnlyList<string> ExportAllToDirectory(string outputDirectory, int targetFps = 30)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        MvpClipLibrary library = GenerateAllMvpClips(targetFps);
        List<string> writtenFiles = new(library.ConceptClips.Count + library.LetterClips.Count);

        foreach ((string conceptId, GeneratedGlbClip clip) in library.ConceptClips.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            string filePath = Path.Combine(outputDirectory, $"concept_{conceptId.ToLowerInvariant()}.glb");
            File.WriteAllBytes(filePath, clip.GlbBytes.ToArray());
            writtenFiles.Add(filePath);
        }

        foreach ((char letter, GeneratedGlbClip clip) in library.LetterClips.OrderBy(static kv => kv.Key))
        {
            string filePath = Path.Combine(outputDirectory, $"letter_{char.ToLowerInvariant(letter)}.glb");
            File.WriteAllBytes(filePath, clip.GlbBytes.ToArray());
            writtenFiles.Add(filePath);
        }

        return writtenFiles;
    }

    /// <summary>
    /// Generates a validated <c>.glb</c> animation clip for an MVP <paramref name="conceptId"/>.
    /// </summary>
    public static GeneratedGlbClip GenerateConceptClip(string conceptId, int targetFps = 30)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        string normalized = conceptId.Trim().ToUpperInvariant();

        if (!ConceptSpecs.TryGetValue(normalized, out ConceptMotionSpec? spec))
        {
            throw new KeyNotFoundException($"Unknown MVP conceptId '{conceptId}'.");
        }

        Dictionary<string, Quaternion> neutral = CreateNeutralPose();
        Dictionary<string, Quaternion> peakOne = CreateConceptPose(spec, applySecondaryOffset: false);
        Dictionary<string, Quaternion> peakTwo = CreateConceptPose(spec, applySecondaryOffset: true);

        SignAnimationClipRequest request = new(
            ClipName: $"SIGN_{normalized}",
            Keyframes:
            [
                new BoneKeyframe(0.00f, neutral),
                new BoneKeyframe(0.26f, peakOne),
                new BoneKeyframe(0.62f, peakTwo),
                new BoneKeyframe(0.90f, neutral),
            ],
            TargetFps: targetFps,
            ApplyAnatomicalClamping: true,
            ApplyOneEuroSmoothing: false,
            ClipId: normalized);

        return AvatarAnimationBuilder.BuildGlb(request);
    }

    /// <summary>
    /// Generates a validated <c>.glb</c> fingerspelling animation clip for an ASCII letter <c>A–Z</c>.
    /// </summary>
    public static GeneratedGlbClip GenerateLetterClip(char letter, int targetFps = 30)
    {
        char upper = char.ToUpperInvariant(letter);
        if (!LetterProfiles.TryGetValue(upper, out HandCurlProfile? profile))
        {
            throw new ArgumentOutOfRangeException(nameof(letter), letter, "Fingerspelling letter must be in ASCII range A-Z.");
        }

        Dictionary<string, Quaternion> neutral = CreateRightHandLetterPose(
            armPitch: 36f,
            armYaw: -8f,
            armRoll: -58f,
            foreArmPitch: 52f,
            foreArmRoll: -12f,
            handProfile: RelaxedHand);

        float letterOffset = (upper - 'A') * 0.45f;
        Dictionary<string, Quaternion> heldPose = CreateRightHandLetterPose(
            armPitch: 58f + (letterOffset % 6f),
            armYaw: -14f + ((upper % 5) * 2.5f),
            armRoll: -32f,
            foreArmPitch: 102f,
            foreArmRoll: -18f + ((upper % 3) * 6f),
            handProfile: profile);

        SignAnimationClipRequest request = new(
            ClipName: $"LETTER_{upper}",
            Keyframes:
            [
                new BoneKeyframe(0.00f, neutral),
                new BoneKeyframe(0.16f, heldPose),
                new BoneKeyframe(0.44f, heldPose),
                new BoneKeyframe(0.60f, neutral),
            ],
            TargetFps: targetFps,
            ApplyAnatomicalClamping: true,
            ApplyOneEuroSmoothing: false,
            ClipId: $"LETTER_{upper}");

        return AvatarAnimationBuilder.BuildGlb(request);
    }

    private static Dictionary<string, Quaternion> CreateNeutralPose()
    {
        Dictionary<string, Quaternion> pose = new(40, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.Head] = Quaternion.Identity,
            [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(28f, -8f, -64f),
            [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(46f, 0f, -10f),
            [HumanoidBoneNames.RightHand] = Quaternion.Identity,
            [HumanoidBoneNames.LeftArm] = JointAngleLimits.CreateFromEulerDegrees(28f, 8f, 64f),
            [HumanoidBoneNames.LeftForeArm] = JointAngleLimits.CreateFromEulerDegrees(46f, 0f, 10f),
            [HumanoidBoneNames.LeftHand] = Quaternion.Identity,
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, RelaxedHand);
        ApplyFingerCurls(pose, HumanoidBoneNames.LeftHand, RelaxedHand);
        return pose;
    }

    private static Dictionary<string, Quaternion> CreateConceptPose(ConceptMotionSpec spec, bool applySecondaryOffset)
    {
        float dPitch = applySecondaryOffset ? spec.SecondaryDeltaPitch : 0f;
        float dYaw = applySecondaryOffset ? spec.SecondaryDeltaYaw : 0f;
        float dForeArm = applySecondaryOffset ? spec.SecondaryDeltaForeArm : 0f;

        Dictionary<string, Quaternion> pose = new(40, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.Head] = JointAngleLimits.CreateFromEulerDegrees(spec.HeadPitch, spec.HeadYaw, 0f),
            [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(
                spec.RightArmPitch + dPitch,
                spec.RightArmYaw + dYaw,
                spec.RightArmRoll),
            [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(
                spec.RightForeArmPitch + dForeArm,
                0f,
                spec.RightForeArmRoll),
            [HumanoidBoneNames.RightHand] = JointAngleLimits.CreateFromEulerDegrees(
                spec.RightHand.WristPitch,
                spec.RightHand.WristYaw,
                spec.RightHand.WristRoll),
            [HumanoidBoneNames.LeftArm] = JointAngleLimits.CreateFromEulerDegrees(
                spec.LeftArmPitch + (dPitch * 0.5f),
                spec.LeftArmYaw - (dYaw * 0.5f),
                spec.LeftArmRoll),
            [HumanoidBoneNames.LeftForeArm] = JointAngleLimits.CreateFromEulerDegrees(
                spec.LeftForeArmPitch + (dForeArm * 0.5f),
                0f,
                spec.LeftForeArmRoll),
            [HumanoidBoneNames.LeftHand] = JointAngleLimits.CreateFromEulerDegrees(
                spec.LeftHand.WristPitch,
                spec.LeftHand.WristYaw,
                spec.LeftHand.WristRoll),
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, spec.RightHand);
        ApplyFingerCurls(pose, HumanoidBoneNames.LeftHand, spec.LeftHand);
        return pose;
    }

    private static Dictionary<string, Quaternion> CreateRightHandLetterPose(
        float armPitch,
        float armYaw,
        float armRoll,
        float foreArmPitch,
        float foreArmRoll,
        HandCurlProfile handProfile)
    {
        Dictionary<string, Quaternion> pose = new(20, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.RightArm] = JointAngleLimits.CreateFromEulerDegrees(armPitch, armYaw, armRoll),
            [HumanoidBoneNames.RightForeArm] = JointAngleLimits.CreateFromEulerDegrees(foreArmPitch, 0f, foreArmRoll),
            [HumanoidBoneNames.RightHand] = JointAngleLimits.CreateFromEulerDegrees(
                handProfile.WristPitch,
                handProfile.WristYaw,
                handProfile.WristRoll),
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, handProfile);
        return pose;
    }

    private static void ApplyFingerCurls(
        Dictionary<string, Quaternion> pose,
        string handPrefix,
        HandCurlProfile profile)
    {
        ApplySingleFinger(pose, handPrefix, "Thumb", profile.ThumbCurl, isThumb: true);
        ApplySingleFinger(pose, handPrefix, "Index", profile.IndexCurl, isThumb: false);
        ApplySingleFinger(pose, handPrefix, "Middle", profile.MiddleCurl, isThumb: false);
        ApplySingleFinger(pose, handPrefix, "Ring", profile.RingCurl, isThumb: false);
        ApplySingleFinger(pose, handPrefix, "Pinky", profile.PinkyCurl, isThumb: false);
    }

    private static void ApplySingleFinger(
        Dictionary<string, Quaternion> pose,
        string handPrefix,
        string fingerName,
        float curlDeg,
        bool isThumb)
    {
        float p1 = isThumb ? curlDeg * 0.65f : curlDeg * 0.90f;
        float p2 = isThumb ? curlDeg * 0.75f : curlDeg * 1.05f;
        float p3 = curlDeg * 0.75f;
        float yaw1 = isThumb ? curlDeg * 0.35f : 0f;

        pose[$"{handPrefix}{fingerName}1"] = JointAngleLimits.CreateFromEulerDegrees(p1, yaw1, 0f);
        pose[$"{handPrefix}{fingerName}2"] = JointAngleLimits.CreateFromEulerDegrees(p2, 0f, 0f);
        pose[$"{handPrefix}{fingerName}3"] = JointAngleLimits.CreateFromEulerDegrees(p3, 0f, 0f);
    }

    private static Dictionary<string, ConceptMotionSpec> BuildConceptSpecs()
    {
        Dictionary<string, ConceptMotionSpec> specs = new(StringComparer.OrdinalIgnoreCase)
        {
            // 2.1 Saudações e Cortesia (6)
            ["GREETING_HELLO"] = new(96f, 22f, -20f, 118f, -15f, 28f, 8f, 64f, 46f, 10f, OpenPalmHand, RelaxedHand, SecondaryDeltaYaw: -28f, HeadPitch: -4f),
            ["COURTESY_THANK_YOU"] = new(78f, -18f, -26f, 122f, -12f, 28f, 8f, 64f, 46f, 10f, OpenPalmHand, RelaxedHand, SecondaryDeltaPitch: -24f, SecondaryDeltaForeArm: -42f, HeadPitch: 8f),
            ["COURTESY_PLEASE"] = new(54f, -34f, -38f, 112f, -22f, 28f, 8f, 64f, 46f, 10f, OpenPalmHand, RelaxedHand, SecondaryDeltaPitch: 10f, SecondaryDeltaYaw: 14f),
            ["COURTESY_SORRY"] = new(58f, -32f, -34f, 118f, -20f, 28f, 8f, 64f, 46f, 10f, ClosedFistHand, RelaxedHand, SecondaryDeltaPitch: 8f, SecondaryDeltaYaw: 16f, HeadPitch: 10f),
            ["RESPONSE_YES"] = new(66f, -10f, -32f, 96f, -10f, 28f, 8f, 64f, 46f, 10f, ClosedFistHand, RelaxedHand, SecondaryDeltaPitch: -12f, HeadPitch: 14f),
            ["RESPONSE_NO"] = new(68f, -6f, -30f, 94f, -12f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaYaw: 22f, HeadYaw: 18f),

            // 2.2 Pronomes e Núcleo Frasal / Roteiro da Banca (7)
            ["PRONOUN_I"] = new(56f, -36f, -36f, 124f, -18f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaForeArm: 6f),
            ["PRONOUN_YOU"] = new(74f, 4f, -24f, 52f, -6f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaForeArm: -18f),
            ["VERB_WANT"] = new(64f, -14f, -28f, 82f, -18f, 64f, 14f, 28f, 82f, 18f, ClawHand, ClawHand, SecondaryDeltaPitch: -16f, SecondaryDeltaForeArm: 34f),
            ["NOUN_WATER"] = new(84f, -28f, -24f, 128f, -16f, 28f, 8f, 64f, 46f, 10f, WShapeHand, RelaxedHand, SecondaryDeltaPitch: -6f, SecondaryDeltaForeArm: -10f),
            ["VERB_NEED"] = new(62f, -18f, -32f, 98f, -14f, 28f, 8f, 64f, 46f, 10f, ClawHand, RelaxedHand, SecondaryDeltaPitch: -14f, SecondaryDeltaForeArm: -12f),
            ["VERB_UNDERSTAND"] = new(94f, -20f, -24f, 130f, -14f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaPitch: 6f, HeadPitch: 6f),
            ["VERB_WAIT"] = new(58f, -8f, -28f, 84f, -22f, 58f, 8f, 28f, 84f, 22f, OpenPalmHand, OpenPalmHand, SecondaryDeltaYaw: 8f, SecondaryDeltaForeArm: -8f),

            // 2.3 Verbos Direcionais (4)
            ["VERB_HELP"] = new(58f, -16f, -30f, 94f, -14f, 54f, 22f, 36f, 98f, 20f, ClosedFistHand, OpenPalmHand, SecondaryDeltaPitch: 18f, SecondaryDeltaForeArm: -24f),
            ["VERB_GIVE"] = new(56f, -14f, -30f, 106f, -16f, 28f, 8f, 64f, 46f, 10f, FlatPinchHand, RelaxedHand, SecondaryDeltaPitch: 18f, SecondaryDeltaForeArm: -48f),
            ["VERB_ASK"] = new(68f, -12f, -26f, 108f, -10f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaPitch: 14f, SecondaryDeltaForeArm: -38f, HeadPitch: -6f),
            ["VERB_TELL"] = new(82f, -22f, -24f, 126f, -14f, 28f, 8f, 64f, 46f, 10f, PointIndexHand, RelaxedHand, SecondaryDeltaPitch: -12f, SecondaryDeltaForeArm: -52f),

            // 2.4 Apoio à Triagem Médica (10)
            ["SYMPTOM_PAIN"] = new(64f, -18f, -30f, 98f, -14f, 64f, 18f, 30f, 98f, 14f, PointIndexHand, PointIndexHand, SecondaryDeltaYaw: 16f, SecondaryDeltaForeArm: 10f, HeadPitch: 8f),
            ["NOUN_HEAD"] = new(102f, -16f, -24f, 134f, -16f, 28f, 8f, 64f, 46f, 10f, FlatPinchHand, RelaxedHand, SecondaryDeltaPitch: -8f, SecondaryDeltaForeArm: -8f),
            ["NOUN_CHEST"] = new(52f, -38f, -38f, 124f, -20f, 28f, 8f, 64f, 46f, 10f, OpenPalmHand, RelaxedHand, SecondaryDeltaPitch: 6f, SecondaryDeltaForeArm: -6f),
            ["NOUN_STOMACH"] = new(36f, -34f, -44f, 114f, -18f, 36f, 34f, 44f, 114f, 18f, OpenPalmHand, OpenPalmHand, SecondaryDeltaPitch: -6f, SecondaryDeltaYaw: 10f),
            ["NOUN_DOCTOR"] = new(50f, -26f, -34f, 104f, -14f, 48f, 26f, 36f, 106f, 18f, FlatPinchHand, OpenPalmHand, SecondaryDeltaPitch: -6f, SecondaryDeltaForeArm: 8f),
            ["NOUN_HOSPITAL"] = new(76f, -42f, -30f, 122f, -18f, 34f, 12f, 52f, 56f, 12f, WShapeHand, RelaxedHand, SecondaryDeltaPitch: -12f, SecondaryDeltaYaw: 12f),
            ["NOUN_MEDICINE"] = new(54f, -22f, -32f, 102f, -14f, 50f, 26f, 36f, 104f, 22f, PointIndexHand, OpenPalmHand, SecondaryDeltaYaw: 12f, SecondaryDeltaForeArm: 6f),
            ["URGENCY_EMERGENCY"] = new(82f, 12f, -24f, 104f, -12f, 82f, -12f, 24f, 104f, 12f, OpenPalmHand, OpenPalmHand, SecondaryDeltaYaw: -22f, SecondaryDeltaPitch: 8f),
            ["STATUS_BETTER"] = new(76f, -18f, -26f, 114f, -12f, 28f, 8f, 64f, 46f, 10f, OpenPalmHand, RelaxedHand, SecondaryDeltaPitch: 16f, SecondaryDeltaForeArm: -20f),
            ["STATUS_WORSE"] = new(66f, -12f, -28f, 96f, -16f, 66f, 12f, 28f, 96f, 16f, ClawHand, ClawHand, SecondaryDeltaPitch: -18f, SecondaryDeltaYaw: 10f),
        };

        // Deterministically generate distinct ergonomic profiles for remaining catalog concepts
        // (MINDS-Libras intersection + EverydayRegional candidates) so every concept has a unique clip.
        int index = 0;
        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            if (specs.ContainsKey(concept.ConceptId))
            {
                continue;
            }

            index++;
            bool twoHanded = (index % 2) == 0;
            HandCurlProfile handProfile = (index % 5) switch
            {
                0 => OpenPalmHand,
                1 => PointIndexHand,
                2 => ClawHand,
                3 => FlatPinchHand,
                _ => WShapeHand,
            };

            specs[concept.ConceptId] = new ConceptMotionSpec(
                RightArmPitch: 52f + ((index * 7) % 36),
                RightArmYaw: -24f + ((index * 9) % 36),
                RightArmRoll: -24f - ((index * 5) % 18),
                RightForeArmPitch: 84f + ((index * 11) % 38),
                RightForeArmRoll: -12f - ((index * 3) % 16),
                LeftArmPitch: twoHanded ? 48f + ((index * 5) % 30) : 28f,
                LeftArmYaw: twoHanded ? 18f - ((index * 4) % 16) : 8f,
                LeftArmRoll: twoHanded ? 28f + ((index * 3) % 16) : 64f,
                LeftForeArmPitch: twoHanded ? 82f + ((index * 7) % 30) : 46f,
                LeftForeArmRoll: twoHanded ? 14f : 10f,
                RightHand: handProfile,
                LeftHand: twoHanded ? OpenPalmHand : RelaxedHand,
                SecondaryDeltaPitch: (index % 3 == 0 ? 12f : -12f),
                SecondaryDeltaYaw: (index % 2 == 0 ? 14f : -14f),
                SecondaryDeltaForeArm: -10f + ((index * 6) % 24));
        }

        return specs;
    }

    private static Dictionary<char, HandCurlProfile> BuildLetterProfiles()
    {
        return new Dictionary<char, HandCurlProfile>(26)
        {
            ['A'] = new(14f, 88f, 88f, 88f, 88f, WristPitch: 4f),
            ['B'] = new(62f, 4f, 4f, 4f, 4f, WristPitch: 2f),
            ['C'] = new(26f, 48f, 50f, 52f, 52f, WristYaw: -14f),
            ['D'] = new(44f, 4f, 76f, 80f, 82f, WristPitch: 6f),
            ['E'] = new(68f, 72f, 74f, 76f, 78f, WristPitch: 10f),
            ['F'] = new(42f, 64f, 6f, 6f, 6f, WristRoll: -8f),
            ['G'] = new(30f, 6f, 86f, 88f, 88f, WristYaw: -24f, WristRoll: -22f),
            ['H'] = new(48f, 8f, 10f, 86f, 88f, WristYaw: -18f, WristRoll: -16f),
            ['I'] = new(56f, 86f, 88f, 88f, 4f, WristRoll: 6f),
            ['J'] = new(54f, 86f, 88f, 88f, 6f, WristPitch: -18f, WristRoll: 24f),
            ['K'] = new(34f, 6f, 22f, 86f, 88f, WristPitch: 12f),
            ['L'] = new(6f, 4f, 86f, 88f, 88f, WristRoll: -6f),
            ['M'] = new(64f, 58f, 58f, 58f, 88f, WristPitch: -24f),
            ['N'] = new(60f, 56f, 56f, 88f, 88f, WristPitch: -22f),
            ['O'] = new(38f, 60f, 62f, 64f, 66f, WristYaw: -12f),
            ['P'] = new(32f, 10f, 34f, 86f, 88f, WristPitch: -28f, WristYaw: -14f),
            ['Q'] = new(24f, 12f, 86f, 88f, 88f, WristPitch: -32f),
            ['R'] = new(54f, 12f, 18f, 86f, 88f, WristRoll: 12f),
            ['S'] = new(70f, 90f, 90f, 90f, 90f, WristPitch: 4f),
            ['T'] = new(48f, 74f, 86f, 88f, 88f, WristRoll: -10f),
            ['U'] = new(58f, 6f, 6f, 86f, 88f, WristPitch: 4f),
            ['V'] = new(56f, 5f, 5f, 86f, 88f, WristYaw: 10f, WristRoll: -8f),
            ['W'] = new(60f, 6f, 6f, 6f, 86f, WristPitch: 6f),
            ['X'] = new(52f, 46f, 86f, 88f, 88f, WristPitch: 10f),
            ['Y'] = new(8f, 86f, 88f, 88f, 4f, WristRoll: -14f),
            ['Z'] = new(54f, 8f, 86f, 88f, 88f, WristYaw: 18f, WristRoll: 10f),
        };
    }
}
