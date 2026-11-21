namespace SignBridge.ML;

/// <summary>
/// Allocation-free classification outcome emitted by <see cref="ISignClassifier"/>.
/// </summary>
public readonly record struct SignClassificationResult(
    int ClassIndex,
    string ConceptId,
    float Confidence,
    long InferenceTimeMicroseconds);

/// <summary>
/// Real-time temporal sign classifier operating over canonical <c>30 × 162</c> landmark windows.
/// </summary>
public interface ISignClassifier : IDisposable
{
    bool IsUsingZeroAllocationBinding { get; }

    SignClassificationResult Classify(ReadOnlySpan<float> normalizedSequence4860);

    SignClassificationResult ClassifyRawFrames(ReadOnlySpan<float> rawNormalizedFrames, int frameCount);
}
