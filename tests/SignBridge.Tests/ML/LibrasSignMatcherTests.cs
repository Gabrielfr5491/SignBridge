using System.Text.Json;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.ML;

namespace SignBridge.Tests.ML;

/// <summary>
/// Uses an untrained network with three invented signs, written by <c>tools/train_sign_matcher.py fixture</c>, and
/// what Python answers for one more take of the second one.
/// </summary>
public sealed class LibrasSignMatcherTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly LibrasSignMatcher _matcher = new(FixturePath("tiny-libras-signs.onnx"));
    private readonly LibrasSequenceModel _sentences; // reads the same sentences as ever, but is never sure of them
    private readonly float[][] _sign;
    private readonly float[] _expected;

    public LibrasSignMatcherTests()
    {
        using LibrasSequenceModel sure = new(FixturePath("tiny-libras-sequence.onnx"));
        _sentences = new(FixturePath("tiny-libras-sequence.onnx"))
        {
            Settings = sure.Settings with { MinConfidence = 1.01f },
        };
        Fixture fixture = JsonSerializer.Deserialize<Fixture>(
            File.ReadAllText(FixturePath("tiny-libras-signs.json")), JsonOptions)!;
        _expected = fixture.Expected;
        _sign = [.. fixture.Frames.Select(values =>
        {
            float[] frame = new float[SignFeatureLayout.FeaturesPerFrame];
            for (int c = 0; c < fixture.Columns.Length; c++)
            {
                frame[fixture.Columns[c]] = values[c];
            }

            return frame;
        })];
    }

    public void Dispose()
    {
        _matcher.Dispose();
        _sentences.Dispose();
    }

    [Fact]
    public void Compare_GivesTheSameSimilarityAsPython()
    {
        float[] similarity = _matcher.Compare(_sign);

        similarity.Should().HaveSameCount(_expected);
        for (int i = 0; i < _expected.Length; i++)
        {
            similarity[i].Should().BeApproximately(_expected[i], 0.001f);
        }
    }

    [Fact]
    public void Suggest_PutsTheClosestSignFirst()
    {
        IReadOnlyList<SuggestedSign> suggestions = _matcher.Suggest(_sign);

        suggestions.Should().HaveCount(_matcher.Settings.Options);
        suggestions[0].Portuguese.Should().Be("Dois");
        suggestions.Select(static s => s.Similarity).Should().BeInDescendingOrder();
    }

    [Fact]
    public void Suggest_ReadsALeftHandedPersonInAMirror()
    {
        float[][] mirrored = [.. _sign.Select(static frame =>
        {
            float[] other = new float[frame.Length];
            SignFeatureLayout.CopyMirrored(frame, other);
            return other;
        })];

        _matcher.Suggest(mirrored)[0].Should().Be(_matcher.Suggest(_sign)[0]);
    }

    [Fact]
    public void Suggest_SaysNothingAboutWhatCannotBeOneSign()
    {
        _matcher.Suggest([]).Should().BeEmpty();
        _matcher.Suggest([.. _sign.Take(_matcher.Settings.Shortest - 1)]).Should().BeEmpty();
        _matcher.Suggest([.. Enumerable.Repeat(_sign[10], _matcher.Settings.Longest + 1)]).Should().BeEmpty();
    }

    [Fact]
    public void Reader_KeepsOnlyWhatWasSignedAndNotRead()
    {
        LibrasSentenceReader reader = _sentences.CreateReader();
        reader.TakeUnread().Should().BeNull();
        long time = 0;
        Push(reader, Resting, 10, ref time);
        foreach (float[] frame in _sign)
        {
            Push(reader, frame, 1, ref time);
        }

        reader.TakeUnread().Should().BeNull("the hands are still up");
        Push(reader, Resting, 10, ref time);

        int raised = _sign.Count(static f => SignFeatureLayout.RaisedHands(f).Right);
        reader.TakeUnread()!.Count.Should().BeInRange(raised - 1, _sign.Length + 1);
        reader.TakeUnread().Should().BeNull("it is given only once");
    }

    [Fact]
    public void Reader_DoesNotOfferASentenceItAlreadyRead()
    {
        using LibrasSequenceModel anything = new(FixturePath("tiny-libras-sequence.onnx"))
        {
            Settings = _sentences.Settings with { MinConfidence = 0 },
        };
        LibrasSentenceReader reader = anything.CreateReader();
        long time = 0;
        List<RecognizedSentence> found = [];
        foreach (float[] frame in (float[][])[.. _sign, .. Enumerable.Repeat(Resting, 10)])
        {
            found.AddRange(reader.Push(frame, time += 67));
        }

        found.Should().NotBeEmpty();
        reader.TakeUnread().Should().BeNull();
    }

    [Theory]
    [InlineData("pt-BR", "Dois")]
    [InlineData("en-US", "Two")]
    public void Coordinator_OffersSimilarSignsWhenNothingWasRead(string language, string first)
    {
        using var registry = new Via1ClassifierRegistry();
        var coordinator = new Via1SessionCoordinator(registry, librasSequence: _sentences, librasSigns: _matcher);
        List<Via1CameraRecognitionStatus> offers = [];
        List<float[]> stream = [.. Enumerable.Repeat(Resting, 10), .. _sign, .. Enumerable.Repeat(Resting, 10)];
        for (int i = 0; i < stream.Count; i++)
        {
            coordinator.TryProcessFrame("c", Payload(stream[i], i * 1000L / 15), language, out _, out var status)
                .Should().BeFalse();
            if (status?.Suggestions.Count > 0)
            {
                offers.Add(status);
            }
        }

        Via1CameraRecognitionStatus offer = offers.Should().ContainSingle().Subject;
        offer.State.Should().Be("UNRECOGNIZED_SIGN");
        offer.SessionId.Should().Be("turn");
        offer.Suggestions[0].Should().Be(new Via1SignSuggestion { Gloss = "DOIS", Text = first });
    }

    private float[] Resting
    {
        get
        {
            float[] frame = [.. _sign[0]];
            frame.AsSpan(99, 63).Clear();
            frame[16] = -1.2f; // right wrist below the elbow
            return frame;
        }
    }

    private static void Push(LibrasSentenceReader reader, float[] frame, int count, ref long time)
    {
        for (int i = 0; i < count; i++, time += 67)
        {
            reader.Push(frame, time);
        }
    }

    /// <summary>Turns a normalized frame back into camera landmarks: shoulders one metre apart, Y and Z flipped.</summary>
    private static HolisticFramePayload Payload(float[] frame, long timestampMs)
    {
        float[] pose = new float[33 * 3];
        frame.AsSpan(0, 36).CopyTo(pose.AsSpan(11 * 3));
        float[] hand = frame[99..162];
        return new HolisticFramePayload
        {
            SessionId = "turn",
            TimestampMs = timestampMs,
            PoseWorldLandmarks = Flip(pose),
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = hand.AsSpan().ContainsAnyExcept(0f) ? Flip(hand) : [],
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

    private sealed record Fixture(int[] Columns, float[][] Frames, float[] Expected);
}
