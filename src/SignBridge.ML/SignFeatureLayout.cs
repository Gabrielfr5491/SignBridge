using System.Numerics;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;

namespace SignBridge.ML;

/// <summary>
/// Canonical tensor layout constants and zero-allocation feature extraction helpers matching
/// <c>tools/dataset_miner.py</c> (<c>(T=30, F=162)</c> normalized glTF 2.0 coordinates).
/// </summary>
public static class SignFeatureLayout
{
    public const int SequenceLength = 30;
    public const int PoseUpperStartIndex = 11;
    public const int PoseUpperLandmarkCount = 12; // indices 11..22 inclusive
    public const int HandLandmarkCount = 21;
    public const int TotalLandmarksPerFrame = PoseUpperLandmarkCount + HandLandmarkCount + HandLandmarkCount; // 54
    public const int FeaturesPerFrame = TotalLandmarksPerFrame * 3; // 162
    public const int TotalFeatureCount = SequenceLength * FeaturesPerFrame; // 4860
    public const int MvpClassCount = 40;

    private const int MinimumPoseFloatCount = 23 * 3;
    private const int HandFloatCount = HandLandmarkCount * 3;
    internal const int LeftHandFeatureOffset = PoseUpperLandmarkCount * 3; // 36
    internal const int RightHandFeatureOffset = LeftHandFeatureOffset + HandFloatCount; // 99

    internal const int LeftWristFeatureOffset = (15 - PoseUpperStartIndex) * 3; // 12
    internal const int RightWristFeatureOffset = (16 - PoseUpperStartIndex) * 3; // 15
    internal const int LeftElbowFeatureOffset = (13 - PoseUpperStartIndex) * 3; // 6
    internal const int RightElbowFeatureOffset = (14 - PoseUpperStartIndex) * 3; // 9

    /// <summary>
    /// Which hands the camera sees above their elbows in a normalized frame. Same rule as <c>raised_hands</c> in
    /// <c>tools/libras_sequence.py</c>.
    /// </summary>
    public static (bool Left, bool Right) RaisedHands(ReadOnlySpan<float> frame) => (
        IsRaised(frame, LeftWristFeatureOffset, LeftElbowFeatureOffset, LeftHandFeatureOffset),
        IsRaised(frame, RightWristFeatureOffset, RightElbowFeatureOffset, RightHandFeatureOffset));

    /// <summary>
    /// Whether it was signed by a left-handed person. Same rule as <c>leading_hand_right</c> in <c>tools/sign_matcher.py</c>.
    /// </summary>
    public static bool LeadsWithLeftHand(IReadOnlyList<float[]> frames)
    {
        int leading = 0; // frames only the left hand was up, minus those of the right hand
        foreach (float[] frame in frames)
        {
            (bool left, bool right) = RaisedHands(frame);
            leading += left == right ? 0 : left ? 1 : -1;
        }

        return leading > 3;
    }

    /// <summary>Copies a normalized frame as a left-handed person would sign it: sides swapped and X reversed.</summary>
    public static void CopyMirrored(ReadOnlySpan<float> frame, Span<float> destination)
    {
        for (int point = 0; point < TotalLandmarksPerFrame; point++)
        {
            // Pose landmarks alternate left and right; the two hands follow them.
            int source = point < PoseUpperLandmarkCount ? point ^ 1
                : point < PoseUpperLandmarkCount + HandLandmarkCount ? point + HandLandmarkCount
                : point - HandLandmarkCount;
            destination[point * 3] = -frame[source * 3];
            destination[(point * 3) + 1] = frame[(source * 3) + 1];
            destination[(point * 3) + 2] = frame[(source * 3) + 2];
        }
    }

    /// <summary>Frames one after the other, as the networks read them: the signs of a left-handed person in a mirror.</summary>
    internal static float[] WithLeadingHandRight(IReadOnlyList<float[]> frames)
    {
        bool mirrored = LeadsWithLeftHand(frames);
        float[] values = new float[frames.Count * FeaturesPerFrame];
        for (int i = 0; i < frames.Count; i++)
        {
            Span<float> destination = values.AsSpan(i * FeaturesPerFrame, FeaturesPerFrame);
            if (mirrored)
            {
                CopyMirrored(frames[i], destination);
            }
            else
            {
                frames[i].CopyTo(destination);
            }
        }

        return values;
    }

    private static bool IsRaised(ReadOnlySpan<float> frame, int wrist, int elbow, int hand) =>
        frame[wrist + 1] > frame[elbow + 1] && IsSeen(frame, hand);

    /// <summary>A hand the camera does not see is all zeros.</summary>
    internal static bool IsSeen(ReadOnlySpan<float> frame, int hand) => frame.Slice(hand, HandFloatCount).ContainsAnyExcept(0f);

    /// <summary>
    /// Converts MediaPipe world landmarks in <paramref name="frame"/> to glTF 2.0 space, applies
    /// shoulder-span anatomical normalization, and writes <see cref="FeaturesPerFrame"/> (162) floats
    /// directly into <paramref name="destination"/> with zero heap allocations.
    /// </summary>
    public static bool TryExtractFrameFeatures(HolisticFramePayload frame, Span<float> destination)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (destination.Length < FeaturesPerFrame)
        {
            throw new ArgumentException(
                $"Destination span must contain at least {FeaturesPerFrame} floats.",
                nameof(destination));
        }

        IReadOnlyList<float> pose = frame.PoseWorldLandmarks;
        if (pose.Count < MinimumPoseFloatCount)
        {
            return false;
        }

        if (!TryReadGltfPoint(pose, AnatomicalNormalizer.LeftShoulderPoseIndex, out Vector3 leftShoulder)
            || !TryReadGltfPoint(pose, AnatomicalNormalizer.RightShoulderPoseIndex, out Vector3 rightShoulder))
        {
            return false;
        }

        float span = Vector3.Distance(leftShoulder, rightShoulder);
        if (!float.IsFinite(span) || span < AnatomicalNormalizer.MinimumShoulderSpanMeters)
        {
            return false;
        }

        Vector3 origin = (leftShoulder + rightShoulder) * 0.5f;
        float invSpan = 1f / span;

        for (int i = 0; i < PoseUpperLandmarkCount; i++)
        {
            int poseIdx = PoseUpperStartIndex + i;
            if (!TryReadGltfPoint(pose, poseIdx, out Vector3 pt))
            {
                return false;
            }

            Vector3 norm = (pt - origin) * invSpan;
            int outOffset = i * 3;
            destination[outOffset] = norm.X;
            destination[outOffset + 1] = norm.Y;
            destination[outOffset + 2] = norm.Z;
        }

        ExtractHandOrZero(
            frame.LeftHandWorldLandmarks,
            origin,
            invSpan,
            destination.Slice(LeftHandFeatureOffset, HandFloatCount));

        ExtractHandOrZero(
            frame.RightHandWorldLandmarks,
            origin,
            invSpan,
            destination.Slice(RightHandFeatureOffset, HandFloatCount));

        return true;
    }

    /// <summary>
    /// Linearly resamples <paramref name="sourceFrameCount"/> contiguous normalized frames into
    /// <see cref="TotalFeatureCount"/> (30 × 162) floats inside <paramref name="destination"/> without allocations.
    /// </summary>
    public static void ResampleFrames(
        ReadOnlySpan<float> sourceFrames,
        int sourceFrameCount,
        Span<float> destination)
    {
        if (sourceFrameCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceFrameCount), sourceFrameCount, "Must contain at least 1 frame.");
        }

        int requiredSourceFloats = sourceFrameCount * FeaturesPerFrame;
        if (sourceFrames.Length < requiredSourceFloats)
        {
            throw new ArgumentException("Source frame span is shorter than sourceFrameCount * FeaturesPerFrame.", nameof(sourceFrames));
        }

        if (destination.Length < TotalFeatureCount)
        {
            throw new ArgumentException($"Destination span must hold at least {TotalFeatureCount} floats.", nameof(destination));
        }

        if (sourceFrameCount == SequenceLength)
        {
            sourceFrames[..TotalFeatureCount].CopyTo(destination);
            return;
        }

        if (sourceFrameCount == 1)
        {
            ReadOnlySpan<float> singleFrame = sourceFrames[..FeaturesPerFrame];
            for (int t = 0; t < SequenceLength; t++)
            {
                singleFrame.CopyTo(destination.Slice(t * FeaturesPerFrame, FeaturesPerFrame));
            }
            return;
        }

        double maxSrcIndex = sourceFrameCount - 1;
        double maxDstIndex = SequenceLength - 1;

        for (int t = 0; t < SequenceLength; t++)
        {
            double srcPos = t * maxSrcIndex / maxDstIndex;
            int idx0 = (int)srcPos;
            int idx1 = Math.Min(sourceFrameCount - 1, idx0 + 1);
            float frac = (float)(srcPos - idx0);
            float invFrac = 1f - frac;

            ReadOnlySpan<float> row0 = sourceFrames.Slice(idx0 * FeaturesPerFrame, FeaturesPerFrame);
            ReadOnlySpan<float> row1 = sourceFrames.Slice(idx1 * FeaturesPerFrame, FeaturesPerFrame);
            Span<float> dstRow = destination.Slice(t * FeaturesPerFrame, FeaturesPerFrame);

            for (int f = 0; f < FeaturesPerFrame; f++)
            {
                dstRow[f] = (row0[f] * invFrac) + (row1[f] * frac);
            }
        }
    }

    internal static Vector3 ReadPoint(ReadOnlySpan<float> frame162, int offset)
    {
        return new Vector3(frame162[offset], frame162[offset + 1], frame162[offset + 2]);
    }

    private static bool TryReadGltfPoint(IReadOnlyList<float> buffer, int landmarkIndex, out Vector3 gltfPoint)
    {
        int offset = landmarkIndex * 3;
        float x = buffer[offset];
        float y = buffer[offset + 1];
        float z = buffer[offset + 2];

        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
        {
            gltfPoint = default;
            return false;
        }

        gltfPoint = CoordinateAxisConverter.MediaPipeToGltf(new Vector3(x, y, z));
        return true;
    }

    private static void ExtractHandOrZero(
        IReadOnlyList<float> hand,
        Vector3 origin,
        float invSpan,
        Span<float> destination63)
    {
        if (hand.Count < HandFloatCount)
        {
            destination63.Clear();
            return;
        }

        float absSum = 0f;
        for (int i = 0; i < HandLandmarkCount; i++)
        {
            int srcOffset = i * 3;
            float x = hand[srcOffset];
            float y = hand[srcOffset + 1];
            float z = hand[srcOffset + 2];
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
            {
                destination63.Clear();
                return;
            }

            absSum += MathF.Abs(x) + MathF.Abs(y) + MathF.Abs(z);
            Vector3 pt = CoordinateAxisConverter.MediaPipeToGltf(new Vector3(x, y, z));
            Vector3 norm = (pt - origin) * invSpan;
            destination63[srcOffset] = norm.X;
            destination63[srcOffset + 1] = norm.Y;
            destination63[srcOffset + 2] = norm.Z;
        }

        if (absSum <= 1e-6f)
        {
            destination63.Clear();
        }
    }
}
