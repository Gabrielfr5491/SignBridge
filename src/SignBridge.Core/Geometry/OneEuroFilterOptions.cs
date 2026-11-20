namespace SignBridge.Core.Geometry;

/// <summary>
/// Configuration parameters for the 1-Euro low-latency adaptive low-pass filter (Casiez et al., 2012).
/// </summary>
public sealed record OneEuroFilterOptions(
    float MinCutoffHz = OneEuroFilterOptions.DefaultMinCutoffHz,
    float Beta = OneEuroFilterOptions.DefaultBeta,
    float DerivativeCutoffHz = OneEuroFilterOptions.DefaultDerivativeCutoffHz)
{
    /// <summary>
    /// Default minimum cutoff frequency in Hertz when movement speed is near zero.
    /// </summary>
    public const float DefaultMinCutoffHz = 1.0f;

    /// <summary>
    /// Default speed coefficient controlling cutoff adaptation during fast movements.
    /// </summary>
    public const float DefaultBeta = 0.007f;

    /// <summary>
    /// Default low-pass cutoff frequency in Hertz applied to the estimated derivative.
    /// </summary>
    public const float DefaultDerivativeCutoffHz = 1.0f;

    /// <summary>
    /// Default project-wide filter options (<c>fcmin = 1.0 Hz</c>, <c>beta = 0.007</c>, <c>dcutoff = 1.0 Hz</c>).
    /// </summary>
    public static OneEuroFilterOptions Default { get; } = new();

    /// <summary>
    /// Validates that cutoff frequencies are strictly positive finite numbers and <see cref="Beta"/> is finite and non-negative.
    /// </summary>
    public OneEuroFilterOptions Validate()
    {
        if (!float.IsFinite(MinCutoffHz) || MinCutoffHz <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(MinCutoffHz), MinCutoffHz, "MinCutoffHz must be a positive finite number.");
        }

        if (!float.IsFinite(Beta) || Beta < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(Beta), Beta, "Beta must be a finite non-negative number.");
        }

        if (!float.IsFinite(DerivativeCutoffHz) || DerivativeCutoffHz <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(DerivativeCutoffHz), DerivativeCutoffHz, "DerivativeCutoffHz must be a positive finite number.");
        }

        return this;
    }

    internal static float ComputeAlpha(float cutoffHz, float deltaTimeSeconds)
    {
        float tau = 1f / (2f * MathF.PI * cutoffHz);
        return 1f / (1f + (tau / deltaTimeSeconds));
    }

    internal static void ValidateDeltaTime(float deltaTimeSeconds)
    {
        if (!float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(deltaTimeSeconds),
                deltaTimeSeconds,
                "Delta time in seconds must be strictly positive and finite.");
        }
    }
}

