using System.Text.Json;
using SignBridge.Api.Room;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.Core.Pivot;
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

        found.Should().HaveCount(_fixture.Live, "sentences must come out while the person is still signing, or when the hands rest");
        found.AddRange(reader.Finish());

        found.Select(static s => s.Portuguese).Should().Equal(_fixture.Expected.Select(static e => e.Text));
        for (int i = 0; i < found.Count; i++)
        {
            found[i].Confidence.Should().BeApproximately(_fixture.Expected[i].Confidence, 0.002f);
        }

        found.Select(static s => s.EndTimestampMs).Should().BeInAscendingOrder();
    }

    [Fact]
    public void LeftHandedPerson_IsReadLikeARightHandedOne()
    {
        LibrasSentenceReader reader = _model.CreateReader();
        List<RecognizedSentence> found = [];
        for (int i = 0; i < _fixture.Times.Length; i++)
        {
            float[] mirrored = new float[SignFeatureLayout.FeaturesPerFrame];
            SignFeatureLayout.CopyMirrored(Frame(i), mirrored);
            found.AddRange(reader.Push(mirrored, _fixture.Times[i]));
        }

        found.AddRange(reader.Finish());
        found.Select(static s => s.Portuguese).Should().Equal(_fixture.Expected.Select(static e => e.Text));
    }

    [Theory]
    [InlineData(4, 1)] // the hand came down for a moment, or the camera lost it: still the same sign
    [InlineData(25, 2)]
    public void SameSignAgain_CountsOnlyAfterAWhile(int restingFrames, int times)
    {
        int[] sign = [.. Three, .. Resting(restingFrames)];
        LibrasSentenceReader reader = _model.CreateReader();
        List<RecognizedSentence> found = [];
        long time = 0;
        foreach (int frame in (int[])[.. sign, .. sign])
        {
            found.AddRange(reader.Push(Frame(frame), time += 67));
        }

        found.Select(static s => s.Portuguese).Should().Equal(Enumerable.Repeat("Três.", times));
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

    [Fact]
    public void SignBySign_ASentenceOfOneSignIsOnlyAHint()
    {
        LibrasSentenceReader reader = _model.CreateReader(signBySign: true);
        long time = 0;
        Push(reader, [.. Three, .. Resting(25)], ref time).Should().BeEmpty();

        UnreadSigns unread = reader.TakeUnread()!;
        RecognizedSentence hint = unread.OneSign.Should().ContainSingle().Subject;
        hint.Portuguese.Should().Be("Três.");
        hint.EndTimestampMs.Should().BeInRange(unread.TimeOf(0), unread.TimeOf(unread.Frames.Count));

        Push(reader, [.. Three, .. Resting(25)], ref time);
        reader.TakeUnread()!.OneSign.Should().ContainSingle("the first one was about the signs before the pause")
            .Which.EndTimestampMs.Should().BeGreaterThan(hint.EndTimestampMs);
    }

    [Fact]
    public void SignBySign_SentencesOfSeveralSignsComeOutAsEver()
    {
        LibrasSentenceReader reader = _model.CreateReader(signBySign: true);
        List<RecognizedSentence> found = [];
        for (int i = 0; i < _fixture.Times.Length; i++)
        {
            found.AddRange(reader.Push(Frame(i), _fixture.Times[i]));
        }

        found.Select(static s => s.Portuguese).Should().Equal(
            _fixture.Expected.Select(static e => e.Text), "the first and the last one have one sign, but come with the others");
    }

    [Theory]
    [InlineData(6, 2, true)] // whoever read the first part left the sign for later
    [InlineData(6, 40, false)]
    [InlineData(18, 40, false)] // the sentence came out after the first part was read
    public void SignBySign_AHintStaysWithItsSignWhenThePersonGoesOn(int pose, int used, bool comesBack)
    {
        LibrasSentenceReader reader = _model.CreateReader(signBySign: true);
        long time = 0;
        Push(reader, [.. Three[..^5], .. Enumerable.Repeat(pose, 50)], ref time);
        reader.TakeUnread()!.Ended.Should().BeFalse();
        reader.Used(used);

        Push(reader, [.. Enumerable.Repeat(pose, used - 1), .. Resting(25)], ref time);
        reader.TakeUnread()!.OneSign.Should().HaveCount(comesBack ? 1 : 0);
    }

    [Fact]
    public void Coordinator_AsksAboutASentenceOfOneSignWhenItAlsoReadsSigns()
    {
        using var registry = new Via1ClassifierRegistry();
        using LibrasSignMatcher matcher = new(FixturePath("tiny-libras-signs.onnx"));
        var coordinator = new Via1SessionCoordinator(
            registry, librasSequence: _model, librasSigns: new LibrasSignReader(matcher));
        List<Via1SignRun> runs = [];
        long time = 0;
        foreach (int frame in (int[])[.. Three, .. Resting(25)])
        {
            coordinator.TryProcessFrame("c", Payload(frame, time += 67), "pt-BR", out _, out var status).Should().BeFalse();
            if (status?.Run is { } run)
            {
                runs.Add(run);
            }
        }

        Via1ReadSign sign = runs.Should().ContainSingle().Subject.Signs.Should().ContainSingle().Subject;
        sign.Options.Select(static option => option.Text).Should().Equal(["Um", "Três", "Dois"], "it looks less like three than like two");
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

    [Theory]
    [InlineData("ASL-US")]
    [InlineData("LIBRAS-BR")]
    public async Task Room_ShowsWhoSignedWhatWasReadInTheLanguageOfTheOther(string otherLocale)
    {
        using var registry = new Via1ClassifierRegistry();
        var room = new BilingualRoomCoordinator(
            registry,
            new CrossSignTranslationService(new InMemorySemanticPivotRepository()),
            new Via1SessionCoordinator(registry, librasSequence: _model));
        room.JoinRoom("balcao", "signer", "Ana", "LIBRAS-BR");
        room.JoinRoom("balcao", "clerk", "Bruno", otherLocale);

        List<string?> read = [];
        for (int i = 0; i < _fixture.Times.Length; i++)
        {
            RoomFrameDispatch? result = await room.ProcessHolisticFrameAsync("balcao", "signer", Payload(i, _fixture.Times[i]));
            result!.AvatarCommands.Should().BeEmpty("only the person who signed can say that the reading is right");
            if (result.Sentence is not null)
            {
                read.Add(result.Sentence.RefinedSentence);
            }
        }

        IEnumerable<string> expected = _fixture.Expected
            .Where(e => e.Confidence >= _model.Settings.MinConfidence)
            .Select(e => _model.Settings.Sentences.Single(s => s.Pt == e.Text))
            .Select(s => otherLocale == "ASL-US" ? s.En : s.Pt);
        read.Should().Equal(expected);
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, 0.95, true)]
    [InlineData(new[] { 1, 4, 2 }, 0.95, false)] // a sign the sentence does not have
    [InlineData(new[] { 1, 4 }, 0.8, false)] // its last sign was never seen
    public void Decoder_RefusesASentenceItsSignsContradict(int[] seen, double sure, bool trusted)
    {
        const int Classes = 6;
        var decoder = new LibrasSentenceDecoder([[1, 2], [1, 3]], 1, 3, weakestSign: 0.2, foreignSign: 0.9);
        float[] logProbs = Enumerable.Repeat((float)Math.Log(0.002), seen.Length * 3 * Classes).ToArray();
        for (int i = 0; i < seen.Length; i++)
        {
            logProbs[(((i * 3) + 0) * Classes) + seen[i]] = (float)Math.Log(sure);
            logProbs[(((i * 3) + 1) * Classes) + seen[i]] = (float)Math.Log(sure);
            logProbs[((i * 3) + 2) * Classes] = (float)Math.Log(sure);
        }

        IReadOnlyList<DecodedSentence> found = decoder.Decode(logProbs, Classes);

        found.Any(static s => s.Confidence >= 0.65).Should().Be(trusted);
    }

    /// <summary>The recording starts with the hand going up to where it makes "três" and ends with it coming down from there.</summary>
    private int[] Three => [.. Enumerable.Range(0, 6), .. Enumerable.Range(_fixture.Times.Length - 12, 12)];

    private IEnumerable<int> Resting(int frames) => Enumerable.Repeat(_fixture.Times.Length - 1, frames);

    private List<RecognizedSentence> Push(LibrasSentenceReader reader, IEnumerable<int> frames, ref long time)
    {
        List<RecognizedSentence> found = [];
        foreach (int frame in frames)
        {
            found.AddRange(reader.Push(Frame(frame), time += 67));
        }

        return found;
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
