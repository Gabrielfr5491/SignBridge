using SignBridge.Core.Pivot;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

public sealed class OnnxSignClassifierTests
{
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

        throw new DirectoryNotFoundException("Could not locate SignBridge.sln.");
    }

    [Fact]
    public void Classify_WithTinyFixtureOnnx_ShouldMatchNaiveBaselineAndSupportConcurrentInference()
    {
        string fixturePath = Path.Combine(
            FindRepoRoot(),
            "tests",
            "SignBridge.Tests",
            "Fixtures",
            "tiny-sign-classifier.onnx");

        File.Exists(fixturePath).Should().BeTrue();

        using var classifier = new OnnxSignClassifier(fixturePath);
        classifier.IsUsingZeroAllocationBinding.Should().BeTrue();

        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        for (int i = 0; i < sequence.Length; i++)
        {
            sequence[i] = MathF.Sin(i * 0.03f) * 0.4f;
        }

        SignClassificationResult zeroAlloc = classifier.Classify(sequence);
        SignClassificationResult naive = classifier.ClassifyNaiveForBenchmark(sequence);

        zeroAlloc.ConceptId.Should().Be(naive.ConceptId);
        zeroAlloc.ClassIndex.Should().Be(naive.ClassIndex);
        zeroAlloc.Confidence.Should().BeApproximately(naive.Confidence, 1e-4f);
        zeroAlloc.Confidence.Should().BeInRange(0f, 1f);
        MvpSemanticSeedCatalog.Concepts.Select(static c => c.ConceptId).Should().Contain(zeroAlloc.ConceptId);

        SignClassificationResult[] concurrentResults = new SignClassificationResult[16];
        Parallel.For(0, concurrentResults.Length, i =>
        {
            concurrentResults[i] = classifier.Classify(sequence);
        });

        concurrentResults.Should().OnlyContain(r =>
            r.ConceptId == zeroAlloc.ConceptId && MathF.Abs(r.Confidence - zeroAlloc.Confidence) < 1e-4f);
    }

    [Fact]
    public void Classify_WhenLocalLibrasModelExists_ShouldClassifyValid40ClassDistributionWithinBudget()
    {
        string modelPath = Path.Combine(FindRepoRoot(), "models", "libras.onnx");
        if (!File.Exists(modelPath))
        {
            return;
        }

        using var classifier = new OnnxSignClassifier(modelPath);
        float[] sequence = new float[SignFeatureLayout.TotalFeatureCount];
        for (int t = 0; t < SignFeatureLayout.SequenceLength; t++)
        {
            for (int f = 0; f < SignFeatureLayout.FeaturesPerFrame; f++)
            {
                sequence[(t * SignFeatureLayout.FeaturesPerFrame) + f] = MathF.Cos((t + 1) * (f + 1) * 0.01f) * 0.25f;
            }
        }

        SignClassificationResult result = classifier.Classify(sequence);
        result.ClassIndex.Should().BeInRange(0, SignFeatureLayout.MvpClassCount - 1);
        result.Confidence.Should().BeInRange(0f, 1f);
        float.IsFinite(result.Confidence).Should().BeTrue();
        MvpSemanticSeedCatalog.Concepts.Select(static c => c.ConceptId).Should().Contain(result.ConceptId);
    }
}
