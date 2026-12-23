using System.Text.Json;
using System.Text.Json.Serialization;
using MessagePack;
using SignBridge.Core.Pivot;

namespace SignBridge.Api.Room;

/// <summary>
/// STUN/TURN server descriptor returned to WebRTC clients by <c>GET /api/room/ice-config</c>.
/// </summary>
public sealed record IceServerConfigDto(
    IReadOnlyList<string> Urls,
    string? Username = null,
    string? Credential = null);

public sealed record IceConfigResponseDto(
    IReadOnlyList<IceServerConfigDto> IceServers,
    bool TurnConfigured,
    bool EphemeralCredentials = false,
    int? TtlSeconds = null);

/// <summary>
/// HTTP request for medical communication-support triage evaluation (LGPD: landmarks and 52 numerical blendshapes only).
/// </summary>
public sealed record MedicalTriageHttpRequest
{
    public bool ConsentAccepted { get; init; }

    public string ConsentVersion { get; init; } = "lgpd-v1";

    public IReadOnlyList<float>? HandPositionGltf { get; init; }

    public IReadOnlyList<float>? PoseWorldLandmarks { get; init; }

    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];

    public bool UseRightHand { get; init; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public sealed record MedicalTriageHttpResponse(
    string Region,
    float Distance,
    float RegionRadius,
    bool IsColliding,
    float PainScore,
    bool ShouldAlert,
    bool RequiresHumanConfirmation,
    string Disclaimer,
    string? SuggestedPrompt);

[MessagePackObject]
public sealed record RoomParticipantDto
{
    [Key("connectionId")]
    public required string ConnectionId { get; init; }

    [Key("displayName")]
    public required string DisplayName { get; init; }

    [Key("locale")]
    public required string Locale { get; init; }
}

[MessagePackObject]
public sealed record RoomJoinedDto
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("selfConnectionId")]
    public required string SelfConnectionId { get; init; }

    [Key("participants")]
    public IReadOnlyList<RoomParticipantDto> Participants { get; init; } = [];
}

[MessagePackObject]
public sealed record WebRtcSignalDto
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("fromConnectionId")]
    public required string FromConnectionId { get; init; }

    [Key("targetConnectionId")]
    public string? TargetConnectionId { get; init; }

    [Key("signalType")]
    public required string SignalType { get; init; }

    [Key("payloadJson")]
    public required string PayloadJson { get; init; }
}

[MessagePackObject]
public sealed record LiveBlendshapesRelayDto
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("senderId")]
    public required string SenderId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];
}

[MessagePackObject]
public sealed record RoomTriageAlertDto
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("senderId")]
    public required string SenderId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("region")]
    public required string Region { get; init; }

    [Key("painScore")]
    public float PainScore { get; init; }

    [Key("shouldAlert")]
    public bool ShouldAlert { get; init; }

    [Key("requiresHumanConfirmation")]
    public bool RequiresHumanConfirmation { get; init; }

    [Key("disclaimer")]
    public required string Disclaimer { get; init; }

    [Key("suggestedPrompt")]
    public string? SuggestedPrompt { get; init; }
}

[MessagePackObject]
public sealed record DirectConceptSignRequest
{
    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("conceptId")]
    public string? ConceptId { get; init; }

    [Key("sourceGloss")]
    public string? SourceGloss { get; init; }

    [Key("sourceLocale")]
    public string SourceLocale { get; init; } = SignLocale.LibrasBr;

    [Key("directionalVector")]
    public string? DirectionalVector { get; init; }

    [Key("isProperNoun")]
    public bool IsProperNoun { get; init; }

    [Key("properNounText")]
    public string? ProperNounText { get; init; }

    [Key("timestampMs")]
    public long TimestampMs { get; init; }

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];
}

[MessagePackObject]
public sealed record RoomChatMessageDto
{
    [Key("messageId")]
    public required string MessageId { get; init; }

    [Key("roomId")]
    public required string RoomId { get; init; }

    [Key("senderId")]
    public required string SenderId { get; init; }

    [Key("senderName")]
    public required string SenderName { get; init; }

    [Key("text")]
    public required string Text { get; init; }

    [Key("kind")]
    public required string Kind { get; init; }

    [Key("originLabel")]
    public required string OriginLabel { get; init; }

    [Key("timestampMs")]
    public long TimestampMs { get; init; }
}

/// <summary>What the avatar of the other person did with a message: <c>signing</c>, <c>signed</c> or <c>text-only</c>.</summary>
[MessagePackObject]
public sealed record SigningReportDto
{
    [Key("messageId")]
    public required string MessageId { get; init; }

    [Key("state")]
    public required string State { get; init; }
}
