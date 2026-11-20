using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Provides translation-invariant and scale-invariant anatomical normalization anchored at the shoulder midpoint
/// and normalized by bi-acromial shoulder span (ADR 0002).
/// </summary>
public static class AnatomicalNormalizer
{
    /// <summary>
    /// Minimum allowed shoulder span in meters to guard against division by zero on degenerate frames.
    /// </summary>
    public const float MinimumShoulderSpanMeters = 1e-4f;

    /// <summary>
    /// MediaPipe Pose landmark index for the anatomical left shoulder.
    /// </summary>
    public const int LeftShoulderPoseIndex = 11;

    /// <summary>
    /// MediaPipe Pose landmark index for the anatomical right shoulder.
    /// </summary>
    public const int RightShoulderPoseIndex = 12;

    private const int MinimumFlatPoseFloatCount = (RightShoulderPoseIndex + 1) * 3;

    /// <summary>
    /// Computes the anatomical origin as the midpoint between left and right shoulders.
    /// </summary>
    public static Vector3 ComputeOrigin(Vector3 leftShoulder, Vector3 rightShoulder)
    {
        EnsureFinite(leftShoulder, nameof(leftShoulder));
        EnsureFinite(rightShoulder, nameof(rightShoulder));
        return (leftShoulder + rightShoulder) * 0.5f;
    }

    /// <summary>
    /// Computes the Euclidean distance between left and right shoulders.
    /// </summary>
    public static float ComputeShoulderSpan(Vector3 leftShoulder, Vector3 rightShoulder)
    {
        EnsureFinite(leftShoulder, nameof(leftShoulder));
        EnsureFinite(rightShoulder, nameof(rightShoulder));
        return Vector3.Distance(leftShoulder, rightShoulder);
    }

    /// <summary>
    /// Normalizes a single 3D point relative to the shoulder midpoint and bi-acromial span.
    /// </summary>
    public static Vector3 NormalizePoint(Vector3 point, Vector3 leftShoulder, Vector3 rightShoulder)
    {
        EnsureFinite(point, nameof(point));
        Vector3 origin = ComputeOrigin(leftShoulder, rightShoulder);
        float span = ComputeShoulderSpan(leftShoulder, rightShoulder);
        EnsureValidSpan(span);
        return (point - origin) / span;
    }

    /// <summary>
    /// Batch-normalizes a span of 3D points into <paramref name="destination"/>.
    /// </summary>
    public static void NormalizePoints(
        ReadOnlySpan<Vector3> points,
        Vector3 leftShoulder,
        Vector3 rightShoulder,
        Span<Vector3> destination)
    {
        if (destination.Length < points.Length)
        {
            throw new ArgumentException(
                "Destination span length must be greater than or equal to points length.",
                nameof(destination));
        }

        Vector3 origin = ComputeOrigin(leftShoulder, rightShoulder);
        float span = ComputeShoulderSpan(leftShoulder, rightShoulder);
        EnsureValidSpan(span);

        for (int i = 0; i < points.Length; i++)
        {
            Vector3 current = points[i];
            EnsureFinite(current, nameof(points));
            destination[i] = (current - origin) / span;
        }
    }

    /// <summary>
    /// Converts a flat MediaPipe pose world-landmark buffer (x, y, z triples) to glTF 2.0 coordinates
    /// and applies shoulder-span anatomical normalization.
    /// </summary>
    public static Vector3[] NormalizeFlatMediaPipePoseToGltf(ReadOnlySpan<float> flatPoseWorldLandmarks)
    {
        if (flatPoseWorldLandmarks.Length < MinimumFlatPoseFloatCount || flatPoseWorldLandmarks.Length % 3 != 0)
        {
            throw new ArgumentException(
                $"Flat pose landmark array must contain x,y,z triples and at least {MinimumFlatPoseFloatCount} floats.",
                nameof(flatPoseWorldLandmarks));
        }

        int landmarkCount = flatPoseWorldLandmarks.Length / 3;
        Vector3[] converted = new Vector3[landmarkCount];
        for (int i = 0; i < landmarkCount; i++)
        {
            int offset = i * 3;
            Vector3 mpPoint = new(
                flatPoseWorldLandmarks[offset],
                flatPoseWorldLandmarks[offset + 1],
                flatPoseWorldLandmarks[offset + 2]);
            EnsureFinite(mpPoint, nameof(flatPoseWorldLandmarks));
            converted[i] = CoordinateAxisConverter.MediaPipeToGltf(mpPoint);
        }

        Vector3 leftShoulder = converted[LeftShoulderPoseIndex];
        Vector3 rightShoulder = converted[RightShoulderPoseIndex];
        Vector3[] normalized = new Vector3[landmarkCount];
        NormalizePoints(converted, leftShoulder, rightShoulder, normalized);
        return normalized;
    }

    private static void EnsureValidSpan(float span)
    {
        if (!float.IsFinite(span) || span < MinimumShoulderSpanMeters)
        {
            throw new ArgumentException(
                $"Shoulder span ({span}) must be finite and at least {MinimumShoulderSpanMeters} meters.");
        }
    }

    private static void EnsureFinite(Vector3 value, string paramName)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentException("Vector coordinates must be finite numbers.", paramName);
        }
    }
}

