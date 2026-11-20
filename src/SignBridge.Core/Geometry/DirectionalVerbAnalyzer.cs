using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Configuration parameters governing minimum displacement thresholds, hysteresis band and axis dominance.
/// </summary>
public sealed record DirectionalVerbAnalyzerOptions(
    float EnterThreshold = DirectionalVerbAnalyzerOptions.DefaultEnterThreshold,
    float ExitThreshold = DirectionalVerbAnalyzerOptions.DefaultExitThreshold,
    float AxisDominanceRatio = DirectionalVerbAnalyzerOptions.DefaultAxisDominanceRatio)
{
    public const float DefaultEnterThreshold = 0.25f;
    public const float DefaultExitThreshold = 0.15f;
    public const float DefaultAxisDominanceRatio = 1.2f;

    public static DirectionalVerbAnalyzerOptions Default { get; } = new();

    /// <summary>
    /// Validates threshold ordering (<c>0 &lt; ExitThreshold &lt; EnterThreshold</c>) and <see cref="AxisDominanceRatio"/> &gt;= 1.
    /// </summary>
    public DirectionalVerbAnalyzerOptions Validate()
    {
        if (!float.IsFinite(ExitThreshold) || ExitThreshold <= 0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ExitThreshold),
                ExitThreshold,
                "ExitThreshold must be strictly positive and finite.");
        }

        if (!float.IsFinite(EnterThreshold) || EnterThreshold <= ExitThreshold)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EnterThreshold),
                EnterThreshold,
                "EnterThreshold must be finite and strictly greater than ExitThreshold.");
        }

        if (!float.IsFinite(AxisDominanceRatio) || AxisDominanceRatio < 1.0f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AxisDominanceRatio),
                AxisDominanceRatio,
                "AxisDominanceRatio must be finite and at least 1.0.");
        }

        return this;
    }
}

/// <summary>
/// Result of classifying a directional verb wrist displacement vector.
/// </summary>
public sealed record DirectionalVerbResult(
    DirectionalVerbDirection Direction,
    string WireCode,
    Vector3 Displacement,
    float Magnitude);

/// <summary>
/// Stateful classifier for directional verb displacement <c>ΔV = P_final − P_initial</c> in glTF normalized space,
/// using hysteresis to prevent borderline chatter.
/// </summary>
public sealed class DirectionalVerbAnalyzer
{
    private readonly DirectionalVerbAnalyzerOptions _options;

    /// <summary>
    /// Initializes a new <see cref="DirectionalVerbAnalyzer"/> with optional threshold configuration.
    /// </summary>
    public DirectionalVerbAnalyzer(DirectionalVerbAnalyzerOptions? options = null)
    {
        _options = (options ?? DirectionalVerbAnalyzerOptions.Default).Validate();
    }

    /// <summary>
    /// Gets the currently latched directional state after hysteresis evaluation.
    /// </summary>
    public DirectionalVerbDirection CurrentDirection { get; private set; }

    /// <summary>
    /// Classifies displacement <paramref name="finalWrist"/> minus <paramref name="initialWrist"/> and updates <see cref="CurrentDirection"/>.
    /// </summary>
    public DirectionalVerbResult Analyze(Vector3 initialWrist, Vector3 finalWrist)
    {
        EnsureFinite(initialWrist, nameof(initialWrist));
        EnsureFinite(finalWrist, nameof(finalWrist));

        Vector3 displacement = finalWrist - initialWrist;
        float absX = MathF.Abs(displacement.X);
        float absY = MathF.Abs(displacement.Y);
        float absZ = MathF.Abs(displacement.Z);

        (DirectionalVerbDirection candidate, float dominantMagnitude) = ResolveDominantCandidate(
            displacement,
            absX,
            absY,
            absZ,
            _options.AxisDominanceRatio);

        CurrentDirection = ApplyHysteresis(
            CurrentDirection,
            candidate,
            dominantMagnitude,
            _options.EnterThreshold,
            _options.ExitThreshold);

        return new DirectionalVerbResult(
            CurrentDirection,
            DirectionalVerbCodes.ToWireCode(CurrentDirection),
            displacement,
            displacement.Length());
    }

    /// <summary>
    /// Resets latched hysteresis state back to <see cref="DirectionalVerbDirection.None"/>.
    /// </summary>
    public void Reset()
    {
        CurrentDirection = DirectionalVerbDirection.None;
    }

    private static (DirectionalVerbDirection Candidate, float DominantMagnitude) ResolveDominantCandidate(
        Vector3 displacement,
        float absX,
        float absY,
        float absZ,
        float dominanceRatio)
    {
        if (absZ > 0f && absZ >= dominanceRatio * MathF.Max(absX, absY))
        {
            return displacement.Z > 0f
                ? (DirectionalVerbDirection.FirstToSecond, absZ)
                : (DirectionalVerbDirection.SecondToFirst, absZ);
        }

        if (absX > 0f && absX >= dominanceRatio * MathF.Max(absZ, absY))
        {
            return displacement.X > 0f
                ? (DirectionalVerbDirection.LeftToRight, absX)
                : (DirectionalVerbDirection.RightToLeft, absX);
        }

        return (DirectionalVerbDirection.None, 0f);
    }

    private static DirectionalVerbDirection ApplyHysteresis(
        DirectionalVerbDirection current,
        DirectionalVerbDirection candidate,
        float dominantMagnitude,
        float enterThreshold,
        float exitThreshold)
    {
        if (current == DirectionalVerbDirection.None)
        {
            return candidate != DirectionalVerbDirection.None && dominantMagnitude >= enterThreshold
                ? candidate
                : DirectionalVerbDirection.None;
        }

        if (candidate == current)
        {
            return dominantMagnitude >= exitThreshold
                ? current
                : DirectionalVerbDirection.None;
        }

        return candidate != DirectionalVerbDirection.None && dominantMagnitude >= enterThreshold
            ? candidate
            : DirectionalVerbDirection.None;
    }

    private static void EnsureFinite(Vector3 value, string paramName)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentException("Wrist coordinates must be finite numbers.", paramName);
        }
    }
}

