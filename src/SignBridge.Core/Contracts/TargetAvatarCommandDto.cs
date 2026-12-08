using MessagePack;

namespace SignBridge.Core.Contracts;

/// <summary>
/// Immutable playback instruction delivered to the Three.js 3D avatar viewer (clip queue, fingerspelling fallback, and live blendshapes).
/// </summary>
[MessagePackObject]
public sealed record TargetAvatarCommandDto
{
    [Key("commandId")]
    public required string CommandId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("targetLanguage")]
    public required string TargetLanguage { get; init; }

    [Key("conceptId")]
    public required string ConceptId { get; init; }

    [Key("animationClipUrl")]
    public string? AnimationClipUrl { get; init; }

    [Key("fingerspellingFallback")]
    public string? FingerspellingFallback { get; init; }

    [Key("directionalVector")]
    public string? DirectionalVector { get; init; }

    [Key("crossFadeSeconds")]
    public float CrossFadeSeconds { get; init; } = 0.22f;

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];

    [Key("subtitleText")]
    public required string SubtitleText { get; init; }

    [Key("senderName")]
    public string? SenderName { get; init; }

    [Key("originLabel")]
    public string? OriginLabel { get; init; }
}
