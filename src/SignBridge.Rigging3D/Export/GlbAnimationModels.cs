using System.Numerics;
using SignBridge.Core.Geometry;

namespace SignBridge.Rigging3D.Export;

/// <summary>
/// Single timestamped pose keyframe mapping humanoid bone names to local rotation quaternions.
/// </summary>
public sealed record BoneKeyframe(
    float TimeSeconds,
    IReadOnlyDictionary<string, Quaternion> BoneRotations);

/// <summary>
/// Specification for building and validating a glTF 2.0 binary (<c>.glb</c>) skeletal animation clip.
/// </summary>
public sealed record SignAnimationClipRequest(
    string ClipName,
    IReadOnlyList<BoneKeyframe> Keyframes,
    int TargetFps = 30,
    bool ApplyAnatomicalClamping = true,
    bool ApplyOneEuroSmoothing = false,
    OneEuroFilterOptions? SmoothingOptions = null,
    string? ClipId = null);

/// <summary>
/// Strict glTF 2.0 binary validation outcome produced before any <c>.glb</c> clip is served.
/// </summary>
public sealed record GlbValidationResult(
    bool IsValid,
    int AnimationCount,
    int NodeCount,
    int ChannelCount,
    IReadOnlyList<string> Errors);

/// <summary>
/// Validated glTF 2.0 binary animation clip ready for storage or HTTP delivery.
/// </summary>
public sealed record GeneratedGlbClip(
    string ClipId,
    string ClipName,
    float DurationSeconds,
    int FrameCount,
    ReadOnlyMemory<byte> GlbBytes,
    GlbValidationResult Validation);

/// <summary>
/// Complete initial library of validated MVP concept clips (40) and manual alphabet letter clips (26).
/// </summary>
public sealed record MvpClipLibrary(
    IReadOnlyDictionary<string, GeneratedGlbClip> ConceptClips,
    IReadOnlyDictionary<char, GeneratedGlbClip> LetterClips);

/// <summary>
/// Locale-indexed library of validated MVP concept and alphabet clips supporting LIBRAS vs. ASL articulation
/// and regional dialect variants.
/// </summary>
public sealed record MvpLocalizedClipLibrary(
    IReadOnlyDictionary<(string Locale, string ConceptId), GeneratedGlbClip> ConceptClips,
    IReadOnlyDictionary<(string Locale, char Letter), GeneratedGlbClip> LetterClips);
