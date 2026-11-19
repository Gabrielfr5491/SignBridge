using MessagePack;

namespace SignBridge.Core.Contracts;

/// <summary>
/// Immutable 30 FPS holistic landmark and blendshape frame streamed from the browser Web Worker to SignalR.
/// </summary>
[MessagePackObject]
public sealed record HolisticFramePayload
{
    [Key("sessionId")]
    public required string SessionId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("sourceLanguage")]
    public required string SourceLanguage { get; init; }

    [Key("isMirrored")]
    public bool IsMirrored { get; init; }

    [Key("poseWorldLandmarks")]
    public IReadOnlyList<float> PoseWorldLandmarks { get; init; } = [];

    [Key("leftHandWorldLandmarks")]
    public IReadOnlyList<float> LeftHandWorldLandmarks { get; init; } = [];

    [Key("rightHandWorldLandmarks")]
    public IReadOnlyList<float> RightHandWorldLandmarks { get; init; } = [];

    [Key("faceBlendshapes")]
    public IReadOnlyList<float> FaceBlendshapes { get; init; } = [];
}
