using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Evaluates normalized hand-to-body anatomical proximity and weighted facial pain coefficients
/// for non-diagnostic medical communication support (ADR 0005).
/// </summary>
public sealed class AnatomicalCollisionDetector
{
    private const float BoundaryTolerance = 1e-5f;
    private readonly AnatomicalCollisionOptions _options;

    /// <summary>
    /// Initializes a new <see cref="AnatomicalCollisionDetector"/> with optional radii and threshold settings.
    /// </summary>
    public AnatomicalCollisionDetector(AnatomicalCollisionOptions? options = null)
    {
        _options = (options ?? AnatomicalCollisionOptions.Default).Validate();
    }

    /// <summary>
    /// Finds the closest colliding anatomical region (by normalized distance ratio) for <paramref name="handPosition"/>.
    /// </summary>
    public AnatomicalCollisionResult DetectRegion(
        Vector3 handPosition,
        AnatomicalBodyAnchors? anchors = null)
    {
        if (!float.IsFinite(handPosition.X) || !float.IsFinite(handPosition.Y) || !float.IsFinite(handPosition.Z))
        {
            throw new ArgumentException("Hand position coordinates must be finite numbers.", nameof(handPosition));
        }

        AnatomicalBodyAnchors resolvedAnchors = anchors ?? AnatomicalBodyAnchors.Default;

        (AnatomicalRegion Region, Vector3 Center, float Radius)[] candidates =
        [
            (AnatomicalRegion.Head, resolvedAnchors.HeadCenter, _options.HeadRadius),
            (AnatomicalRegion.LeftChest, resolvedAnchors.LeftChestCenter, _options.LeftChestRadius),
            (AnatomicalRegion.RightChest, resolvedAnchors.RightChestCenter, _options.RightChestRadius),
            (AnatomicalRegion.Abdomen, resolvedAnchors.AbdomenCenter, _options.AbdomenRadius),
        ];

        bool foundCollision = false;
        AnatomicalRegion bestCollidingRegion = AnatomicalRegion.None;
        float bestCollidingDistance = float.MaxValue;
        float bestCollidingRadius = 0f;
        float bestCollidingRatio = float.MaxValue;

        float nearestDistance = float.MaxValue;
        float nearestRadius = 0f;

        foreach ((AnatomicalRegion region, Vector3 center, float radius) in candidates)
        {
            float distance = Vector3.Distance(handPosition, center);
            float ratio = distance / radius;

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestRadius = radius;
            }

            if (distance <= radius + BoundaryTolerance)
            {
                if (!foundCollision
                    || ratio < bestCollidingRatio
                    || (MathF.Abs(ratio - bestCollidingRatio) < 1e-6f && distance < bestCollidingDistance))
                {
                    foundCollision = true;
                    bestCollidingRegion = region;
                    bestCollidingDistance = distance;
                    bestCollidingRadius = radius;
                    bestCollidingRatio = ratio;
                }
            }
        }

        return foundCollision
            ? new AnatomicalCollisionResult(bestCollidingRegion, bestCollidingDistance, bestCollidingRadius, IsColliding: true)
            : new AnatomicalCollisionResult(AnatomicalRegion.None, nearestDistance, nearestRadius, IsColliding: false);
    }

    /// <summary>
    /// Computes a normalized facial pain indicator in [0, 1] from bilateral ARKit blendshape coefficients.
    /// Non-finite channels are safely clamped to 0.
    /// </summary>
    public static float ComputePainScore(FacialPainBlendshapes blendshapes)
    {
        double browDown = (ClampUnit(blendshapes.BrowDownLeft) + ClampUnit(blendshapes.BrowDownRight)) * 0.5;
        double eyeSquint = (ClampUnit(blendshapes.EyeSquintLeft) + ClampUnit(blendshapes.EyeSquintRight)) * 0.5;
        double mouthStretch = (ClampUnit(blendshapes.MouthStretchLeft) + ClampUnit(blendshapes.MouthStretchRight)) * 0.5;

        double weighted = (0.40 * browDown) + (0.35 * eyeSquint) + (0.25 * mouthStretch);
        return Math.Clamp((float)weighted, 0f, 1f);
    }

    /// <summary>
    /// Combines anatomical hand collision with facial pain score to produce a communication-support alert
    /// requiring human confirmation and always carrying a non-diagnosis notice.
    /// </summary>
    public MedicalTriageEvaluation EvaluateTriageSupport(
        Vector3 handPosition,
        FacialPainBlendshapes blendshapes,
        AnatomicalBodyAnchors? anchors = null)
    {
        AnatomicalCollisionResult collision = DetectRegion(handPosition, anchors);
        float painScore = ComputePainScore(blendshapes);
        bool shouldAlert = collision.IsColliding && painScore >= _options.PainAlertThreshold;

        string? suggestedPrompt = shouldAlert ? BuildSuggestedPrompt(collision.Region) : null;

        return new MedicalTriageEvaluation(
            Collision: collision,
            PainScore: painScore,
            ShouldAlert: shouldAlert,
            RequiresHumanConfirmation: true,
            Disclaimer: MedicalTriageEvaluation.DefaultDisclaimer,
            SuggestedPrompt: suggestedPrompt);
    }

    private static double ClampUnit(float value)
    {
        return float.IsFinite(value) ? Math.Clamp((double)value, 0.0, 1.0) : 0.0;
    }

    private static string? BuildSuggestedPrompt(AnatomicalRegion region)
    {
        return region switch
        {
            AnatomicalRegion.Head => "Possível dor na cabeça — confirmar com o paciente.",
            AnatomicalRegion.LeftChest => "Possível dor torácica esquerda — confirmar com o paciente.",
            AnatomicalRegion.RightChest => "Possível dor torácica direita — confirmar com o paciente.",
            AnatomicalRegion.Abdomen => "Possível dor abdominal — confirmar com o paciente.",
            _ => null,
        };
    }
}

