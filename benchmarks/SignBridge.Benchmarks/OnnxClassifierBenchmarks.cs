using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using SignBridge.ML;

namespace SignBridge.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 2, iterationCount: 6)]
public class OnnxClassifierBenchmarks : IDisposable
{
    private OnnxSignClassifier? _classifier;
    private float[] _sample = [];
    private bool _disposed;

    [GlobalSetup]
    public void Setup()
    {
        string repoRoot = FindRepoRoot();
        string fullModel = Path.Combine(repoRoot, "models", "libras.onnx");
        string fixtureModel = Path.Combine(repoRoot, "tests", "SignBridge.Tests", "Fixtures", "tiny-sign-classifier.onnx");
        string modelPath = File.Exists(fullModel) ? fullModel : fixtureModel;

        _classifier = new OnnxSignClassifier(modelPath);
        _sample = new float[SignFeatureLayout.TotalFeatureCount];
        for (int i = 0; i < _sample.Length; i++)
        {
            _sample[i] = MathF.Sin(i * 0.025f) * 0.35f;
        }

        // Pre-warm both paths cleanly before measurements start.
        _ = _classifier.Classify(_sample);
        _ = _classifier.ClassifyNaiveForBenchmark(_sample);
    }

    [Benchmark(Baseline = true, Description = "Naive_Before_Allocating")]
    public SignClassificationResult NaiveBeforeAllocating()
    {
        return _classifier!.ClassifyNaiveForBenchmark(_sample);
    }

    [Benchmark(Description = "Optimized_After_ZeroAlloc")]
    public SignClassificationResult OptimizedAfterZeroAlloc()
    {
        return _classifier!.Classify(_sample);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        Dispose();
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            _classifier?.Dispose();
            _classifier = null;
        }

        _disposed = true;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate SignBridge.sln from benchmark base directory.");
    }
}
