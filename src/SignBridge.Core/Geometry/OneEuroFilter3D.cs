using System.Numerics;

namespace SignBridge.Core.Geometry;

/// <summary>
/// Adaptive 3D One-Euro filter for landmark trajectories (<see cref="Vector3"/>), smoothing jitter while
/// keeping phase lag low during rapid sign movements.
/// </summary>
public sealed class OneEuroFilter3D
{
    private readonly OneEuroFilterOptions _options;
    private Vector3 _previousFilteredValue;
    private Vector3 _filteredDerivative;

    /// <summary>
    /// Initializes a new <see cref="OneEuroFilter3D"/> instance with optional tuning parameters.
    /// </summary>
    public OneEuroFilter3D(OneEuroFilterOptions? options = null)
    {
        _options = (options ?? OneEuroFilterOptions.Default).Validate();
    }

    /// <summary>
    /// Gets a value indicating whether at least one sample has been filtered since construction or last <see cref="Reset"/>.
    /// </summary>
    public bool IsInitialized { get; private set; }

    /// <summary>
    /// Creates a rotation-space One-Euro filter operating on <see cref="Quaternion"/> values via shortest-path Slerp.
    /// </summary>
    public static OneEuroQuaternionFilter CreateQuaternionFilter(OneEuroFilterOptions? options = null)
    {
        return new OneEuroQuaternionFilter(options);
    }

    /// <summary>
    /// Filters the next 3D sample using <paramref name="deltaTimeSeconds"/> elapsed since the previous sample.
    /// </summary>
    public Vector3 Filter(Vector3 value, float deltaTimeSeconds)
    {
        EnsureFinite(value);
        OneEuroFilterOptions.ValidateDeltaTime(deltaTimeSeconds);

        if (!IsInitialized)
        {
            _previousFilteredValue = value;
            _filteredDerivative = Vector3.Zero;
            IsInitialized = true;
            return value;
        }

        Vector3 rawDerivative = (value - _previousFilteredValue) / deltaTimeSeconds;
        float derivativeAlpha = OneEuroFilterOptions.ComputeAlpha(_options.DerivativeCutoffHz, deltaTimeSeconds);
        _filteredDerivative = Vector3.Lerp(_filteredDerivative, rawDerivative, derivativeAlpha);

        float speed = _filteredDerivative.Length();
        float adaptiveCutoffHz = _options.MinCutoffHz + (_options.Beta * speed);
        float valueAlpha = OneEuroFilterOptions.ComputeAlpha(adaptiveCutoffHz, deltaTimeSeconds);

        Vector3 filtered = Vector3.Lerp(_previousFilteredValue, value, valueAlpha);
        _previousFilteredValue = filtered;
        return filtered;
    }

    /// <summary>
    /// Clears internal filter state so the next sample initializes a fresh trajectory.
    /// </summary>
    public void Reset()
    {
        _previousFilteredValue = Vector3.Zero;
        _filteredDerivative = Vector3.Zero;
        IsInitialized = false;
    }

    private static void EnsureFinite(Vector3 value)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentException("Vector3 coordinates must be finite numbers.", nameof(value));
        }
    }
}

