using MessagePack;

namespace SignBridge.Core.Contracts;

/// <summary>
/// Immutable semantic-pivot packet exchanged across sign languages (LIBRAS <-> ASL) preserving directional vectors and facial blendshapes.
/// </summary>
[MessagePackObject]
public sealed record SignToSignPacketDto
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("senderId")]
    public required string SenderId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("sourceLanguage")]
    public required string SourceLanguage { get; init; }

    [Key("targetLanguage")]
    public required string TargetLanguage { get; init; }

    [Key("conceptId")]
    public required string ConceptId { get; init; }

    [Key("gloss")]
    public required string Gloss { get; init; }

    [Key("directionalVector")]
    public string? DirectionalVector { get; init; }

    [Key("fingerspellingWord")]
    public string? FingerspellingWord { get; init; }

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];
}
