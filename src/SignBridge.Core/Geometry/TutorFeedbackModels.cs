namespace SignBridge.Core.Geometry;

/// <summary>
/// Color-coded biomechanical tutor error thresholds from specification section #REGRAS DE GEOMETRIA.
/// </summary>
public enum TutorErrorBand
{
    /// <summary>
    /// Angular error strictly below 15 degrees (<c>#10B981</c>).
    /// </summary>
    Green = 0,

    /// <summary>
    /// Angular error between 15 and 25 degrees inclusive (<c>#F59E0B</c>).
    /// </summary>
    Amber = 1,

    /// <summary>
    /// Angular error strictly greater than 25 degrees (<c>#EF4444</c>, accompanied by a textual hint).
    /// </summary>
    Red = 2,
}

/// <summary>
/// Canonical design-system thresholds and hex colors for biomechanical joint error bands.
/// </summary>
public static class TutorPalette
{
    public const float GreenMaxExclusiveDegrees = 15.0f;
    public const float AmberMaxInclusiveDegrees = 25.0f;

    public const string GreenHex = "#10B981";
    public const string AmberHex = "#F59E0B";
    public const string RedHex = "#EF4444";
}

/// <summary>
/// Biomechanical evaluation outcome for a single articulated joint.
/// </summary>
public sealed record JointEvaluationResult(
    string JointName,
    float AngularErrorDegrees,
    TutorErrorBand Band,
    string ColorHex,
    string? Hint);

/// <summary>
/// Aggregated biomechanical evaluation across all target joints of a pose.
/// </summary>
public sealed record PoseEvaluationResult(
    IReadOnlyList<JointEvaluationResult> Joints,
    float AverageErrorDegrees,
    float MaxErrorDegrees,
    string WorstJointName,
    TutorErrorBand OverallBand,
    string OverallColorHex);
