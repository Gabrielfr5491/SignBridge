using SignBridge.Core.Geometry;

namespace SignBridge.ML;

/// <summary>
/// Calibrated velocity-hysteresis thresholds and window bounds for <see cref="KineticActionSpotter"/>.
/// </summary>
public sealed record KineticSpotterOptions(
    float StartSpeedThreshold = KineticSpotterOptions.DefaultStartSpeedThreshold,
    float EndSpeedThreshold = KineticSpotterOptions.DefaultEndSpeedThreshold,
    int MinActiveFrames = KineticSpotterOptions.DefaultMinActiveFrames,
    int MaxWindowFrames = KineticSpotterOptions.DefaultMaxWindowFrames,
    int QuietFramesToComplete = KineticSpotterOptions.DefaultQuietFramesToComplete,
    float DefaultDeltaTimeSeconds = KineticSpotterOptions.DefaultFrameDeltaSeconds)
{
    public const float DefaultStartSpeedThreshold = 0.35f;
    public const float DefaultEndSpeedThreshold = 0.18f;
    public const int DefaultMinActiveFrames = 6;
    public const int DefaultMaxWindowFrames = 90;
    public const int DefaultQuietFramesToComplete = 5;
    public const float DefaultFrameDeltaSeconds = 1f / 30f;

    public static KineticSpotterOptions Default { get; } = new();

    public KineticSpotterOptions Validate()
    {
        if (!float.IsFinite(EndSpeedThreshold) || EndSpeedThreshold <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(EndSpeedThreshold), EndSpeedThreshold, "Must be positive and finite.");
        }

        if (!float.IsFinite(StartSpeedThreshold) || StartSpeedThreshold <= EndSpeedThreshold)
        {
            throw new ArgumentOutOfRangeException(nameof(StartSpeedThreshold), StartSpeedThreshold, "Must exceed EndSpeedThreshold.");
        }

        if (MinActiveFrames < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(MinActiveFrames), MinActiveFrames, "Must be at least 2 frames.");
        }

        if (MaxWindowFrames < MinActiveFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxWindowFrames), MaxWindowFrames, "Must be >= MinActiveFrames.");
        }

        if (QuietFramesToComplete < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(QuietFramesToComplete), QuietFramesToComplete, "Must be >= 1.");
        }

        if (!float.IsFinite(DefaultDeltaTimeSeconds) || DefaultDeltaTimeSeconds <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultDeltaTimeSeconds), DefaultDeltaTimeSeconds, "Must be positive and finite.");
        }

        return this;
    }
}

/// <summary>
/// Metadata emitted when <see cref="KineticActionSpotter"/> segments a complete sign gesture.
/// </summary>
public readonly record struct KineticSegmentMetadata(
    string SessionId,
    long StartTimestampMs,
    long EndTimestampMs,
    int ActiveFrameCount,
    DirectionalVerbResult DirectionalVerb,
    string FacialExpressionHint);
