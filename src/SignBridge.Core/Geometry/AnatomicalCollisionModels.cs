using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Normalized glTF 3D centers for the monitored anatomical regions (origin at shoulder midpoint, distance units = shoulder spans).
/// </summary>
public sealed record AnatomicalBodyAnchors(
    Vector3 HeadCenter,
    Vector3 LeftChestCenter,
    Vector3 RightChestCenter,
    Vector3 AbdomenCenter)
{
    /// <summary>
    /// Default normalized anatomical centers derived from average adult human proportions.
    /// </summary>
    public static AnatomicalBodyAnchors Default { get; } = new(
        HeadCenter: new Vector3(0.0f, 0.70f, 0.05f),
        LeftChestCenter: new Vector3(-0.22f, -0.35f, 0.10f),
        RightChestCenter: new Vector3(0.22f, -0.35f, 0.10f),
        AbdomenCenter: new Vector3(0.0f, -0.90f, 0.10f));

    /// <summary>
    /// Computes anatomical region centers dynamically from a signer's normalized glTF pose landmarks.
    /// </summary>
    public static AnatomicalBodyAnchors FromNormalizedPose(
        Vector3 head,
        Vector3 leftShoulder,
        Vector3 rightShoulder,
        Vector3 leftHip,
        Vector3 rightHip)
    {
        EnsureFinite(head, nameof(head));
        EnsureFinite(leftShoulder, nameof(leftShoulder));
        EnsureFinite(rightShoulder, nameof(rightShoulder));
        EnsureFinite(leftHip, nameof(leftHip));
        EnsureFinite(rightHip, nameof(rightHip));

        Vector3 shoulderMid = (leftShoulder + rightShoulder) * 0.5f;
        Vector3 hipMid = (leftHip + rightHip) * 0.5f;
        Vector3 torsoDown = hipMid - shoulderMid;

        Vector3 leftChest = Vector3.Lerp(leftShoulder, shoulderMid, 0.45f) + (torsoDown * 0.28f);
        Vector3 rightChest = Vector3.Lerp(rightShoulder, shoulderMid, 0.45f) + (torsoDown * 0.28f);
        Vector3 abdomen = Vector3.Lerp(shoulderMid, hipMid, 0.72f);

        return new AnatomicalBodyAnchors(head, leftChest, rightChest, abdomen);
    }

    private static void EnsureFinite(Vector3 value, string paramName)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentException("Anchor coordinates must be finite numbers.", paramName);
        }
    }
}

/// <summary>
/// Region proximity radii (in shoulder spans) and facial pain threshold for communication-support alerts.
/// </summary>
public sealed record AnatomicalCollisionOptions(
    float HeadRadius = AnatomicalCollisionOptions.DefaultHeadRadius,
    float LeftChestRadius = AnatomicalCollisionOptions.DefaultLeftChestRadius,
    float RightChestRadius = AnatomicalCollisionOptions.DefaultRightChestRadius,
    float AbdomenRadius = AnatomicalCollisionOptions.DefaultAbdomenRadius,
    float PainAlertThreshold = AnatomicalCollisionOptions.DefaultPainAlertThreshold)
{
    public const float DefaultHeadRadius = 0.35f;
    public const float DefaultLeftChestRadius = 0.30f;
    public const float DefaultRightChestRadius = 0.30f;
    public const float DefaultAbdomenRadius = 0.35f;
    public const float DefaultPainAlertThreshold = 0.45f;

    public static AnatomicalCollisionOptions Default { get; } = new();

    /// <summary>
    /// Validates strictly positive finite region radii and a valid <see cref="PainAlertThreshold"/> in (0, 1].
    /// </summary>
    public AnatomicalCollisionOptions Validate()
    {
        ValidateRadius(HeadRadius, nameof(HeadRadius));
        ValidateRadius(LeftChestRadius, nameof(LeftChestRadius));
        ValidateRadius(RightChestRadius, nameof(RightChestRadius));
        ValidateRadius(AbdomenRadius, nameof(AbdomenRadius));

        if (!float.IsFinite(PainAlertThreshold) || PainAlertThreshold <= 0f || PainAlertThreshold > 1f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(PainAlertThreshold),
                PainAlertThreshold,
                "PainAlertThreshold must be finite and within (0, 1].");
        }

        return this;
    }

    private static void ValidateRadius(float radius, string paramName)
    {
        if (!float.IsFinite(radius) || radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(paramName, radius, "Region radius must be positive and finite.");
        }
    }
}

/// <summary>
/// ARKit facial expression coefficients associated with pain discomfort indicators (ADR 0005: numerical coefficients only).
/// </summary>
public readonly record struct FacialPainBlendshapes(
    float BrowDownLeft,
    float BrowDownRight,
    float EyeSquintLeft,
    float EyeSquintRight,
    float MouthStretchLeft,
    float MouthStretchRight)
{
    /// <summary>
    /// Convenience factory using symmetric bilateral averages for each facial pain channel group.
    /// </summary>
    public static FacialPainBlendshapes FromAverages(float browDown, float eyeSquint, float mouthStretch)
    {
        return new FacialPainBlendshapes(browDown, browDown, eyeSquint, eyeSquint, mouthStretch, mouthStretch);
    }
}

/// <summary>
/// Outcome of testing hand proximity against anatomical body spheres.
/// </summary>
public sealed record AnatomicalCollisionResult(
    AnatomicalRegion Region,
    float Distance,
    float RegionRadius,
    bool IsColliding);

/// <summary>
/// Communication-support evaluation combining anatomical proximity and facial pain score.
/// Always carries a non-diagnosis notice and mandatory human confirmation flag (ADR 0005).
/// </summary>
public sealed record MedicalTriageEvaluation(
    AnatomicalCollisionResult Collision,
    float PainScore,
    bool ShouldAlert,
    bool RequiresHumanConfirmation,
    string Disclaimer,
    string? SuggestedPrompt)
{
    public const string DefaultDisclaimer =
        "Apoio à comunicação clínica: este sistema não realiza diagnóstico médico nem substitui avaliação profissional. Confirmação humana obrigatória.";
}

