namespace SignBridge.Core.Contracts;

/// <summary>
/// Boundary validator enforcing size bounds and numeric sanity on incoming 30 FPS
/// <see cref="HolisticFramePayload"/> messages before filtering or ML inference.
/// </summary>
public static class HolisticFrameValidator
{
    public const int MaxSessionIdLength = 128;
    public const int MaxLanguageLength = 32;
    public const int MaxPoseFloats = 33 * 3;
    public const int MaxHandFloats = 21 * 3;
    public const int MaxBlendshapeFloats = 64;
    public const float MaxAbsCoordinateMeters = 50f;

    public static bool TryValidate(HolisticFramePayload? frame, out string? error)
    {
        if (frame is null)
        {
            error = "HolisticFramePayload cannot be null.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(frame.SessionId) || frame.SessionId.Length > MaxSessionIdLength)
        {
            error = $"SessionId must be between 1 and {MaxSessionIdLength} characters.";
            return false;
        }

        if (frame.SourceLanguage is { Length: > MaxLanguageLength })
        {
            error = $"SourceLanguage must not exceed {MaxLanguageLength} characters.";
            return false;
        }

        if (frame.TimestampMs < 0)
        {
            error = "TimestampMs must be non-negative.";
            return false;
        }

        if (frame.PoseWorldLandmarks.Count > MaxPoseFloats || !AreCoordinatesBounded(frame.PoseWorldLandmarks))
        {
            error = $"PoseWorldLandmarks exceeds bounds ({MaxPoseFloats} finite coordinates).";
            return false;
        }

        if (frame.LeftHandWorldLandmarks.Count > MaxHandFloats || !AreCoordinatesBounded(frame.LeftHandWorldLandmarks))
        {
            error = $"LeftHandWorldLandmarks exceeds bounds ({MaxHandFloats} finite coordinates).";
            return false;
        }

        if (frame.RightHandWorldLandmarks.Count > MaxHandFloats || !AreCoordinatesBounded(frame.RightHandWorldLandmarks))
        {
            error = $"RightHandWorldLandmarks exceeds bounds ({MaxHandFloats} finite coordinates).";
            return false;
        }

        if (frame.FaceBlendshapes.Count > MaxBlendshapeFloats)
        {
            error = $"FaceBlendshapes must not exceed {MaxBlendshapeFloats} values.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool AreCoordinatesBounded(IReadOnlyList<float> coords)
    {
        for (int i = 0; i < coords.Count; i++)
        {
            float v = coords[i];
            if (!float.IsFinite(v) || MathF.Abs(v) > MaxAbsCoordinateMeters)
            {
                return false;
            }
        }

        return true;
    }
}
