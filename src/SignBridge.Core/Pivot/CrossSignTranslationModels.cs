using SignBridge.Core.Contracts;

namespace SignBridge.Core.Pivot;

/// <summary>
/// Request to translate a sign or proper noun across sign languages/dialects via the semantic pivot.
/// </summary>
public sealed record CrossSignTranslationRequest
{
    public required string RoomId { get; init; }

    public required string SenderId { get; init; }

    public required long TimestampMs { get; init; }

    public required string SourceLocale { get; init; }

    public required string TargetLocale { get; init; }

    public string? ConceptId { get; init; }

    public string? SourceGloss { get; init; }

    public string? DirectionalVector { get; init; }

    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];

    public bool IsProperNoun { get; init; }

    public string? ProperNounText { get; init; }
}

/// <summary>
/// Single fingerspelling letter step resolved from the manual alphabet table.
/// </summary>
public sealed record FingerspellingStep(
    char Letter,
    string TargetPoseKey,
    string? AnimationClipUrl,
    string ValidationStatus);

/// <summary>
/// Complete cross-sign translation outcome combining wire packet, avatar playback command and audit metadata.
/// </summary>
public sealed record CrossSignTranslationResult(
    string ConceptId,
    SignToSignPacketDto Packet,
    TargetAvatarCommandDto AvatarCommand,
    bool IsFingerspelled,
    IReadOnlyList<FingerspellingStep> FingerspellingSteps,
    string SourceValidationStatus,
    string TargetValidationStatus,
    bool UsedRegionalFallback);
