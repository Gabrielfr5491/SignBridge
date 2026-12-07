using System.Numerics;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Kinematics;

namespace SignBridge.Rigging3D.Export;

/// <summary>
/// Procedurally generates SignBridge's initial in-house library of 66 strictly validated glTF 2.0 (<c>.glb</c>)
/// animation clips targeting <c>brunette-t.glb</c>: all 40 closed-vocabulary MVP concepts and all 26 manual alphabet letters (<c>A–Z</c>).
/// Uses world-space orthonormal limb solving so elbows stay naturally lowered and hands remain clearly visible in front of the torso.
/// </summary>
public static class MvpClipLibraryGenerator
{
    private sealed record HandCurlProfile(
        float ThumbCurl,
        float IndexCurl,
        float MiddleCurl,
        float RingCurl,
        float PinkyCurl);

    private sealed record LimbWorldTarget(
        Vector3 UpperArmDir,
        Vector3 ForeArmDir,
        Vector3 PalmNormal,
        Vector3? HandDir = null);

    private sealed record ConceptMotionSpec(
        LimbWorldTarget RightPeakOne,
        LimbWorldTarget RightPeakTwo,
        LimbWorldTarget LeftPeakOne,
        LimbWorldTarget LeftPeakTwo,
        HandCurlProfile RightHand,
        HandCurlProfile LeftHand,
        float HeadPitch = 0f,
        float HeadYaw = 0f);

    private static readonly HandCurlProfile RelaxedHand = new(16f, 20f, 22f, 24f, 26f);
    private static readonly HandCurlProfile OpenPalmHand = new(6f, 4f, 4f, 5f, 6f);
    private static readonly HandCurlProfile PointIndexHand = new(52f, 4f, 82f, 84f, 84f);
    private static readonly HandCurlProfile ClawHand = new(34f, 50f, 54f, 56f, 56f);
    private static readonly HandCurlProfile ClosedFistHand = new(48f, 86f, 88f, 88f, 88f);
    private static readonly HandCurlProfile WShapeHand = new(56f, 6f, 6f, 6f, 82f);
    private static readonly HandCurlProfile FlatPinchHand = new(36f, 44f, 44f, 64f, 70f);
    private static readonly HandCurlProfile FiveSpreadHand = new(4f, 4f, 4f, 4f, 4f);

    // Comfortable relaxed standing posture with elbows down at sides and forearms softly bent forward.
    private static readonly LimbWorldTarget RightIdleLimb = new(
        UpperArmDir: new Vector3(-0.18f, -0.96f, 0.14f),
        ForeArmDir: new Vector3(0.24f, 0.12f, 0.96f),
        PalmNormal: new Vector3(0.92f, 0.22f, 0.32f));

    private static readonly LimbWorldTarget LeftIdleLimb = new(
        UpperArmDir: new Vector3(0.18f, -0.96f, 0.14f),
        ForeArmDir: new Vector3(-0.24f, 0.12f, 0.96f),
        PalmNormal: new Vector3(-0.92f, 0.22f, 0.32f));

    private static readonly Dictionary<string, ConceptMotionSpec> ConceptSpecs = BuildConceptSpecs();
    private static readonly Dictionary<string, ConceptMotionSpec> AslConceptOverrides = BuildAslConceptOverrides();
    private static readonly Dictionary<(string Locale, string ConceptId), ConceptMotionSpec> RegionalConceptOverrides = BuildRegionalConceptOverrides();
    private static readonly Dictionary<char, HandCurlProfile> LetterProfiles = BuildLetterProfiles();
    private static readonly Dictionary<char, HandCurlProfile> AslLetterOverrides = BuildAslLetterOverrides();

    private static readonly string[] EverydayRegionalConceptIds =
    [
        "NOUN_HOME",
        "NOUN_FAMILY",
        "NOUN_WORK",
    ];

    /// <summary>
    /// Generates all 40 MVP concept clips and all 26 manual alphabet letter clips for the default locale (<c>LIBRAS-BR</c>).
    /// </summary>
    public static MvpClipLibrary GenerateAllMvpClips(int targetFps = 30)
    {
        Dictionary<string, GeneratedGlbClip> concepts = new(MvpSemanticSeedCatalog.Concepts.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            concepts[concept.ConceptId] = GenerateConceptClip(concept.ConceptId, SignLocale.LibrasBr, targetFps);
        }

        Dictionary<char, GeneratedGlbClip> letters = new(26);
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            letters[letter] = GenerateLetterClip(letter, SignLocale.LibrasBr, targetFps);
        }

        return new MvpClipLibrary(concepts, letters);
    }

    /// <summary>
    /// Generates locale-indexed MVP concept and manual alphabet clips for <c>LIBRAS-BR</c>, <c>ASL-US</c>,
    /// and regional dialect variants (<c>LIBRAS-BA</c>, <c>LIBRAS-SP</c>).
    /// </summary>
    public static MvpLocalizedClipLibrary GenerateLocalizedMvpClips(int targetFps = 30)
    {
        var conceptClips = new Dictionary<(string Locale, string ConceptId), GeneratedGlbClip>();
        var letterClips = new Dictionary<(string Locale, char Letter), GeneratedGlbClip>();

        foreach (string locale in new[] { SignLocale.LibrasBr, SignLocale.AslUs })
        {
            foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
            {
                conceptClips[(locale, concept.ConceptId)] = GenerateConceptClip(concept.ConceptId, locale, targetFps);
            }

            for (char letter = 'A'; letter <= 'Z'; letter++)
            {
                letterClips[(locale, letter)] = GenerateLetterClip(letter, locale, targetFps);
            }
        }

        foreach (string regionalLocale in new[] { SignLocale.LibrasBa, SignLocale.LibrasSp })
        {
            foreach (string conceptId in EverydayRegionalConceptIds)
            {
                conceptClips[(regionalLocale, conceptId)] = GenerateConceptClip(conceptId, regionalLocale, targetFps);
            }
        }

        return new MvpLocalizedClipLibrary(conceptClips, letterClips);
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
    /// Generates a validated <c>.glb</c> animation clip for an MVP <paramref name="conceptId"/> using default <c>LIBRAS-BR</c>.
    /// </summary>
    public static GeneratedGlbClip GenerateConceptClip(string conceptId, int targetFps = 30)
    {
        return GenerateConceptClip(conceptId, SignLocale.LibrasBr, targetFps);
    }

    /// <summary>
    /// Generates a validated <c>.glb</c> animation clip for an MVP <paramref name="conceptId"/> and <paramref name="locale"/>.
    /// </summary>
    public static GeneratedGlbClip GenerateConceptClip(string conceptId, string locale, int targetFps = 30)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conceptId);
        string normalized = conceptId.Trim().ToUpperInvariant();
        string normalizedLocale = NormalizeLocaleOrDefault(locale);

        ConceptMotionSpec spec = ResolveConceptSpec(normalized, normalizedLocale);

        Dictionary<string, Quaternion> neutral = CreateNeutralPose();
        Dictionary<string, Quaternion> peakOne = CreateConceptPose(spec, useSecondary: false);
        Dictionary<string, Quaternion> peakTwo = CreateConceptPose(spec, useSecondary: true);

        string clipName = string.Equals(normalizedLocale, SignLocale.LibrasBr, StringComparison.Ordinal)
            ? $"SIGN_{normalized}"
            : $"SIGN_{normalized}_{normalizedLocale.Replace('-', '_')}";

        SignAnimationClipRequest request = new(
            ClipName: clipName,
            Keyframes:
            [
                new BoneKeyframe(0.00f, neutral),
                new BoneKeyframe(0.28f, peakOne),
                new BoneKeyframe(0.68f, peakTwo),
                new BoneKeyframe(0.96f, neutral),
            ],
            TargetFps: targetFps,
            ApplyAnatomicalClamping: false,
            ApplyOneEuroSmoothing: false,
            ClipId: normalized);

        return AvatarAnimationBuilder.BuildGlb(request);
    }

    /// <summary>
    /// Generates a validated <c>.glb</c> fingerspelling animation clip for an ASCII letter <c>A–Z</c> in <c>LIBRAS-BR</c>.
    /// </summary>
    public static GeneratedGlbClip GenerateLetterClip(char letter, int targetFps = 30)
    {
        return GenerateLetterClip(letter, SignLocale.LibrasBr, targetFps);
    }

    /// <summary>
    /// Generates a validated <c>.glb</c> fingerspelling animation clip for an ASCII letter <c>A–Z</c> and <paramref name="locale"/>.
    /// </summary>
    public static GeneratedGlbClip GenerateLetterClip(char letter, string locale, int targetFps = 30)
    {
        char upper = char.ToUpperInvariant(letter);
        if (!LetterProfiles.TryGetValue(upper, out HandCurlProfile? baseProfile))
        {
            throw new ArgumentOutOfRangeException(nameof(letter), letter, "Fingerspelling letter must be in ASCII range A-Z.");
        }

        string normalizedLocale = NormalizeLocaleOrDefault(locale);
        bool isAsl = normalizedLocale.StartsWith(SignLocale.Asl, StringComparison.Ordinal);

        HandCurlProfile profile = isAsl && AslLetterOverrides.TryGetValue(upper, out HandCurlProfile? aslProfile)
            ? aslProfile
            : baseProfile;

        LimbWorldTarget readyLimb = new(
            UpperArmDir: new Vector3(-0.24f, -0.92f, 0.24f),
            ForeArmDir: new Vector3(0.14f, 0.78f, 0.60f),
            PalmNormal: new Vector3(0.08f, -0.32f, 0.94f));

        float letterShiftX = ((upper - 'A') % 5 - 2) * 0.03f;
        float aslShiftX = isAsl ? 0.07f : 0f;
        Vector3 letterHandDir = upper switch
        {
            'G' or 'H' or 'P' or 'Q' when !isAsl => new Vector3(0.68f, 0.12f, 0.72f),
            'G' or 'H' when isAsl => new Vector3(-0.72f, 0.18f, 0.67f),
            'P' or 'Q' when isAsl => new Vector3(0.14f, -0.52f, 0.84f),
            'J' or 'Z' => new Vector3(0.02f, 0.92f, 0.39f),
            _ => new Vector3(0.12f + letterShiftX + (isAsl ? 0.04f : 0f), isAsl ? 0.84f : 0.88f, isAsl ? 0.53f : 0.45f),
        };

        Vector3 palmNormal = isAsl
            ? upper switch
            {
                'C' or 'O' => new Vector3(-0.68f, -0.18f, 0.71f),
                'G' or 'H' => new Vector3(-0.35f, -0.20f, 0.91f),
                _ => new Vector3(-0.08f, -0.26f, 0.96f),
            }
            : new Vector3(0.06f, -0.34f, 0.94f);

        LimbWorldTarget holdStart = new(
            UpperArmDir: new Vector3(-0.24f, -0.91f, 0.28f),
            ForeArmDir: new Vector3(0.14f + letterShiftX + aslShiftX, isAsl ? 0.85f : 0.82f, isAsl ? 0.51f : 0.55f),
            PalmNormal: palmNormal,
            HandDir: letterHandDir);

        LimbWorldTarget holdEnd = upper switch
        {
            'J' => new LimbWorldTarget(
                UpperArmDir: new Vector3(-0.20f, -0.90f, 0.32f),
                ForeArmDir: new Vector3(isAsl ? 0.34f : 0.28f, isAsl ? 0.66f : 0.72f, 0.63f),
                PalmNormal: new Vector3(0.25f, -0.25f, 0.93f),
                HandDir: new Vector3(0.35f, 0.65f, 0.67f)),
            'Z' => new LimbWorldTarget(
                UpperArmDir: new Vector3(-0.28f, -0.90f, 0.30f),
                ForeArmDir: new Vector3(isAsl ? -0.16f : -0.08f, 0.78f, 0.62f),
                PalmNormal: new Vector3(0.05f, -0.30f, 0.95f),
                HandDir: new Vector3(-0.15f, 0.82f, 0.55f)),
            'H' when !isAsl => new LimbWorldTarget(
                UpperArmDir: new Vector3(-0.22f, -0.90f, 0.30f),
                ForeArmDir: new Vector3(0.24f, 0.76f, 0.60f),
                PalmNormal: new Vector3(0.18f, -0.20f, 0.96f),
                HandDir: new Vector3(0.45f, 0.42f, 0.78f)),
            _ => holdStart,
        };

        Dictionary<string, Quaternion> startPose = CreateSingleRightHandPose(readyLimb, RelaxedHand);
        Dictionary<string, Quaternion> peakOne = CreateSingleRightHandPose(holdStart, profile);
        Dictionary<string, Quaternion> peakTwo = CreateSingleRightHandPose(holdEnd, profile);

        string clipName = string.Equals(normalizedLocale, SignLocale.LibrasBr, StringComparison.Ordinal)
            ? $"LETTER_{upper}"
            : $"LETTER_{upper}_{normalizedLocale.Replace('-', '_')}";

        SignAnimationClipRequest request = new(
            ClipName: clipName,
            Keyframes:
            [
                new BoneKeyframe(0.00f, startPose),
                new BoneKeyframe(0.16f, peakOne),
                new BoneKeyframe(0.46f, peakTwo),
                new BoneKeyframe(0.62f, startPose),
            ],
            TargetFps: targetFps,
            ApplyAnatomicalClamping: false,
            ApplyOneEuroSmoothing: false,
            ClipId: $"LETTER_{upper}");

        return AvatarAnimationBuilder.BuildGlb(request);
    }

    private static Dictionary<string, Quaternion> CreateNeutralPose()
    {
        (Quaternion rArm, Quaternion rFore, Quaternion rHand) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: false,
            RightIdleLimb.UpperArmDir,
            RightIdleLimb.ForeArmDir,
            RightIdleLimb.PalmNormal,
            RightIdleLimb.HandDir);

        (Quaternion lArm, Quaternion lFore, Quaternion lHand) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: true,
            LeftIdleLimb.UpperArmDir,
            LeftIdleLimb.ForeArmDir,
            LeftIdleLimb.PalmNormal,
            LeftIdleLimb.HandDir);

        Dictionary<string, Quaternion> pose = new(40, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.Head] = Quaternion.Identity,
            [HumanoidBoneNames.RightArm] = rArm,
            [HumanoidBoneNames.RightForeArm] = rFore,
            [HumanoidBoneNames.RightHand] = rHand,
            [HumanoidBoneNames.LeftArm] = lArm,
            [HumanoidBoneNames.LeftForeArm] = lFore,
            [HumanoidBoneNames.LeftHand] = lHand,
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, RelaxedHand);
        ApplyFingerCurls(pose, HumanoidBoneNames.LeftHand, RelaxedHand);
        return pose;
    }

    private static Dictionary<string, Quaternion> CreateConceptPose(ConceptMotionSpec spec, bool useSecondary)
    {
        LimbWorldTarget rTarget = useSecondary ? spec.RightPeakTwo : spec.RightPeakOne;
        LimbWorldTarget lTarget = useSecondary ? spec.LeftPeakTwo : spec.LeftPeakOne;

        (Quaternion rArm, Quaternion rFore, Quaternion rHand) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: false,
            rTarget.UpperArmDir,
            rTarget.ForeArmDir,
            rTarget.PalmNormal,
            rTarget.HandDir);

        (Quaternion lArm, Quaternion lFore, Quaternion lHand) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: true,
            lTarget.UpperArmDir,
            lTarget.ForeArmDir,
            lTarget.PalmNormal,
            lTarget.HandDir);

        Dictionary<string, Quaternion> pose = new(40, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.Head] = JointAngleLimits.CreateFromEulerDegrees(spec.HeadPitch, spec.HeadYaw, 0f),
            [HumanoidBoneNames.RightArm] = rArm,
            [HumanoidBoneNames.RightForeArm] = rFore,
            [HumanoidBoneNames.RightHand] = rHand,
            [HumanoidBoneNames.LeftArm] = lArm,
            [HumanoidBoneNames.LeftForeArm] = lFore,
            [HumanoidBoneNames.LeftHand] = lHand,
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, spec.RightHand);
        ApplyFingerCurls(pose, HumanoidBoneNames.LeftHand, spec.LeftHand);
        return pose;
    }

    private static Dictionary<string, Quaternion> CreateSingleRightHandPose(
        LimbWorldTarget rightLimb,
        HandCurlProfile handProfile)
    {
        (Quaternion rArm, Quaternion rFore, Quaternion rHand) = BoneKinematicsCalculator.SolveLimbFromWorldDirections(
            isLeftHand: false,
            rightLimb.UpperArmDir,
            rightLimb.ForeArmDir,
            rightLimb.PalmNormal,
            rightLimb.HandDir);

        Dictionary<string, Quaternion> pose = new(20, StringComparer.Ordinal)
        {
            [HumanoidBoneNames.RightArm] = rArm,
            [HumanoidBoneNames.RightForeArm] = rFore,
            [HumanoidBoneNames.RightHand] = rHand,
        };

        ApplyFingerCurls(pose, HumanoidBoneNames.RightHand, handProfile);
        return pose;
    }

    private static void ApplyFingerCurls(
        Dictionary<string, Quaternion> pose,
        string handPrefix,
        HandCurlProfile profile)
    {
        bool isLeft = string.Equals(handPrefix, HumanoidBoneNames.LeftHand, StringComparison.Ordinal);
        ApplySingleFinger(pose, handPrefix, "Thumb", profile.ThumbCurl, isThumb: true, isLeft);
        ApplySingleFinger(pose, handPrefix, "Index", profile.IndexCurl, isThumb: false, isLeft);
        ApplySingleFinger(pose, handPrefix, "Middle", profile.MiddleCurl, isThumb: false, isLeft);
        ApplySingleFinger(pose, handPrefix, "Ring", profile.RingCurl, isThumb: false, isLeft);
        ApplySingleFinger(pose, handPrefix, "Pinky", profile.PinkyCurl, isThumb: false, isLeft);
    }

    private static void ApplySingleFinger(
        Dictionary<string, Quaternion> pose,
        string handPrefix,
        string fingerName,
        float curlDeg,
        bool isThumb,
        bool isLeft)
    {
        float p1 = isThumb ? curlDeg * 0.50f : curlDeg * 0.85f;
        float p2 = isThumb ? curlDeg * 0.65f : curlDeg * 1.00f;
        float p3 = curlDeg * 0.72f;
        float yaw1 = isThumb ? (isLeft ? -curlDeg * 0.22f : curlDeg * 0.22f) : 0f;

        pose[$"{handPrefix}{fingerName}1"] = JointAngleLimits.CreateFromEulerDegrees(p1, yaw1, 0f);
        pose[$"{handPrefix}{fingerName}2"] = JointAngleLimits.CreateFromEulerDegrees(p2, 0f, 0f);
        pose[$"{handPrefix}{fingerName}3"] = JointAngleLimits.CreateFromEulerDegrees(p3, 0f, 0f);
    }

    private static LimbWorldTarget MirrorLeft(LimbWorldTarget right)
    {
        return new LimbWorldTarget(
            UpperArmDir: new Vector3(-right.UpperArmDir.X, right.UpperArmDir.Y, right.UpperArmDir.Z),
            ForeArmDir: new Vector3(-right.ForeArmDir.X, right.ForeArmDir.Y, right.ForeArmDir.Z),
            PalmNormal: new Vector3(-right.PalmNormal.X, right.PalmNormal.Y, right.PalmNormal.Z),
            HandDir: right.HandDir.HasValue
                ? new Vector3(-right.HandDir.Value.X, right.HandDir.Value.Y, right.HandDir.Value.Z)
                : null);
    }

    private static ConceptMotionSpec OneHand(
        LimbWorldTarget rightOne,
        LimbWorldTarget rightTwo,
        HandCurlProfile rightHand,
        float headPitch = 0f,
        float headYaw = 0f)
    {
        return new ConceptMotionSpec(rightOne, rightTwo, LeftIdleLimb, LeftIdleLimb, rightHand, RelaxedHand, headPitch, headYaw);
    }

    private static ConceptMotionSpec TwoHandSymmetric(
        LimbWorldTarget rightOne,
        LimbWorldTarget rightTwo,
        HandCurlProfile handProfile,
        float headPitch = 0f,
        float headYaw = 0f)
    {
        return new ConceptMotionSpec(
            rightOne,
            rightTwo,
            MirrorLeft(rightOne),
            MirrorLeft(rightTwo),
            handProfile,
            handProfile,
            headPitch,
            headYaw);
    }

    private static Dictionary<string, ConceptMotionSpec> BuildConceptSpecs()
    {
        LimbWorldTarget helloWaveA = new(new(-0.34f, -0.78f, 0.35f), new(-0.18f, 0.90f, 0.38f), new(0.08f, -0.15f, 0.98f));
        LimbWorldTarget helloWaveB = new(new(-0.42f, -0.76f, 0.32f), new(-0.38f, 0.84f, 0.38f), new(0.18f, -0.15f, 0.97f));

        LimbWorldTarget chinTap = new(new(-0.18f, -0.86f, 0.48f), new(0.56f, 0.78f, 0.28f), new(0.32f, -0.45f, 0.83f));
        LimbWorldTarget chinForward = new(new(-0.20f, -0.88f, 0.42f), new(0.28f, 0.42f, 0.86f), new(0.15f, -0.45f, 0.88f));

        LimbWorldTarget chestNear = new(new(-0.16f, -0.92f, 0.35f), new(0.68f, 0.45f, 0.58f), new(-0.12f, 0.05f, -0.99f));
        LimbWorldTarget chestLow = new(new(-0.18f, -0.94f, 0.28f), new(0.64f, 0.22f, 0.74f), new(-0.15f, 0.15f, -0.97f));

        LimbWorldTarget forwardPoint = new(new(-0.20f, -0.90f, 0.38f), new(0.12f, 0.22f, 0.97f), new(0.05f, 0.90f, 0.43f));
        LimbWorldTarget upwardSign = new(new(-0.24f, -0.88f, 0.40f), new(0.18f, 0.78f, 0.60f), new(0.12f, 0.30f, 0.95f));

        LimbWorldTarget wantOut = new(new(-0.18f, -0.92f, 0.32f), new(0.28f, 0.25f, 0.92f), new(0.18f, 0.92f, 0.35f));
        LimbWorldTarget wantIn = new(new(-0.16f, -0.94f, 0.25f), new(0.45f, 0.35f, 0.82f), new(0.22f, 0.88f, 0.42f));

        LimbWorldTarget helpLeftA = new(new(0.18f, -0.92f, 0.35f), new(-0.55f, 0.22f, 0.81f), new(0.08f, 0.94f, 0.33f));
        LimbWorldTarget helpLeftB = new(new(0.18f, -0.88f, 0.42f), new(-0.52f, 0.42f, 0.74f), new(0.08f, 0.94f, 0.33f));
        LimbWorldTarget helpRightA = new(new(-0.18f, -0.90f, 0.38f), new(0.58f, 0.26f, 0.77f), new(-0.75f, 0.40f, 0.52f));
        LimbWorldTarget helpRightB = new(new(-0.18f, -0.86f, 0.45f), new(0.55f, 0.46f, 0.70f), new(-0.75f, 0.40f, 0.52f));

        LimbWorldTarget headA = new(new(-0.22f, -0.78f, 0.56f), new(0.52f, 0.82f, 0.24f), new(0.30f, 0.20f, 0.93f));
        LimbWorldTarget headB = new(new(-0.24f, -0.82f, 0.50f), new(0.42f, 0.80f, 0.42f), new(0.20f, 0.25f, 0.95f));

        Dictionary<string, ConceptMotionSpec> specs = new(StringComparer.OrdinalIgnoreCase)
        {
            // 2.1 Saudações e Cortesia (6)
            ["GREETING_HELLO"] = OneHand(helloWaveA, helloWaveB, OpenPalmHand, headPitch: -3f),
            ["COURTESY_THANK_YOU"] = OneHand(chinTap, chinForward, OpenPalmHand, headPitch: 6f),
            ["COURTESY_PLEASE"] = OneHand(chestNear, chestLow, OpenPalmHand),
            ["COURTESY_SORRY"] = OneHand(chestNear, chestLow, ClosedFistHand, headPitch: 8f),
            ["RESPONSE_YES"] = OneHand(upwardSign, forwardPoint, ClosedFistHand, headPitch: 12f),
            ["RESPONSE_NO"] = OneHand(upwardSign, helloWaveB, PointIndexHand, headYaw: 16f),

            // 2.2 Pronomes e Núcleo Frasal (7)
            ["PRONOUN_I"] = OneHand(chestNear, chestNear, PointIndexHand),
            ["PRONOUN_YOU"] = OneHand(upwardSign, forwardPoint, PointIndexHand),
            ["VERB_WANT"] = TwoHandSymmetric(wantOut, wantIn, ClawHand),
            ["NOUN_WATER"] = OneHand(chinTap, new(new(-0.18f, -0.88f, 0.45f), new(0.50f, 0.75f, 0.42f), new(0.28f, -0.35f, 0.89f)), WShapeHand),
            ["VERB_NEED"] = OneHand(upwardSign, new(new(-0.20f, -0.92f, 0.32f), new(0.20f, 0.35f, 0.92f), new(0.20f, -0.45f, 0.87f)), ClawHand),
            ["VERB_UNDERSTAND"] = OneHand(headA, headB, PointIndexHand, headPitch: 5f),
            ["VERB_WAIT"] = TwoHandSymmetric(wantOut, chinForward, OpenPalmHand),

            // 2.3 Verbos Direcionais (4)
            ["VERB_HELP"] = new(helpRightA, helpRightB, helpLeftA, helpLeftB, ClosedFistHand, OpenPalmHand),
            ["VERB_GIVE"] = OneHand(wantIn, forwardPoint, FlatPinchHand),
            ["VERB_ASK"] = OneHand(upwardSign, forwardPoint, PointIndexHand, headPitch: -5f),
            ["VERB_TELL"] = OneHand(chinTap, forwardPoint, PointIndexHand),

            // 2.4 Apoio à Triagem Médica (10)
            ["SYMPTOM_PAIN"] = TwoHandSymmetric(chestNear, wantIn, PointIndexHand, headPitch: 6f),
            ["NOUN_HEAD"] = OneHand(headA, headB, FlatPinchHand),
            ["NOUN_CHEST"] = OneHand(chestNear, new(new(-0.18f, -0.92f, 0.36f), new(0.58f, 0.42f, 0.69f), new(-0.10f, 0.10f, -0.98f)), OpenPalmHand),
            ["NOUN_STOMACH"] = TwoHandSymmetric(chestLow, wantIn, OpenPalmHand),
            ["NOUN_DOCTOR"] = new(helpRightA, helpRightB, helpLeftA, helpLeftA, FlatPinchHand, OpenPalmHand),
            ["NOUN_HOSPITAL"] = OneHand(new(new(-0.26f, -0.86f, 0.42f), new(0.28f, 0.65f, 0.70f), new(0.75f, 0.15f, 0.64f)), upwardSign, WShapeHand),
            ["NOUN_MEDICINE"] = new(helpRightA, helpRightB, helpLeftA, helpLeftB, PointIndexHand, OpenPalmHand),
            ["URGENCY_EMERGENCY"] = TwoHandSymmetric(helloWaveA, helloWaveB, FiveSpreadHand, headPitch: -4f),
            ["STATUS_BETTER"] = OneHand(chinTap, upwardSign, OpenPalmHand),
            ["STATUS_WORSE"] = TwoHandSymmetric(wantOut, chestLow, ClawHand, headPitch: 6f),
        };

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

            float sweep = ((index % 4) - 1.5f) * 0.12f;
            float lift = 0.25f + (index % 3) * 0.22f;

            LimbWorldTarget p1 = new(
                UpperArmDir: new Vector3(-0.20f, -0.90f, 0.34f),
                ForeArmDir: new Vector3(0.24f + sweep, lift, 0.85f),
                PalmNormal: new Vector3(0.20f, 0.15f, 0.96f));
            LimbWorldTarget p2 = new(
                UpperArmDir: new Vector3(-0.22f, -0.92f, 0.30f),
                ForeArmDir: new Vector3(0.36f - sweep, lift + 0.18f, 0.76f),
                PalmNormal: new Vector3(0.12f, 0.35f, 0.92f));

            specs[concept.ConceptId] = twoHanded
                ? TwoHandSymmetric(p1, p2, handProfile)
                : OneHand(p1, p2, handProfile);
        }

        return specs;
    }

    private static Dictionary<char, HandCurlProfile> BuildLetterProfiles()
    {
        return new Dictionary<char, HandCurlProfile>(26)
        {
            ['A'] = new(14f, 88f, 88f, 88f, 88f),
            ['B'] = new(62f, 4f, 4f, 4f, 4f),
            ['C'] = new(26f, 48f, 50f, 52f, 52f),
            ['D'] = new(44f, 4f, 76f, 80f, 82f),
            ['E'] = new(68f, 72f, 74f, 76f, 78f),
            ['F'] = new(42f, 64f, 6f, 6f, 6f),
            ['G'] = new(30f, 6f, 86f, 88f, 88f),
            ['H'] = new(48f, 8f, 10f, 86f, 88f),
            ['I'] = new(56f, 86f, 88f, 88f, 4f),
            ['J'] = new(54f, 86f, 88f, 88f, 6f),
            ['K'] = new(34f, 6f, 22f, 86f, 88f),
            ['L'] = new(6f, 4f, 86f, 88f, 88f),
            ['M'] = new(64f, 58f, 58f, 58f, 88f),
            ['N'] = new(60f, 56f, 56f, 88f, 88f),
            ['O'] = new(38f, 60f, 62f, 64f, 66f),
            ['P'] = new(32f, 10f, 34f, 86f, 88f),
            ['Q'] = new(24f, 12f, 86f, 88f, 88f),
            ['R'] = new(54f, 12f, 18f, 86f, 88f),
            ['S'] = new(70f, 90f, 90f, 90f, 90f),
            ['T'] = new(48f, 74f, 86f, 88f, 88f),
            ['U'] = new(58f, 6f, 6f, 86f, 88f),
            ['V'] = new(56f, 5f, 5f, 86f, 88f),
            ['W'] = new(60f, 6f, 6f, 6f, 86f),
            ['X'] = new(52f, 46f, 86f, 88f, 88f),
            ['Y'] = new(8f, 86f, 88f, 88f, 4f),
            ['Z'] = new(54f, 8f, 86f, 88f, 88f),
        };
    }

    private static string NormalizeLocaleOrDefault(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return SignLocale.LibrasBr;
        }

        try
        {
            return SignLocale.Parse(locale).Code;
        }
        catch (ArgumentException)
        {
            return SignLocale.LibrasBr;
        }
    }

    private static ConceptMotionSpec ResolveConceptSpec(string conceptId, string normalizedLocale)
    {
        if (!ConceptSpecs.TryGetValue(conceptId, out ConceptMotionSpec? baseSpec))
        {
            throw new KeyNotFoundException($"Unknown MVP conceptId '{conceptId}'.");
        }

        if (RegionalConceptOverrides.TryGetValue((normalizedLocale, conceptId), out ConceptMotionSpec? regionalSpec))
        {
            return regionalSpec;
        }

        if (normalizedLocale.StartsWith(SignLocale.Asl, StringComparison.Ordinal))
        {
            if (AslConceptOverrides.TryGetValue(conceptId, out ConceptMotionSpec? aslSpec))
            {
                return aslSpec;
            }

            return AdaptConceptForAsl(baseSpec);
        }

        return baseSpec;
    }

    private static ConceptMotionSpec AdaptConceptForAsl(ConceptMotionSpec baseSpec)
    {
        static LimbWorldTarget ShiftLimb(LimbWorldTarget t) => new(
            UpperArmDir: Vector3.Normalize(new Vector3(t.UpperArmDir.X - 0.05f, t.UpperArmDir.Y, t.UpperArmDir.Z + 0.04f)),
            ForeArmDir: Vector3.Normalize(new Vector3(t.ForeArmDir.X - 0.06f, t.ForeArmDir.Y + 0.05f, t.ForeArmDir.Z)),
            PalmNormal: Vector3.Normalize(new Vector3(t.PalmNormal.X - 0.08f, t.PalmNormal.Y, t.PalmNormal.Z)),
            HandDir: t.HandDir);

        return new ConceptMotionSpec(
            RightPeakOne: ShiftLimb(baseSpec.RightPeakOne),
            RightPeakTwo: ShiftLimb(baseSpec.RightPeakTwo),
            LeftPeakOne: baseSpec.LeftPeakOne,
            LeftPeakTwo: baseSpec.LeftPeakTwo,
            RightHand: baseSpec.RightHand,
            LeftHand: baseSpec.LeftHand,
            HeadPitch: baseSpec.HeadPitch,
            HeadYaw: baseSpec.HeadYaw);
    }

    private static Dictionary<string, ConceptMotionSpec> BuildAslConceptOverrides()
    {
        LimbWorldTarget saluteForehead = new(new(-0.30f, -0.72f, 0.42f), new(-0.08f, 0.92f, 0.36f), new(0.15f, -0.20f, 0.97f));
        LimbWorldTarget saluteOut = new(new(-0.36f, -0.76f, 0.46f), new(-0.24f, 0.86f, 0.45f), new(0.22f, -0.18f, 0.96f));
        LimbWorldTarget chinForwardAsl = new(new(-0.22f, -0.84f, 0.48f), new(0.32f, 0.56f, 0.76f), new(0.05f, 0.42f, -0.90f));
        LimbWorldTarget chestWantAslA = new(new(-0.20f, -0.90f, 0.38f), new(0.24f, 0.28f, 0.93f), new(0.08f, 0.92f, 0.38f));
        LimbWorldTarget chestWantAslB = new(new(-0.18f, -0.92f, 0.32f), new(0.46f, 0.42f, 0.78f), new(0.12f, 0.88f, 0.46f));
        LimbWorldTarget waterTapA = new(new(-0.18f, -0.86f, 0.46f), new(0.54f, 0.80f, 0.25f), new(-0.35f, -0.25f, 0.90f));
        LimbWorldTarget waterTapB = new(new(-0.18f, -0.88f, 0.42f), new(0.48f, 0.76f, 0.44f), new(-0.32f, -0.22f, 0.92f));
        LimbWorldTarget helpLeftAslA = new(new(0.16f, -0.92f, 0.36f), new(-0.50f, 0.18f, 0.84f), new(0.04f, 0.96f, 0.28f));
        LimbWorldTarget helpLeftAslB = new(new(0.16f, -0.86f, 0.44f), new(-0.48f, 0.52f, 0.70f), new(0.04f, 0.96f, 0.28f));
        LimbWorldTarget helpRightAslA = new(new(-0.16f, -0.90f, 0.40f), new(0.52f, 0.24f, 0.81f), new(-0.82f, 0.32f, 0.47f));
        LimbWorldTarget helpRightAslB = new(new(-0.16f, -0.84f, 0.48f), new(0.50f, 0.56f, 0.66f), new(-0.82f, 0.32f, 0.47f));

        return new Dictionary<string, ConceptMotionSpec>(StringComparer.OrdinalIgnoreCase)
        {
            ["GREETING_HELLO"] = OneHand(saluteForehead, saluteOut, OpenPalmHand, headPitch: -2f),
            ["COURTESY_THANK_YOU"] = OneHand(chinForwardAsl, saluteOut, OpenPalmHand, headPitch: 4f),
            ["VERB_WANT"] = TwoHandSymmetric(chestWantAslA, chestWantAslB, ClawHand),
            ["NOUN_WATER"] = OneHand(waterTapA, waterTapB, WShapeHand),
            ["VERB_HELP"] = new(helpRightAslA, helpRightAslB, helpLeftAslA, helpLeftAslB, ClosedFistHand, OpenPalmHand),
        };
    }

    private static Dictionary<(string Locale, string ConceptId), ConceptMotionSpec> BuildRegionalConceptOverrides()
    {
        LimbWorldTarget baOne = new(new(-0.22f, -0.88f, 0.40f), new(0.32f, 0.46f, 0.82f), new(0.24f, 0.32f, 0.91f));
        LimbWorldTarget baTwo = new(new(-0.24f, -0.90f, 0.36f), new(0.42f, 0.58f, 0.70f), new(0.18f, 0.40f, 0.90f));
        LimbWorldTarget spOne = new(new(-0.18f, -0.90f, 0.38f), new(0.18f, 0.36f, 0.91f), new(0.12f, 0.28f, 0.95f));
        LimbWorldTarget spTwo = new(new(-0.20f, -0.88f, 0.44f), new(0.28f, 0.52f, 0.80f), new(0.16f, 0.34f, 0.92f));

        return new Dictionary<(string Locale, string ConceptId), ConceptMotionSpec>
        {
            [(SignLocale.LibrasBa, "NOUN_HOME")] = TwoHandSymmetric(baOne, baTwo, OpenPalmHand),
            [(SignLocale.LibrasBa, "NOUN_FAMILY")] = TwoHandSymmetric(baOne, baTwo, FlatPinchHand),
            [(SignLocale.LibrasBa, "NOUN_WORK")] = TwoHandSymmetric(baOne, baTwo, ClosedFistHand),
            [(SignLocale.LibrasSp, "NOUN_HOME")] = TwoHandSymmetric(spOne, spTwo, OpenPalmHand),
            [(SignLocale.LibrasSp, "NOUN_FAMILY")] = TwoHandSymmetric(spOne, spTwo, FlatPinchHand),
            [(SignLocale.LibrasSp, "NOUN_WORK")] = TwoHandSymmetric(spOne, spTwo, ClosedFistHand),
        };
    }

    private static Dictionary<char, HandCurlProfile> BuildAslLetterOverrides()
    {
        // Distinct manual alphabet handshapes between LIBRAS and ASL (e.g., F, G, H, M, N, P, Q, T, X)
        return new Dictionary<char, HandCurlProfile>
        {
            ['F'] = new(44f, 58f, 6f, 6f, 6f),
            ['G'] = new(24f, 8f, 88f, 88f, 88f),
            ['H'] = new(42f, 6f, 6f, 88f, 88f),
            ['M'] = new(74f, 68f, 68f, 68f, 88f),
            ['N'] = new(70f, 64f, 64f, 88f, 88f),
            ['P'] = new(28f, 8f, 40f, 88f, 88f),
            ['Q'] = new(20f, 16f, 88f, 88f, 88f),
            ['T'] = new(56f, 66f, 88f, 88f, 88f),
            ['X'] = new(58f, 54f, 88f, 88f, 88f),
        };
    }
}
