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
/// What a skeletal clip alone cannot say: when the hands start and finish the sign (outside that window they are being
/// raised or lowered) and the ARKit face weights of each frame.
/// </summary>
public sealed record SignPerformance(
    float SignStartSeconds,
    float SignEndSeconds,
    int FaceFps,
    IReadOnlyDictionary<string, IReadOnlyList<float>> FaceChannels);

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
    string? ClipId = null,
    SignPerformance? Performance = null);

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
/// Validated procedural concept clips (40) and manual alphabet letter clips (26).
/// </summary>
public sealed record MvpClipLibrary(
    IReadOnlyDictionary<string, GeneratedGlbClip> ConceptClips,
    IReadOnlyDictionary<char, GeneratedGlbClip> LetterClips);
