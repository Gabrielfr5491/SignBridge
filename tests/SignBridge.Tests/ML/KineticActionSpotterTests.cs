using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

public sealed class KineticActionSpotterTests
{
    [Fact]
    public void FrozenImageWithHand_TrackerSettlingAtStartupAndAfterReset_ShouldNotEmit()
    {
        var spotter = new KineticActionSpotter();
        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        // One still image can produce several progressively smaller wrist corrections in VIDEO mode.
        float[] offsets = [0f, 0.018f, 0.030f, 0.039f, 0.046f, 0.051f, 0.055f];
        for (int run = 0; run < 2; run++)
        {
            for (int f = 0; f < 100; f++)
            {
                float x = 0.2f + offsets[Math.Min(f, offsets.Length - 1)];
                var frame = BuildSyntheticFrame("frozen", f * 33L, new(x, 0.12f, -0.15f));
                spotter.TryProcessFrame(frame, sequence, out _).Should().BeFalse();
            }
            spotter.Reset();
        }
    }

    [Theory]
    [InlineData(0, 0.12f)]
    [InlineData(8, 0.04f)]
    public void ShortGestureWithHoldAndReturn_ShouldEmitExactlyOnce(int restFrames, float excursion)
    {
        var spotter = new KineticActionSpotter();
        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        // A short reach with an internal hold and a return to the starting position at 30 fps.
        float[] reach = [0f, 0.2f, 0.55f, 0.85f, 1f, 1f, 1f, 0.7f, 0.3f, 0f];
        List<KineticSegmentMetadata> segments = [];
        for (int f = 0; f < restFrames + reach.Length + 12; f++)
        {
            float z = reach[Math.Clamp(f - restFrames, 0, reach.Length - 1)] * excursion;
            var frame = BuildSyntheticFrame("short", f * 33L, new(0.2f, 0.12f, -0.15f - z));
            if (spotter.TryProcessFrame(frame, sequence, out var segment))
            {
                segments.Add(segment);
            }
        }
        var gesture = segments.Should().ContainSingle().Subject;
        gesture.StartTimestampMs.Should().Be(restFrames * 33L);
        gesture.ActiveFrameCount.Should().Be(reach.Length + 1);
    }

    [Fact]
    public void HandTrackingTranslationAndSingleHandLossWithStillPose_ShouldNotEmit()
    {
        var spotter = new KineticActionSpotter();
        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        for (int f = 0; f < 60; f++)
        {
            var frame = BuildSyntheticFrame("still", f * 33L, new(0.2f, 0.12f, -0.15f));
            var hand = (float[])frame.RightHandWorldLandmarks;
            for (int i = 0; i < 21; i++)
            {
                hand[i * 3] += f % 2 == 0 ? 0.03f : -0.03f;
            }
            if (f is >= 20 and <= 23)
            {
                frame = frame with { RightHandWorldLandmarks = [] };
            }
            spotter.TryProcessFrame(frame, sequence, out _).Should().BeFalse();
        }
    }

    [Fact]
    public void TwoFingerGesturesWithStillWrists_ShouldEmitTwoDistinctWindows()
    {
        var spotter = new KineticActionSpotter();
        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        List<KineticSegmentMetadata> segments = [];
        long timestamp = 0;
        void Feed(float movement)
        {
            timestamp += 33;
            var frame = BuildSyntheticFrame("finger-turn", timestamp, new(0.2f, 0.12f, -0.15f));
            var hand = (float[])frame.RightHandWorldLandmarks;
            // Independent articulation; the wrist and upper-body pose remain fixed.
            for (int i = 1; i < 21; i++)
            {
                hand[i * 3 + 2] += movement * (i % 4 + 1) / 4f;
            }
            if (spotter.TryProcessFrame(frame, sequence, out var candidate))
            {
                segments.Add(candidate);
            }
        }
        for (int i = 0; i < 10; i++)
        {
            Feed(0f);
        }
        for (int gesture = 0; gesture < 2; gesture++)
        {
            float sign = gesture == 0 ? 1f : -1f;
            for (int i = 0; i < 8; i++)
            {
                Feed(sign * 0.011f * i);
            }
            for (int i = 0; i < 10; i++)
            {
                Feed(sign * 0.077f);
            }
            if (gesture == 0)
            {
                // Second sign starts from the previous pose, not a camera restart.
                for (int i = 0; i < 10; i++)
                {
                    Feed(0.077f);
                }
            }
        }
        segments.Should().HaveCount(2);
        segments[1].StartTimestampMs.Should().BeGreaterThan(segments[0].EndTimestampMs);
    }

    [Fact]
    public void TryProcessFrame_RestThenMotionThenRest_ShouldEmitWindowWithDirectionalVerb()
    {
        var spotter = new KineticActionSpotter(new KineticSpotterOptions(
            StartSpeedThreshold: 0.35f,
            EndSpeedThreshold: 0.18f,
            MinActiveFrames: 6,
            MaxWindowFrames: 60,
            QuietFramesToComplete: 4));

        Span<float> sequence = new float[SignFeatureLayout.TotalFeatureCount];
        bool emitted = false;
        KineticSegmentMetadata metadata = default;

        long timestampMs = 0;

        // 8 rest frames
        for (int f = 0; f < 8; f++)
        {
            timestampMs += 33;
            HolisticFramePayload frame = BuildSyntheticFrame(
                sessionId: "sess-1",
                timestampMs: timestampMs,
                rightWristMp: new(0.2f, 0.3f, 0.0f));
            spotter.TryProcessFrame(frame, sequence, out _).Should().BeFalse();
        }

        // 16 active frames moving physically forward (-Z in MediaPipe => +Z in glTF => 1S_TO_2S)
        for (int f = 0; f < 16; f++)
        {
            timestampMs += 33;
            float zMp = -0.05f * f;
            HolisticFramePayload frame = BuildSyntheticFrame(
                sessionId: "sess-1",
                timestampMs: timestampMs,
                rightWristMp: new(0.2f, 0.0f, zMp),
                browInnerUp: 0.8f,
                browOuterUp: 0.75f);
            spotter.TryProcessFrame(frame, sequence, out _).Should().BeFalse();
        }

        // 6 quiet frames to finish segment cleanly
        for (int f = 0; f < 6; f++)
        {
            timestampMs += 33;
            HolisticFramePayload frame = BuildSyntheticFrame(
                sessionId: "sess-1",
                timestampMs: timestampMs,
                rightWristMp: new(0.2f, 0.0f, -0.75f),
                browInnerUp: 0.8f,
                browOuterUp: 0.75f);
            if (spotter.TryProcessFrame(frame, sequence, out KineticSegmentMetadata candidate))
            {
                emitted = true;
                metadata = candidate;
            }
        }

        emitted.Should().BeTrue();
        metadata.SessionId.Should().Be("sess-1");
        metadata.ActiveFrameCount.Should().BeGreaterThanOrEqualTo(10);
        metadata.DirectionalVerb.WireCode.Should().Be(DirectionalVerbCodes.FirstToSecond);
        metadata.FacialExpressionHint.Should().Be("QUESTION_RAISED_BROWS");

        // Verify normalized glTF buffer contains finite landmarks
        float maxAbs = 0f;
        for (int i = 0; i < sequence.Length; i++)
        {
            float abs = MathF.Abs(sequence[i]);
            float.IsFinite(abs).Should().BeTrue();
            if (abs > maxAbs)
            {
                maxAbs = abs;
            }
        }
        maxAbs.Should().BeGreaterThan(0.1f);
    }

    [Fact]
    public void TryProcessFrame_ShortMicroJitterBelowMinActiveFrames_ShouldNotEmitFalsePositive()
    {
        var spotter = new KineticActionSpotter();
        Span<float> sequence = new float[SignFeatureLayout.TotalFeatureCount];
        long timestampMs = 0;

        // 4 rest frames, 2 jitter frames, 10 rest frames
        for (int f = 0; f < 16; f++)
        {
            timestampMs += 33;
            float zMp = f is 5 or 6 ? -0.25f : 0.0f;
            HolisticFramePayload frame = BuildSyntheticFrame("sess-jitter", timestampMs, new(0.2f, 0.2f, zMp));
            spotter.TryProcessFrame(frame, sequence, out _).Should().BeFalse();
        }
    }

    [Fact]
    public void TryProcessFrame_InwardMotionAndPainBlendshapes_ShouldDetectSecondToFirstAndPainHint()
    {
        var spotter = new KineticActionSpotter(new KineticSpotterOptions(
            StartSpeedThreshold: 0.35f,
            EndSpeedThreshold: 0.18f,
            MinActiveFrames: 6,
            MaxWindowFrames: 60,
            QuietFramesToComplete: 3));

        Span<float> sequence = new float[SignFeatureLayout.TotalFeatureCount];
        long timestampMs = 0;
        bool emitted = false;
        KineticSegmentMetadata metadata = default;

        // Moving inward (+Z in MediaPipe => -Z in glTF => 2S_TO_1S)
        for (int f = 0; f < 14; f++)
        {
            timestampMs += 33;
            float zMp = -0.8f + (0.06f * f);
            HolisticFramePayload frame = BuildSyntheticFrame(
                "sess-inward",
                timestampMs,
                new(0.2f, 0.0f, zMp),
                browDown: 0.85f,
                eyeSquint: 0.7f);
            spotter.TryProcessFrame(frame, sequence, out _);
        }

        for (int f = 0; f < 6; f++)
        {
            timestampMs += 33;
            HolisticFramePayload frame = BuildSyntheticFrame(
                "sess-inward",
                timestampMs,
                new(0.2f, 0.0f, -0.02f),
                browDown: 0.85f,
                eyeSquint: 0.7f);
            if (spotter.TryProcessFrame(frame, sequence, out KineticSegmentMetadata candidate))
            {
                emitted = true;
                metadata = candidate;
            }
        }

        emitted.Should().BeTrue();
        metadata.DirectionalVerb.WireCode.Should().Be(DirectionalVerbCodes.SecondToFirst);
        metadata.FacialExpressionHint.Should().Be("PAIN_BROW_FURROW");
    }

    [Fact]
    public void TryProcessFrame_ContinuousLongMotion_ShouldFlushAtMaxWindowFrames()
    {
        var spotter = new KineticActionSpotter(new KineticSpotterOptions(
            StartSpeedThreshold: 0.35f,
            EndSpeedThreshold: 0.18f,
            MinActiveFrames: 6,
            MaxWindowFrames: 12,
            QuietFramesToComplete: 4));

        Span<float> sequence = new float[SignFeatureLayout.TotalFeatureCount];
        bool flushed = false;
        KineticSegmentMetadata metadata = default;

        for (int f = 0; f < 16; f++)
        {
            HolisticFramePayload frame = BuildSyntheticFrame(
                "sess-flush",
                timestampMs: (f + 1) * 33L,
                rightWristMp: new(0.2f, 0.0f, -0.05f * f));
            if (spotter.TryProcessFrame(frame, sequence, out KineticSegmentMetadata candidate))
            {
                flushed = true;
                metadata = candidate;
                break;
            }
        }

        flushed.Should().BeTrue();
        metadata.ActiveFrameCount.Should().Be(12);
    }

    [Fact]
    public void TryProcessFrame_SmileAndNegationBlendshapes_ShouldUseCanonicalZeroBasedArkitIndices()
    {
        string smileHint = RunWindowWithBlendshapes(blendshapes =>
        {
            blendshapes[23] = 0.70f; // mouthSmileLeft
            blendshapes[24] = 0.70f; // mouthSmileRight
        });
        smileHint.Should().Be("POLITE_SMILE");

        string negationHint = RunWindowWithBlendshapes(blendshapes =>
        {
            blendshapes[25] = 0.60f; // mouthFrownLeft
            blendshapes[26] = 0.60f; // mouthFrownRight
            blendshapes[41] = 0.35f; // browDownLeft
            blendshapes[42] = 0.35f; // browDownRight
        });
        negationHint.Should().Be("NEGATION_HEAD_SHAKE");
    }

    private static string RunWindowWithBlendshapes(Action<float[]> configureBlendshapes)
    {
        var spotter = new KineticActionSpotter(new KineticSpotterOptions(
            StartSpeedThreshold: 0.35f,
            EndSpeedThreshold: 0.18f,
            MinActiveFrames: 6,
            MaxWindowFrames: 60,
            QuietFramesToComplete: 3));

        Span<float> sequence = new float[SignFeatureLayout.TotalFeatureCount];
        long ts = 0;

        for (int f = 0; f < 10; f++)
        {
            ts += 33;
            HolisticFramePayload frame = BuildSyntheticFrame("sess-expr", ts, new(0.2f, 0.0f, -0.05f * f));
            configureBlendshapes((float[])frame.FaceBlendshapes);
            spotter.TryProcessFrame(frame, sequence, out _);
        }

        for (int f = 0; f < 5; f++)
        {
            ts += 33;
            HolisticFramePayload frame = BuildSyntheticFrame("sess-expr", ts, new(0.2f, 0.0f, -0.45f));
            configureBlendshapes((float[])frame.FaceBlendshapes);
            if (spotter.TryProcessFrame(frame, sequence, out KineticSegmentMetadata candidate))
            {
                return candidate.FacialExpressionHint;
            }
        }

        throw new InvalidOperationException("Expected kinetic segment to emit for synthetic expression test.");
    }

    private static HolisticFramePayload BuildSyntheticFrame(
        string sessionId,
        long timestampMs,
        System.Numerics.Vector3 rightWristMp,
        float browInnerUp = 0f,
        float browOuterUp = 0f,
        float browDown = 0f,
        float eyeSquint = 0f)
    {
        float[] pose = new float[33 * 3];
        // Left shoulder (11) at (-0.2, 0, 0), Right shoulder (12) at (0.2, 0, 0) -> span = 0.4m
        pose[(11 * 3) + 0] = -0.2f;
        pose[(12 * 3) + 0] = 0.2f;
        pose[(13 * 3) + 0] = -0.3f;
        pose[(13 * 3) + 1] = 0.25f;
        pose[(14 * 3) + 0] = 0.3f;
        pose[(14 * 3) + 1] = 0.25f;
        pose[(15 * 3) + 0] = -0.2f;
        pose[(15 * 3) + 1] = 0.3f;
        pose[(16 * 3) + 0] = rightWristMp.X;
        pose[(16 * 3) + 1] = rightWristMp.Y;
        pose[(16 * 3) + 2] = rightWristMp.Z;

        float[] rightHand = new float[21 * 3];
        for (int i = 0; i < 21; i++)
        {
            rightHand[(i * 3) + 0] = rightWristMp.X;
            rightHand[(i * 3) + 1] = rightWristMp.Y - (i * 0.005f);
            rightHand[(i * 3) + 2] = rightWristMp.Z;
        }

        float[] blendshapes = new float[52];
        blendshapes[10] = eyeSquint;
        blendshapes[11] = eyeSquint;
        blendshapes[41] = browDown;
        blendshapes[42] = browDown;
        blendshapes[43] = browInnerUp;
        blendshapes[44] = browOuterUp;
        blendshapes[45] = browOuterUp;

        return new HolisticFramePayload
        {
            SessionId = sessionId,
            TimestampMs = timestampMs,
            SourceLanguage = "LIBRAS-BR",
            IsMirrored = false,
            PoseWorldLandmarks = pose,
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = rightHand,
            FaceBlendshapes = blendshapes,
        };
    }
}
