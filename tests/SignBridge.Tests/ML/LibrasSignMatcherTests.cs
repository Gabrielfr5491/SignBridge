using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Api.Room;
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
        Push(reader, _sign, ref time);

        reader.TakeUnread().Should().BeNull("the hands are still up");
        Push(reader, Resting, 10, ref time);

        int raised = _sign.Count(static f => SignFeatureLayout.RaisedHands(f).Right);
        UnreadSigns unread = reader.TakeUnread()!;
        unread.Frames.Count.Should().BeInRange(raised - 1, _sign.Length + 1);
        unread.Ended.Should().BeTrue();
        reader.TakeUnread().Should().BeNull("it is given only once");
    }

    [Fact]
    public void Reader_SaysWhenEachFrameWasSeen()
    {
        LibrasSentenceReader reader = _sentences.CreateReader();
        long time = 5000;
        Push(reader, Resting, 10, ref time);
        long begin = time;
        Push(reader, _sign, ref time);
        long end = time;
        Push(reader, Resting, 10, ref time);

        UnreadSigns unread = reader.TakeUnread()!;
        unread.TimeOf(0).Should().BeCloseTo(begin, 100);
        unread.TimeOf(unread.Frames.Count - 1).Should().BeCloseTo(end, 200);
    }

    [Theory]
    [InlineData(0.4f, false)] // the camera lost the hand
    [InlineData(-0.08f, true)] // a sign made as low as "rua"
    public void Reader_DoesNotCutASignWhoseHandWasNotUpForAMoment(float height, bool seen)
    {
        LibrasSentenceReader reader = _sentences.CreateReader();
        long time = 0;
        Push(reader, _sign[..20], ref time);
        Push(reader, With(height, seen), 10, ref time);
        Push(reader, _sign[..20], ref time);
        reader.TakeUnread().Should().BeNull();

        Push(reader, With(height, seen), 16, ref time);
        reader.TakeUnread()!.Frames.Count.Should().BeInRange(49, 51);
    }

    [Fact]
    public void Reader_KnowsWhenHandsRestWhereTheCameraSeesThem()
    {
        float[] onTheTable = With(0.1f, seen: true);
        LibrasSentenceReader reader = _sentences.CreateReader();
        long time = 0;
        for (int i = 0; i < 2; i++)
        {
            Push(reader, onTheTable, 60, ref time);
            reader.TakeUnread();
            reader.TakeUnread().Should().BeNull("nobody is signing");
            Push(reader, _sign, ref time);
            reader.TakeUnread().Should().BeNull("it may go on");
            Push(reader, onTheTable, 24, ref time);
            reader.TakeUnread()!.Ended.Should().BeTrue();
            Push(reader, onTheTable, 60, ref time);
            reader.TakeUnread().Should().BeNull("nobody is signing");
        }
    }

    [Fact]
    public void Reader_DoesNotWaitForAPersonWhoGoesOn()
    {
        int window = _sentences.Settings.Window;
        LibrasSentenceReader reader = _sentences.CreateReader();
        long time = 0;
        int signed = 0;
        for (; signed < window; signed += _sign.Length)
        {
            reader.TakeUnread().Should().BeNull();
            Push(reader, _sign, ref time);
        }

        UnreadSigns part = reader.TakeUnread()!;
        part.Ended.Should().BeFalse();
        part.Frames.Should().HaveCount(window);
        reader.Used(window - 5);
        Push(reader, Resting, 10, ref time);

        UnreadSigns rest = reader.TakeUnread()!;
        rest.Ended.Should().BeTrue();
        rest.Frames.Count.Should().BeInRange(signed - window + 4, signed - window + 6);
        rest.Frames[0].Should().Equal(part.Frames[window - 5]);
        rest.TimeOf(0).Should().Be(part.TimeOf(window - 5));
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
            return reader.TakeUnread()!.Frames[5];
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

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Coordinator_KeepsReadingAfterAMessageUnlessAHandTouchedTheScreen(bool touched, int signs)
    {
        using var registry = new Via1ClassifierRegistry();
        var coordinator = new Via1SessionCoordinator(registry, librasSequence: _sentences, librasSigns: new LibrasSignReader(_matcher));
        List<Via1SignRun> runs = [];
        foreach ((int i, HolisticFramePayload frame) in OneSign().Index())
        {
            if (i == 10 + (_sign.Length / 2))
            {
                coordinator.EndMessage("c", touched);
            }

            coordinator.TryProcessFrame("c", frame, "pt-BR", out _, out var status);
            if (status?.Run is not null)
            {
                runs.Add(status.Run);
            }
        }

        runs.Sum(run => run.Signs.Count).Should().Be(signs);
    }

    [Fact]
    public async Task Hub_LetsThePersonAnswer()
    {
        await using WebApplicationFactory<Program> host = new();
        await using WebApplicationFactory<Program> server = WithTinyModels(host);
        await using HubConnection connection = Connect(server, "/hubs/sign");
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
        sign.From.Should().BeCloseTo(10 * 1000 / 15, 100, "the hands were down in the first ten frames");
        sign.To.Should().BeCloseTo((10 + _sign.Length) * 1000 / 15, 200);

        Via1SignSuggestion[] found = await connection.InvokeAsync<Via1SignSuggestion[]>("FindSigns", "tres", "pt-BR");
        found.Should().Equal(new Via1SignSuggestion { Gloss = "TRÊS", Text = "Três" });

        run = await connection.InvokeAsync<Via1SignRun>("ChooseSign", sign.Id, "TRÊS", "pt-BR");
        run.Text.Should().Be("Três.");
        run.Signs[0].Automatic.Should().BeFalse();

        run = await connection.InvokeAsync<Via1SignRun>("ChooseWord", sign.Id, "Ana", "pt-BR");
        run.Text.Should().Be("Ana.");
        run.Signs[0].Chosen.Should().Be(new Via1SignSuggestion { Gloss = "A-N-A", Text = "Ana", Spelled = true });

        run = await connection.InvokeAsync<Via1SignRun>("RemoveSign", sign.Id, "pt-BR");
        run.Signs.Should().BeEmpty();

        await connection.InvokeAsync("ForgetSigns");
        (await connection.InvokeAsync<Via1SignRun?>("ChooseSign", sign.Id, "TRÊS", "pt-BR")).Should().BeNull();
    }

    [Fact]
    public async Task Room_AsksWhoSignedAndTheOtherPersonGetsTheAnswer()
    {
        await using WebApplicationFactory<Program> host = new();
        await using WebApplicationFactory<Program> server = WithTinyModels(host);
        await using HubConnection ana = Connect(server, "/hubs/room");
        await using HubConnection bruno = Connect(server, "/hubs/room");
        Channel<Via1SignRun> read = Channel.CreateUnbounded<Via1SignRun>();
        TaskCompletionSource<RoomChatMessageDto> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource late = new(TimeSpan.FromSeconds(10));
        ConcurrentQueue<string> tooEarly = [];
        ana.On<Via1CameraRecognitionStatus>("CameraStatusUpdate", status =>
        {
            if (status.Run is not null)
            {
                read.Writer.TryWrite(status.Run);
            }
        });
        bruno.On<RoomChatMessageDto>("ReceiveRoomMessage", message => received.TrySetResult(message));
        bruno.On<Via1CameraRecognitionStatus>("CameraStatusUpdate", status => tooEarly.Enqueue(status.State));
        bruno.On<TargetAvatarCommandDto>("ReceiveAvatarCommand", command => tooEarly.Enqueue(command.SubtitleText));
        await ana.StartAsync();
        await bruno.StartAsync();
        await ana.InvokeAsync("JoinRoom", "balcao", "Ana", "LIBRAS-BR");
        await bruno.InvokeAsync("JoinRoom", "balcao", "Bruno", "LIBRAS-BR");

        foreach (HolisticFramePayload frame in OneSign())
        {
            await ana.InvokeAsync("StreamRoomFrame", "balcao", frame);
        }

        Via1ReadSign sign = (await read.Reader.ReadAsync(late.Token)).Signs.Should().ContainSingle().Subject;
        Via1SignSuggestion[] found = await ana.InvokeAsync<Via1SignSuggestion[]>("FindSigns", "tres", "pt-BR");
        Via1SignRun run = await ana.InvokeAsync<Via1SignRun>("ChooseSign", sign.Id, found[0].Gloss, "pt-BR");
        tooEarly.Should().BeEmpty("nobody said yet that the reading is right");
        await ana.InvokeAsync("EndMessage", true);
        await ana.InvokeAsync("SendRoomMessage", "balcao", run.Text, "signed");

        RoomChatMessageDto message = await received.Task.WaitAsync(late.Token);
        (message.SenderName, message.Text, message.Kind, message.OriginLabel)
            .Should().Be(("Ana", "Três.", "signed", "Tradução automática"));
        tooEarly.Should().BeEmpty();

        foreach (HolisticFramePayload frame in OneSign(startMs: 5000))
        {
            await ana.InvokeAsync("StreamRoomFrame", "balcao", frame);
        }

        (await read.Reader.ReadAsync(late.Token)).Signs.Should().ContainSingle("the first message was sent")
            .Which.Id.Should().NotBe(sign.Id);
    }

    private WebApplicationFactory<Program> WithTinyModels(WebApplicationFactory<Program> host) => host.WithWebHostBuilder(
        builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_sentences);
            services.AddSingleton(new LibrasSignReader(_matcher));
        }));

    private static HubConnection Connect(WebApplicationFactory<Program> server, string hub) => new HubConnectionBuilder()
        .WithUrl(
            new Uri(server.Server.BaseAddress, hub),
            options => options.HttpMessageHandlerFactory = _ => server.Server.CreateHandler())
        .AddMessagePackProtocol()
        .Build();

    private IEnumerable<HolisticFramePayload> OneSign(long startMs = 0) =>
        Enumerable.Repeat(Resting, 10).Concat(_sign).Concat(Enumerable.Repeat(Resting, 10))
            .Select((frame, i) => Payload(frame, startMs + (i * 1000L / 15)));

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
            frame[13] = frame[16] = -1.2f; // both wrists below the elbows
            return frame;
        }
    }

    /// <summary>The right hand at this height above the elbow, with or without the camera seeing it.</summary>
    private float[] With(float height, bool seen)
    {
        float[] frame = Resting;
        frame[16] = frame[10] + height;
        if (seen)
        {
            _sign[0].AsSpan(99, 63).CopyTo(frame.AsSpan(99));
        }

        return frame;
    }

    private static void Push(LibrasSentenceReader reader, float[] frame, int count, ref long time) =>
        Push(reader, Enumerable.Repeat(frame, count), ref time);

    private static void Push(LibrasSentenceReader reader, IEnumerable<float[]> frames, ref long time)
    {
        foreach (float[] frame in frames)
        {
            reader.Push(frame, time);
            time += 67;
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
