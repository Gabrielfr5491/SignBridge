using System.Text.Json;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

/// <summary>
/// Uses a tiny model of invented movements written by <c>tools/export_libras_sequence.py --fixture</c>, together
/// with the answers of the Python decoder.
/// </summary>
public sealed class LibrasSequenceModelTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly LibrasSequenceModel _model = new(FixturePath("tiny-libras-sequence.onnx"));
    private readonly Fixture _fixture = JsonSerializer.Deserialize<Fixture>(
        File.ReadAllText(FixturePath("tiny-libras-sequence.json")), JsonOptions)!;

    public void Dispose() => _model.Dispose();

    [Fact]
    public void ContinuousStream_GivesTheSameSentencesAsPython()
    {
        LibrasSentenceReader reader = _model.CreateReader();
        List<RecognizedSentence> found = [];
        for (int i = 0; i < _fixture.Times.Length; i++)
        {
            found.AddRange(reader.Push(Frame(i), _fixture.Times[i]));
        }

        found.Should().HaveCount(_fixture.Live, "sentences must come out while the person is still signing");
        found.AddRange(reader.Finish());

        found.Select(static s => s.Portuguese).Should().Equal(_fixture.Expected.Select(static e => e.Text));
        for (int i = 0; i < found.Count; i++)
        {
            found[i].Confidence.Should().BeApproximately(_fixture.Expected[i].Confidence, 0.002f);
        }

        found.Select(static s => s.EndTimestampMs).Should().BeInAscendingOrder();
    }

    [Fact]
    public void LongInterruption_ClosesTheSentenceBeforeIt()
    {
        LibrasSentenceReader reader = _model.CreateReader();
        List<RecognizedSentence> before = [];
        for (int i = 0; i < _fixture.Times.Length; i++)
        {
            before.AddRange(reader.Push(Frame(i), _fixture.Times[i]));
        }

        before.AddRange(reader.Push(Frame(0), _fixture.Times[^1] + 5000));

        before.Should().HaveCount(_fixture.Expected.Length);
        reader.Finish().Should().BeEmpty();
    }

    [Fact]
    public void StillPerson_ProducesNoSentence()
    {
        LibrasSentenceReader reader = _model.CreateReader();
        for (int i = 0; i < 300; i++)
        {
            reader.Push(Frame(0), i * 33L).Should().BeEmpty();
        }

        reader.Finish().Should().BeEmpty();
    }

    [Theory]
    [InlineData("pt-BR", "Portuguese")]
    [InlineData("en-US", "English")]
    public void Coordinator_SendsFinishedSentencesInTheRequestedLanguage(string language, string property)
    {
        using var registry = new Via1ClassifierRegistry();
        var coordinator = new Via1SessionCoordinator(registry, librasSequence: _model);
        List<UnifiedTranslationResult> results = [];
        for (int i = 0; i < _fixture.Times.Length + 60; i++)
        {
            // The last sentences are only given once it is clear that nothing else follows.
            int source = Math.Min(i, _fixture.Times.Length - 1);
            long time = _fixture.Times[source] + ((i - source) * 40);
            if (coordinator.TryProcessFrame("c", Payload(source, time), language, out Via1SegmentDispatch? dispatch))
            {
                results.Add(dispatch!.Provisional);
            }
        }

        string[] texts = [.. _model.Settings.Sentences.Select(s => property == "English" ? s.En : s.Pt)];
        results.Should().NotBeEmpty();
        results.Should().OnlyContain(r => r.IsFinal && r.TokenCount == 1 && texts.Contains(r.RefinedSentence));
        results.Should().OnlyContain(r => r.Confidence >= _model.Settings.MinConfidence);
        results.Select(static r => r.SequenceId).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    private float[] Frame(int index)
    {
        float[] frame = new float[SignFeatureLayout.FeaturesPerFrame];
        for (int c = 0; c < _fixture.Columns.Length; c++)
        {
            frame[_fixture.Columns[c]] = _fixture.Frames[index][c];
        }

        return frame;
    }

    /// <summary>Turns a normalized frame back into camera landmarks: shoulders one metre apart, Y and Z flipped.</summary>
    private HolisticFramePayload Payload(int index, long timestampMs)
    {
        float[] frame = Frame(index);
        float[] pose = new float[33 * 3];
        frame.AsSpan(0, 36).CopyTo(pose.AsSpan(11 * 3));
        return new HolisticFramePayload
        {
            SessionId = "turn",
            TimestampMs = timestampMs,
            PoseWorldLandmarks = Flip(pose),
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = Flip(frame[99..162]),
            SourceLanguage = "LIBRAS-BR",
        };
    }

    private static float[] Flip(float[] points) => [.. points.Select(static (v, i) => i % 3 == 0 ? v : -v)];

    private static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "SignBridge.Tests", "Fixtures", name);
    }

    private sealed record Fixture(
        long[] Times, int[] Columns, float[][] Frames, int Live, ExpectedSentence[] Expected);

    private sealed record ExpectedSentence(string Text, float Confidence);
}
