using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Converts 3D landmarks and rotations between MediaPipe world coordinates and glTF 2.0 / Three.js space
/// without baking selfie camera mirroring into the coordinate matrix (ADR 0002).
/// </summary>
public static class CoordinateAxisConverter
{
    private const float MinimumQuaternionLengthSquared = 1e-12f;

    /// <summary>
    /// Pure 180-degree rotation matrix around the X axis (determinant +1) mapping MediaPipe world coordinates
    /// to glTF 2.0 right-handed space (+Y up, +Z forward).
    /// </summary>
    public static Matrix4x4 MediaPipeToGltfMatrix { get; } = new(
        1f, 0f, 0f, 0f,
        0f, -1f, 0f, 0f,
        0f, 0f, -1f, 0f,
        0f, 0f, 0f, 1f);

    /// <summary>
    /// Converts a single MediaPipe world-space point (meters) to glTF 2.0 space (+Y up, +Z forward).
    /// </summary>
    public static Vector3 MediaPipeToGltf(Vector3 mediaPipeWorldPoint)
    {
        return new Vector3(mediaPipeWorldPoint.X, -mediaPipeWorldPoint.Y, -mediaPipeWorldPoint.Z);
    }

    /// <summary>
    /// Converts a single glTF 2.0 point back to MediaPipe world coordinates.
    /// </summary>
    public static Vector3 GltfToMediaPipe(Vector3 gltfPoint)
    {
        return new Vector3(gltfPoint.X, -gltfPoint.Y, -gltfPoint.Z);
    }

    /// <summary>
    /// Batch-converts a span of MediaPipe world-space points into <paramref name="destination"/> in glTF 2.0 space.
    /// </summary>
    public static void MediaPipeToGltf(ReadOnlySpan<Vector3> source, Span<Vector3> destination)
    {
        if (destination.Length < source.Length)
        {
            throw new ArgumentException(
                "Destination span length must be greater than or equal to source length.",
                nameof(destination));
        }

        for (int i = 0; i < source.Length; i++)
        {
            destination[i] = MediaPipeToGltf(source[i]);
        }
    }

    /// <summary>
    /// Mirrors a 3D point across the sagittal (YZ) plane for explicit left-handed/right-handed sign adaptation.
    /// Kept separate from <see cref="MediaPipeToGltfMatrix"/> per ADR 0002.
    /// </summary>
    public static Vector3 MirrorHorizontal(Vector3 point)
    {
        return new Vector3(-point.X, point.Y, point.Z);
    }

    /// <summary>
    /// Mirrors a 3D rotation quaternion across the sagittal (YZ) plane while preserving unit length.
    /// </summary>
    public static Quaternion MirrorHorizontal(Quaternion rotation)
    {
        if (!IsFinite(rotation) || rotation.LengthSquared() <= MinimumQuaternionLengthSquared)
        {
            throw new ArgumentException(
                "Rotation quaternion must be finite and have non-zero magnitude.",
                nameof(rotation));
        }

        return Quaternion.Normalize(new Quaternion(rotation.X, -rotation.Y, -rotation.Z, rotation.W));
    }

    private static bool IsFinite(Quaternion quaternion)
    {
        return float.IsFinite(quaternion.X)
            && float.IsFinite(quaternion.Y)
            && float.IsFinite(quaternion.Z)
            && float.IsFinite(quaternion.W);
    }
}

