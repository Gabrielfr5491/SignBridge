using System.Numerics;

namespace SignBridge.ML;

/// <summary>
/// Tells, frame by frame, when a person starts and stops signing. Lowered hands are only a part of it: some signs are
/// made low, the camera loses a hand in the middle of others, and many people rest their hands on a table or in front of
/// the body, where the camera still sees them. Same rule as <c>SigningTurn</c> in tools/libras_decoder.py.
/// </summary>
/// <param name="pause">Frames with both hands low that end the turn, at least one.</param>
internal sealed class SigningTurn(int pause)
{
    private const float Low = 0.12f; // shoulder widths below the elbow: few signs are made lower than this
    private const int Unsure = 15; // frames without a raised hand that end the turn when it may be a low sign or a lost hand
    private const int Rest = 20; // frames that hands at rest stay in their place
    private const float RestHeight = 0.3f; // above the elbow, at most
    private const float RestMovement = 0.1f;

    private readonly Hand[] _latest = new Hand[2 * Rest]; // both hands of the last frames, in turns
    private int _count;
    private int _idle; // latest frames in a row without a raised hand
    private int _low; // the same, with both hands too low for a sign

    public bool Signing { get; private set; }

    /// <summary>Which hands the camera sees above their elbows, in the last frame.</summary>
    public (bool Left, bool Right) Raised { get; private set; }

    /// <returns>Whether the person has just stopped.</returns>
    public bool Push(ReadOnlySpan<float> frame)
    {
        int place = 2 * (_count++ % Rest);
        Hand left = _latest[place] = Hand.Left(frame);
        Hand right = _latest[place + 1] = Hand.Right(frame);
        Raised = (left.IsRaised, right.IsRaised);
        bool raised = left.IsRaised || right.IsRaised;
        _idle = raised ? 0 : _idle + 1;
        _low = left.IsLow && right.IsLow ? _low + 1 : 0;
        bool resting = _count >= Rest && IsAtRest(0) && IsAtRest(1);
        bool before = Signing;
        Signing = before ? _low < pause && _idle < Unsure && !resting : raised && !resting;
        return before && !Signing;
    }

    /// <summary>The camera saw the hand in one place, not high, or did not see it at all.</summary>
    private bool IsAtRest(int hand)
    {
        Vector3 middle = Vector3.Zero;
        int seen = 0;
        for (int i = hand; i < _latest.Length; i += 2)
        {
            if (_latest[i].Seen)
            {
                if (_latest[i].Height >= RestHeight)
                {
                    return false;
                }

                middle += _latest[i].Wrist;
                seen++;
            }
        }

        middle /= Math.Max(1, seen);
        for (int i = hand; i < _latest.Length; i += 2)
        {
            if (_latest[i].Seen && Vector3.Distance(_latest[i].Wrist, middle) >= RestMovement)
            {
                return false;
            }
        }

        return true;
    }

    /// <param name="Height">Of the wrist, above the elbow.</param>
    private readonly record struct Hand(Vector3 Wrist, float Height, bool Seen)
    {
        public bool IsRaised => Seen && Height > 0;

        public bool IsLow => Height <= (Seen ? -Low : 0);

        public static Hand Left(ReadOnlySpan<float> frame) => Of(
            frame, SignFeatureLayout.LeftWristFeatureOffset, SignFeatureLayout.LeftElbowFeatureOffset, SignFeatureLayout.LeftHandFeatureOffset);

        public static Hand Right(ReadOnlySpan<float> frame) => Of(
            frame, SignFeatureLayout.RightWristFeatureOffset, SignFeatureLayout.RightElbowFeatureOffset, SignFeatureLayout.RightHandFeatureOffset);

        private static Hand Of(ReadOnlySpan<float> frame, int wrist, int elbow, int hand) => new(
            new Vector3(frame.Slice(wrist, 3)), frame[wrist + 1] - frame[elbow + 1], SignFeatureLayout.IsSeen(frame, hand));
    }
}
