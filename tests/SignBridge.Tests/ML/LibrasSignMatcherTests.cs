using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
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
    private readonly Answer _expected;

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
    public void Compare_GivesTheSameAnswerAsPython()
    {
        SeenSign seen = _matcher.Compare([_sign]).Should().ContainSingle().Subject;

        ShouldBeClose(seen.Similarity, _expected.Similarity);
        ShouldBeClose(seen.Direction, _expected.Direction);
        _matcher.Settings.Signs[Array.IndexOf(seen.Similarity, seen.Similarity.Max())].Gloss.Should().Be("DOIS");
    }

    [Fact]
    public void Compare_ReadsSeveralSignsAtOnce()
    {
        IReadOnlyList<SeenSign> together = _matcher.Compare([_sign[..12], _sign]);

        ShouldBeClose(together[0].Similarity, _matcher.Compare([_sign[..12]])[0].Similarity);
        ShouldBeClose(together[1].Similarity, _expected.Similarity);
        _matcher.Compare([]).Should().BeEmpty();
    }

    [Fact]
    public void Compare_ReadsALeftHandedPersonInAMirror()
    {
        ShouldBeClose(_matcher.Compare([[.. _sign.Select(Mirrored)]])[0].Similarity, _expected.Similarity);
    }

    [Fact]
    public void Direction_HasLengthOne() =>
        _matcher.Compare([_sign])[0].Direction.Sum(static v => v * v).Should().BeApproximately(1, 0.001f);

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
    public void Reader_MirrorsSignsMadeWithBothHandsOnceItKnowsThePersonIsLeftHanded()
    {
        float[] both = [.. _sign[_sign.Length / 2]];
        both[13] = both[7] + 0.2f; // the left wrist goes above its elbow
        both.AsSpan(99, 63).CopyTo(both.AsSpan(36));
        both[36] += 0.5f; // and that hand is not a copy of the other one
        LibrasSentenceReader reader = _sentences.CreateReader();
        long time = 0;

        SignFeatureLayout.RaisedHands(both).Should().Be((true, true));
        Sign(both).Should().Equal(both);
        Sign(Mirrored(_sign[_sign.Length / 2])); // with the left hand alone
        Sign(both).Should().Equal(Mirrored(both));

        Push(reader, both, 12, ref time);
        reader.Drop();
        Push(reader, Resting, 10, ref time);
        reader.TakeUnread().Should().BeNull("it was dropped");
        Sign(both).Should().Equal(Mirrored(both));

        float[] Sign(float[] frame)
        {
            Push(reader, frame, 12, ref time);
            Push(reader, Resting, 10, ref time);
            return reader.TakeUnread()![5];
        }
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
        var coordinator = new Via1SessionCoordinator(registry, librasSequence: _sentences, librasSigns: new LibrasSignReader(_matcher));
        List<Via1CameraRecognitionStatus> offers = [];
        foreach (HolisticFramePayload frame in OneSign())
        {
            coordinator.TryProcessFrame("c", frame, language, out _, out var status).Should().BeFalse();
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

    [Fact]
    public async Task Hub_LetsThePersonAnswer()
    {
        await using WebApplicationFactory<Program> host = new();
        await using WebApplicationFactory<Program> server = host.WithWebHostBuilder(
            builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(_sentences);
                services.AddSingleton(new LibrasSignReader(_matcher));
            }));
        await using HubConnection connection = new HubConnectionBuilder()
            .WithUrl(
                new Uri(server.Server.BaseAddress, "/hubs/sign"),
                options => options.HttpMessageHandlerFactory = _ => server.Server.CreateHandler())
            .AddMessagePackProtocol()
            .Build();
        TaskCompletionSource<Via1SignRun> read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = connection.On<Via1CameraRecognitionStatus>("CameraStatusUpdate", status =>
        {
            if (status.Run is not null)
            {
                read.TrySetResult(status.Run);
            }
        });
        await connection.StartAsync();
        foreach (HolisticFramePayload frame in OneSign())
        {
            await connection.InvokeAsync<UnifiedTranslationResult?>("StreamHolisticFrame", frame, "pt-BR");
        }

        Via1SignRun run = await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Via1ReadSign sign = run.Signs.Should().ContainSingle().Subject;
        sign.Options[0].Gloss.Should().Be("DOIS");

        Via1SignSuggestion[] found = await connection.InvokeAsync<Via1SignSuggestion[]>("FindSigns", "tres", "pt-BR");
        found.Should().Equal(new Via1SignSuggestion { Gloss = "TRÊS", Text = "Três" });

        run = await connection.InvokeAsync<Via1SignRun>("ChooseSign", sign.Id, "TRÊS", "pt-BR");
        run.Text.Should().Be("Três.");
        run.Signs[0].Automatic.Should().BeFalse();

        run = await connection.InvokeAsync<Via1SignRun>("RemoveSign", sign.Id, "pt-BR");
        run.Signs.Should().BeEmpty();

        await connection.InvokeAsync("ForgetSigns");
        (await connection.InvokeAsync<Via1SignRun?>("ChooseSign", sign.Id, "TRÊS", "pt-BR")).Should().BeNull();
    }

    private IEnumerable<HolisticFramePayload> OneSign() =>
        Enumerable.Repeat(Resting, 10).Concat(_sign).Concat(Enumerable.Repeat(Resting, 10))
            .Select(static (frame, i) => Payload(frame, i * 1000L / 15));

    private static void ShouldBeClose(float[] actual, float[] expected)
    {
        actual.Should().HaveSameCount(expected);
        for (int i = 0; i < expected.Length; i++)
        {
            actual[i].Should().BeApproximately(expected[i], 0.001f);
        }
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

    private static float[] Mirrored(float[] frame)
    {
        float[] other = new float[frame.Length];
        SignFeatureLayout.CopyMirrored(frame, other);
        return other;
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

    private sealed record Fixture(int[] Columns, float[][] Frames, Answer Expected);

    private sealed record Answer(float[] Similarity, float[] Direction);
}
