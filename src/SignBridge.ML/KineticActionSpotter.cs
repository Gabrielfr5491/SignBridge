using System.Numerics;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;

namespace SignBridge.ML;

/// <summary>
/// Segments a continuous 30 FPS holistic stream into isolated sign windows based on wrist speed
/// with hysteresis, extracting normalized directional displacement and facial expression cues
/// without per-frame heap allocations.
/// </summary>
public sealed class KineticActionSpotter
{
    private const float MinDeltaSeconds = 1e-3f;
    private const float MaxDeltaSeconds = 0.25f;
    private const int BlendshapeCount = 52;
    // Before a quiet baseline exists, VIDEO tracking can settle over several frames of a still image.
    // Measure peak wrist excursion in shoulder spans, including gestures that return to their origin.
    private const float StartupWristExcursion = 0.25f;

    private readonly KineticSpotterOptions _options;
    private readonly float[] _windowBuffer;
    private readonly float[] _currentFrame = new float[SignFeatureLayout.FeaturesPerFrame];
    private readonly float[] _previousFrame = new float[SignFeatureLayout.FeaturesPerFrame];
    private readonly float[] _peakBlendshapes = new float[BlendshapeCount];
    private readonly DirectionalVerbAnalyzer _verbAnalyzer = new();

    private bool _hasPreviousFrame;
    private bool _awaitingBaseline = true;
    private long _previousTimestampMs;
    private Vector3 _previousLeftWrist;
    private Vector3 _previousRightWrist;
    private bool _previousLeftHandVisible;
    private bool _previousRightHandVisible;

    private bool _isActive;
    private long _activeStartTimestampMs;
    private int _activeFrameCount;
    private int _quietFrameCount;
    private Vector3 _activeStartLeftWrist;
    private Vector3 _activeStartRightWrist;
    private Vector3 _lastActiveLeftWrist;
    private Vector3 _lastActiveRightWrist;

    public KineticActionSpotter(KineticSpotterOptions? options = null)
    {
        _options = (options ?? KineticSpotterOptions.Default).Validate();
        _windowBuffer = new float[_options.MaxWindowFrames * SignFeatureLayout.FeaturesPerFrame];
    }

    public bool IsActive => _isActive;

    public int CurrentWindowFrameCount => _activeFrameCount;

    /// <summary>
    /// Evaluates the next <paramref name="frame"/> and, when a sign segment ends (or reaches capacity),
    /// writes the resampled <c>30 × 162</c> sequence into <paramref name="sequenceDestination"/> and returns <see langword="true"/>.
    /// </summary>
    public bool TryProcessFrame(
        HolisticFramePayload frame,
        Span<float> sequenceDestination,
        out KineticSegmentMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (sequenceDestination.Length < SignFeatureLayout.TotalFeatureCount)
        {
            throw new ArgumentException(
                $"Sequence destination must hold at least {SignFeatureLayout.TotalFeatureCount} floats.",
                nameof(sequenceDestination));
        }

        metadata = default;
        if (!SignFeatureLayout.TryExtractFrameFeatures(frame, _currentFrame))
        {
            return false;
        }

        Vector3 leftWrist = SignFeatureLayout.ReadPoint(_currentFrame, SignFeatureLayout.LeftWristFeatureOffset);
        Vector3 rightWrist = SignFeatureLayout.ReadPoint(_currentFrame, SignFeatureLayout.RightWristFeatureOffset);

        bool leftVisible = HasHandFeatures(_currentFrame, SignFeatureLayout.LeftHandFeatureOffset);
        bool rightVisible = HasHandFeatures(_currentFrame, SignFeatureLayout.RightHandFeatureOffset);

        float speed = 0f;
        if (_hasPreviousFrame)
        {
            float dt = ComputeDeltaSeconds(_previousTimestampMs, frame.TimestampMs);
            float leftSpeed = Vector3.Distance(leftWrist, _previousLeftWrist) / dt;
            float rightSpeed = Vector3.Distance(rightWrist, _previousRightWrist) / dt;
            speed = MathF.Max(leftSpeed, rightSpeed);
            // World hand landmarks are relative to the hand, not the body.
            // Compare finger articulation relative to its wrist. Comparing
            // only wrist displacement misses transitions made with still arms.
            if (leftVisible && _previousLeftHandVisible)
            {
                speed = MathF.Max(speed, FingerArticulationSpeed(SignFeatureLayout.LeftHandFeatureOffset, dt));
            }
            if (rightVisible && _previousRightHandVisible)
            {
                speed = MathF.Max(speed, FingerArticulationSpeed(SignFeatureLayout.RightHandFeatureOffset, dt));
            }
        }

        bool emitted = false;

        if (!_isActive)
        {
            if (_hasPreviousFrame && speed >= _options.StartSpeedThreshold)
            {
                BeginWindow(frame, leftWrist, rightWrist);
            }
            else if (_awaitingBaseline && _hasPreviousFrame)
            {
                _quietFrameCount = speed <= _options.EndSpeedThreshold ? _quietFrameCount + 1 : 0;
                if (_quietFrameCount >= _options.QuietFramesToComplete)
                {
                    _awaitingBaseline = false;
                }
            }
        }
        else
        {
            AppendCurrentFrame(leftWrist, rightWrist, frame.FaceBlendshapes);

            if (speed <= _options.EndSpeedThreshold)
            {
                _quietFrameCount++;
                if (_quietFrameCount >= _options.QuietFramesToComplete)
                {
                    emitted = TryCompleteWindow(frame.SessionId, frame.TimestampMs, sequenceDestination, out metadata);
                }
            }
            else
            {
                _quietFrameCount = 0;
            }

            if (!emitted && _isActive && _activeFrameCount >= _options.MaxWindowFrames)
            {
                emitted = TryCompleteWindow(frame.SessionId, frame.TimestampMs, sequenceDestination, out metadata);
            }
        }

        _currentFrame.AsSpan().CopyTo(_previousFrame);
        _previousLeftWrist = leftWrist;
        _previousRightWrist = rightWrist;
        _previousTimestampMs = frame.TimestampMs;
        _previousLeftHandVisible = leftVisible;
        _previousRightHandVisible = rightVisible;
        _hasPreviousFrame = true;

        return emitted;
    }

    public void Reset()
    {
        _hasPreviousFrame = false;
        _previousLeftHandVisible = false;
        _previousRightHandVisible = false;
        _awaitingBaseline = true;
        _isActive = false;
        _activeFrameCount = 0;
        _quietFrameCount = 0;
        _peakBlendshapes.AsSpan().Clear();
    }

    private void BeginWindow(HolisticFramePayload frame, Vector3 leftWrist, Vector3 rightWrist)
    {
        _isActive = true;
        _activeStartTimestampMs = _previousTimestampMs;
        _activeFrameCount = 0;
        _quietFrameCount = 0;
        _peakBlendshapes.AsSpan().Clear();

        _activeStartLeftWrist = _previousLeftWrist;
        _activeStartRightWrist = _previousRightWrist;
        _lastActiveLeftWrist = leftWrist;
        _lastActiveRightWrist = rightWrist;

        // Include onset frame immediately before threshold crossing so start-to-peak displacement is preserved.
        _previousFrame.AsSpan().CopyTo(_windowBuffer.AsSpan(0, SignFeatureLayout.FeaturesPerFrame));
        _activeFrameCount = 1;

        AppendCurrentFrame(leftWrist, rightWrist, frame.FaceBlendshapes);
    }

    private void AppendCurrentFrame(Vector3 leftWrist, Vector3 rightWrist, IReadOnlyList<float> blendshapes)
    {
        if (_awaitingBaseline
            && (Vector3.DistanceSquared(leftWrist, _activeStartLeftWrist) >= StartupWristExcursion * StartupWristExcursion
                || Vector3.DistanceSquared(rightWrist, _activeStartRightWrist) >= StartupWristExcursion * StartupWristExcursion))
        {
            _awaitingBaseline = false;
        }

        if (_activeFrameCount < _options.MaxWindowFrames)
        {
            _currentFrame.AsSpan().CopyTo(
                _windowBuffer.AsSpan(_activeFrameCount * SignFeatureLayout.FeaturesPerFrame, SignFeatureLayout.FeaturesPerFrame));
            _activeFrameCount++;
        }

        _lastActiveLeftWrist = leftWrist;
        _lastActiveRightWrist = rightWrist;
        AccumulateBlendshapes(blendshapes);
    }

    private bool TryCompleteWindow(
        string sessionId,
        long endTimestampMs,
        Span<float> sequenceDestination,
        out KineticSegmentMetadata metadata)
    {
        metadata = default;
        int trimmedQuiet = _quietFrameCount > 1 ? _quietFrameCount - 1 : 0;
        int validFrames = Math.Max(0, _activeFrameCount - trimmedQuiet);

        bool unconfirmedStartup = _awaitingBaseline;
        if (_quietFrameCount >= _options.QuietFramesToComplete)
        {
            _awaitingBaseline = false;
        }

        if (unconfirmedStartup || validFrames < _options.MinActiveFrames)
        {
            ClearActiveWindow();
            return false;
        }

        SignFeatureLayout.ResampleFrames(
            _windowBuffer.AsSpan(0, validFrames * SignFeatureLayout.FeaturesPerFrame),
            validFrames,
            sequenceDestination);

        float leftDisp = Vector3.Distance(_lastActiveLeftWrist, _activeStartLeftWrist);
        float rightDisp = Vector3.Distance(_lastActiveRightWrist, _activeStartRightWrist);

        _verbAnalyzer.Reset();
        DirectionalVerbResult verb = rightDisp >= leftDisp
            ? _verbAnalyzer.Analyze(_activeStartRightWrist, _lastActiveRightWrist)
            : _verbAnalyzer.Analyze(_activeStartLeftWrist, _lastActiveLeftWrist);

        string expressionHint = InferFacialExpressionHint(_peakBlendshapes);

        metadata = new KineticSegmentMetadata(
            SessionId: sessionId,
            StartTimestampMs: _activeStartTimestampMs,
            EndTimestampMs: endTimestampMs,
            ActiveFrameCount: validFrames,
            DirectionalVerb: verb,
            FacialExpressionHint: expressionHint);

        ClearActiveWindow();
        return true;
    }

    private void ClearActiveWindow()
    {
        _isActive = false;
        _activeFrameCount = 0;
        _quietFrameCount = 0;
        _peakBlendshapes.AsSpan().Clear();
    }

    private static bool HasHandFeatures(ReadOnlySpan<float> frame, int offset)
    {
        // Missing and invalid observations are encoded as an all-zero hand.
        for (int i = 0; i < SignFeatureLayout.HandLandmarkCount * 3; i++)
        {
            if (frame[offset + i] != 0f)
            {
                return true;
            }
        }
        return false;
    }

    private float FingerArticulationSpeed(int offset, float dt)
    {
        Vector3 beforeWrist = SignFeatureLayout.ReadPoint(_previousFrame, offset);
        Vector3 currentWrist = SignFeatureLayout.ReadPoint(_currentFrame, offset);
        float sumSquared = 0f;
        for (int i = 1; i < SignFeatureLayout.HandLandmarkCount; i++)
        {
            Vector3 before = SignFeatureLayout.ReadPoint(_previousFrame, offset + i * 3) - beforeWrist;
            Vector3 current = SignFeatureLayout.ReadPoint(_currentFrame, offset + i * 3) - currentWrist;
            sumSquared += Vector3.DistanceSquared(before, current);
        }
        return MathF.Sqrt(sumSquared / (SignFeatureLayout.HandLandmarkCount - 1)) / dt;
    }

    private float ComputeDeltaSeconds(long previousMs, long currentMs)
    {
        long deltaMs = currentMs - previousMs;
        if (deltaMs <= 0)
        {
            return _options.DefaultDeltaTimeSeconds;
        }

        return Math.Clamp(deltaMs * 0.001f, MinDeltaSeconds, MaxDeltaSeconds);
    }

    private void AccumulateBlendshapes(IReadOnlyList<float> blendshapes)
    {
        int count = Math.Min(BlendshapeCount, blendshapes.Count);
        for (int i = 0; i < count; i++)
        {
            float v = blendshapes[i];
            if (float.IsFinite(v) && v > _peakBlendshapes[i])
            {
                _peakBlendshapes[i] = Math.Clamp(v, 0f, 1f);
            }
        }
    }

    private static string InferFacialExpressionHint(ReadOnlySpan<float> b)
    {
        // Canonical 0-based ARKit 52 indices matching frontend/src/app/contracts/arkit-blendshapes.ts
        float painScore = AnatomicalCollisionDetector.ComputePainScore(new FacialPainBlendshapes(
            BrowDownLeft: b[41],
            BrowDownRight: b[42],
            EyeSquintLeft: b[10],
            EyeSquintRight: b[11],
            MouthStretchLeft: b[29],
            MouthStretchRight: b[30]));

        if (painScore >= 0.35f)
        {
            return "PAIN_BROW_FURROW";
        }

        float browInnerUp = b[43];
        float browOuterUp = (b[44] + b[45]) * 0.5f;
        if (browInnerUp >= 0.45f || browOuterUp >= 0.45f)
        {
            return "QUESTION_RAISED_BROWS";
        }

        float smileAvg = (b[23] + b[24]) * 0.5f;
        if (smileAvg >= 0.40f)
        {
            return "POLITE_SMILE";
        }

        float frownAvg = (b[25] + b[26]) * 0.5f;
        float browDownAvg = (b[41] + b[42]) * 0.5f;
        if (frownAvg >= 0.35f && browDownAvg >= 0.25f)
        {
            return "NEGATION_HEAD_SHAKE";
        }

        return "NEUTRAL";
    }
}
