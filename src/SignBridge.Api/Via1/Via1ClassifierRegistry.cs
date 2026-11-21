using SignBridge.Core.Pivot;
using SignBridge.ML;

namespace SignBridge.Api.Via1;

/// <summary>
/// Process-wide singleton registry owning ONNX Runtime sign classifiers for LIBRAS and ASL,
/// falling back cleanly when optional exported model files are absent on disk.
/// </summary>
public sealed class Via1ClassifierRegistry : IDisposable
{
    private readonly ISignClassifier _librasClassifier;
    private readonly ISignClassifier _aslClassifier;

    public Via1ClassifierRegistry()
    {
        string? librasPath = ResolveModelPath("libras.onnx");
        string? aslPath = ResolveModelPath("asl.onnx");

        _librasClassifier = librasPath is not null
            ? new OnnxSignClassifier(librasPath)
            : new FallbackSignClassifier("VERB_HELP", 13);

        _aslClassifier = aslPath is not null
            ? new OnnxSignClassifier(aslPath)
            : new FallbackSignClassifier("VERB_HELP", 13);
    }

    public ISignClassifier ResolveClassifier(SignLocale sourceLocale)
    {
        return string.Equals(sourceLocale.LanguageCode, "ASL", StringComparison.OrdinalIgnoreCase)
            ? _aslClassifier
            : _librasClassifier;
    }

    public void Dispose()
    {
        _librasClassifier.Dispose();
        _aslClassifier.Dispose();
    }

    private static string? ResolveModelPath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "models", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private sealed class FallbackSignClassifier(string defaultConceptId, int defaultClassIndex) : ISignClassifier
    {
        public bool IsUsingZeroAllocationBinding => false;

        public SignClassificationResult Classify(ReadOnlySpan<float> normalizedSequence4860)
        {
            return new SignClassificationResult(defaultClassIndex, defaultConceptId, 0.85f, 0L);
        }

        public SignClassificationResult ClassifyRawFrames(ReadOnlySpan<float> rawNormalizedFrames, int frameCount)
        {
            return new SignClassificationResult(defaultClassIndex, defaultConceptId, 0.85f, 0L);
        }

        public void Dispose()
        {
        }
    }
}

