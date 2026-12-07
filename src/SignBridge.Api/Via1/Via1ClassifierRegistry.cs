using SignBridge.Core.Pivot;
using SignBridge.ML;

namespace SignBridge.Api.Via1;

/// <summary>
/// Process-wide singleton registry owning ONNX Runtime sign classifiers for LIBRAS and ASL,
/// falling back cleanly when optional exported model files are absent on disk while exposing load status.
/// </summary>
public sealed class Via1ClassifierRegistry : IDisposable
{
    private static readonly Action<ILogger, string, string, Exception?> LogModelFallback =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(1101, nameof(LogModelFallback)),
            "ONNX model '{ModelFile}' not found; Via 1 ({Language}) is using deterministic FallbackSignClassifier.");

    private readonly ISignClassifier _librasClassifier;
    private readonly ISignClassifier _aslClassifier;

    public Via1ClassifierRegistry(ILogger<Via1ClassifierRegistry>? logger = null)
    {
        string? librasPath = ResolveModelPath("libras.onnx");
        string? aslPath = ResolveModelPath("asl.onnx");

        if (librasPath is not null)
        {
            _librasClassifier = new OnnxSignClassifier(librasPath);
            IsLibrasModelLoaded = true;
        }
        else
        {
            _librasClassifier = new FallbackSignClassifier("VERB_HELP", 13);
            IsLibrasModelLoaded = false;
            if (logger is not null)
            {
                LogModelFallback(logger, "libras.onnx", "LIBRAS", null);
            }
        }

        if (aslPath is not null)
        {
            _aslClassifier = new OnnxSignClassifier(aslPath);
            IsAslModelLoaded = true;
        }
        else
        {
            _aslClassifier = new FallbackSignClassifier("VERB_HELP", 13);
            IsAslModelLoaded = false;
            if (logger is not null)
            {
                LogModelFallback(logger, "asl.onnx", "ASL", null);
            }
        }
    }

    public Via1ClassifierRegistry(
        ISignClassifier librasClassifier,
        ISignClassifier aslClassifier,
        bool isLibrasModelLoaded = true,
        bool isAslModelLoaded = true)
    {
        ArgumentNullException.ThrowIfNull(librasClassifier);
        ArgumentNullException.ThrowIfNull(aslClassifier);

        _librasClassifier = librasClassifier;
        _aslClassifier = aslClassifier;
        IsLibrasModelLoaded = isLibrasModelLoaded;
        IsAslModelLoaded = isAslModelLoaded;
    }

    public bool IsLibrasModelLoaded { get; }

    public bool IsAslModelLoaded { get; }

    public bool IsUsingFallback => !IsLibrasModelLoaded || !IsAslModelLoaded;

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
