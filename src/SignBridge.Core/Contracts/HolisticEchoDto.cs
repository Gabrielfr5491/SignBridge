using MessagePack;

namespace SignBridge.Core.Contracts;

/// <summary>
/// Immutable walking-skeleton echo returned by the SignalR hub to confirm 30 FPS binary round-trip and drive avatar left-hand motion.
/// </summary>
[MessagePackObject]
public sealed record HolisticEchoDto
{
    [Key("sessionId")]
    public required string SessionId { get; init; }

    [Key("clientTimestampMs")]
    public required long ClientTimestampMs { get; init; }

    [Key("serverTimestampMs")]
    public required long ServerTimestampMs { get; init; }

    [Key("frameSequence")]
    public required long FrameSequence { get; init; }

    [Key("hasLeftHand")]
    public bool HasLeftHand { get; init; }

    [Key("leftHandWorldLandmarks")]
    public IReadOnlyList<float> LeftHandWorldLandmarks { get; init; } = [];

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];
}

