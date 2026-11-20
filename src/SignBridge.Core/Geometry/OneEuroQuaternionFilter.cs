using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Adaptive One-Euro filter operating directly on SO(3) <see cref="Quaternion"/> orientations via hemisphere-aligned
/// shortest-path <see cref="Quaternion.Slerp"/> and unit normalization.
/// </summary>
public sealed class OneEuroQuaternionFilter
{
    private const float MinimumQuaternionLengthSquared = 1e-12f;

    private readonly OneEuroFilterOptions _options;
    private Quaternion _previousFilteredRotation;
    private float _filteredAngularSpeedDegPerSec;

    /// <summary>
    /// Initializes a new <see cref="OneEuroQuaternionFilter"/> instance with optional tuning parameters.
    /// </summary>
    public OneEuroQuaternionFilter(OneEuroFilterOptions? options = null)
    {
        _options = (options ?? OneEuroFilterOptions.Default).Validate();
    }

    /// <summary>
    /// Gets a value indicating whether at least one orientation has been filtered since construction or last <see cref="Reset"/>.
    /// </summary>
    public bool IsInitialized { get; private set; }

    /// <summary>
    /// Filters the next rotation quaternion using <paramref name="deltaTimeSeconds"/> elapsed since the previous sample.
    /// </summary>
    public Quaternion Filter(Quaternion value, float deltaTimeSeconds)
    {
        EnsureValidQuaternion(value);
        OneEuroFilterOptions.ValidateDeltaTime(deltaTimeSeconds);

        Quaternion normalized = Quaternion.Normalize(value);

        if (!IsInitialized)
        {
            _previousFilteredRotation = normalized;
            _filteredAngularSpeedDegPerSec = 0f;
            IsInitialized = true;
            return normalized;
        }

        float dot = Quaternion.Dot(_previousFilteredRotation, normalized);
        Quaternion aligned = dot < 0f ? -normalized : normalized;

        double unsignedDot = Math.Min(1.0, Math.Abs(
            ((double)_previousFilteredRotation.X * aligned.X)
            + ((double)_previousFilteredRotation.Y * aligned.Y)
            + ((double)_previousFilteredRotation.Z * aligned.Z)
            + ((double)_previousFilteredRotation.W * aligned.W)));

        double angleDegrees = 2.0 * Math.Acos(unsignedDot) * (180.0 / Math.PI);
        float rawAngularSpeedDegPerSec = (float)(angleDegrees / deltaTimeSeconds);

        float derivativeAlpha = OneEuroFilterOptions.ComputeAlpha(_options.DerivativeCutoffHz, deltaTimeSeconds);
        _filteredAngularSpeedDegPerSec += (rawAngularSpeedDegPerSec - _filteredAngularSpeedDegPerSec) * derivativeAlpha;

        float adaptiveCutoffHz = _options.MinCutoffHz + (_options.Beta * _filteredAngularSpeedDegPerSec);
        float rotationAlpha = OneEuroFilterOptions.ComputeAlpha(adaptiveCutoffHz, deltaTimeSeconds);

        Quaternion filtered = Quaternion.Normalize(
            Quaternion.Slerp(_previousFilteredRotation, aligned, rotationAlpha));
        _previousFilteredRotation = filtered;
        return filtered;
    }

    /// <summary>
    /// Clears internal filter state so the next orientation initializes a fresh trajectory.
    /// </summary>
    public void Reset()
    {
        _previousFilteredRotation = default;
        _filteredAngularSpeedDegPerSec = 0f;
        IsInitialized = false;
    }

    private static void EnsureValidQuaternion(Quaternion value)
    {
        if (!float.IsFinite(value.X)
            || !float.IsFinite(value.Y)
            || !float.IsFinite(value.Z)
            || !float.IsFinite(value.W)
            || value.LengthSquared() <= MinimumQuaternionLengthSquared)
        {
            throw new ArgumentException("Quaternion must be finite and have non-zero magnitude.", nameof(value));
        }
    }
}

