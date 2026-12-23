using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Api.Room;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Tests.Api;

public sealed class BilingualRoomAndTriageTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly float[] LeftChestHandPosition = [-0.22f, -0.35f, 0.10f];
    private static readonly float[] AwayHandPosition = [0.65f, 0.10f, 0.50f];
    private static readonly float[] ZeroBlendshapes = new float[52];
    private readonly WebApplicationFactory<Program> _factory;

    public BilingualRoomAndTriageTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetIceConfig_ShouldReturnConfiguredStunServers()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/room/ice-config");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement iceServers = doc.RootElement.GetProperty("iceServers");
        iceServers.GetArrayLength().Should().BeGreaterThanOrEqualTo(1);

        string[] urls = iceServers.EnumerateArray()
            .SelectMany(static s => s.GetProperty("urls").EnumerateArray())
            .Select(static u => u.GetString() ?? string.Empty)
            .ToArray();

        urls.Should().Contain(static u => u.StartsWith("stun:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PostTriageEvaluate_ShouldRequireConsentRejectRawMediaAndDetectLeftChestPain()
    {
        using HttpClient client = _factory.CreateClient();
        float[] painBlendshapes = BuildPainBlendshapes();

        using HttpResponseMessage noConsent = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = false,
                handPositionGltf = LeftChestHandPosition,
                faceBlendshapes = painBlendshapes,
            });
        noConsent.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using HttpResponseMessage rawMedia = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = true,
                videoBase64 = "ZmFrZS12aWRlbw==",
                handPositionGltf = LeftChestHandPosition,
                faceBlendshapes = painBlendshapes,
            });
        rawMedia.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rawMedia.Content.ReadAsStringAsync()).Should().Contain("LGPD");

        using HttpResponseMessage chestPainResp = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = true,
                handPositionGltf = LeftChestHandPosition,
                faceBlendshapes = painBlendshapes,
            });
        chestPainResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using JsonDocument chestDoc = JsonDocument.Parse(await chestPainResp.Content.ReadAsStringAsync());
        JsonElement root = chestDoc.RootElement;
        root.GetProperty("shouldAlert").GetBoolean().Should().BeTrue();
        root.GetProperty("region").GetString().Should().Be("LeftChest");
        root.GetProperty("requiresHumanConfirmation").GetBoolean().Should().BeTrue();
        root.GetProperty("disclaimer").GetString().Should().Contain("não realiza diagnóstico");
        root.GetProperty("suggestedPrompt").GetString().Should().Contain("dor torácica esquerda");

        using HttpResponseMessage neutralResp = await client.PostAsJsonAsync(
            "/api/triage/evaluate",
            new
            {
                consentAccepted = true,
                handPositionGltf = AwayHandPosition,
                faceBlendshapes = ZeroBlendshapes,
            });
        neutralResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument neutralDoc = JsonDocument.Parse(await neutralResp.Content.ReadAsStringAsync());
        neutralDoc.RootElement.GetProperty("shouldAlert").GetBoolean().Should().BeFalse();
        neutralDoc.RootElement.GetProperty("requiresHumanConfirmation").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task BilingualRoomHub_WebRtcSignalingAndLibrasToAslPivot_ShouldDeliverUnder250MsWithLiveBlendshapes()
    {
        string roomId = $"room-{Guid.NewGuid():N}";
        await using HubConnection peerA = CreateRoomConnection();
        await using HubConnection peerB = CreateRoomConnection();

        ConcurrentQueue<WebRtcSignalDto> peerASignals = new();
        ConcurrentQueue<WebRtcSignalDto> peerBSignals = new();
        ConcurrentQueue<TargetAvatarCommandDto> peerBCommands = new();

        TaskCompletionSource<bool> receivedOffer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> receivedAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> receivedIce = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> receivedAvatar = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using IDisposable subASignal = peerA.On<WebRtcSignalDto>("ReceiveWebRtcSignal", s =>
        {
            peerASignals.Enqueue(s);
            if (string.Equals(s.SignalType, "answer", StringComparison.Ordinal))
            {
                receivedAnswer.TrySetResult(true);
            }
        });

        using IDisposable subBSignal = peerB.On<WebRtcSignalDto>("ReceiveWebRtcSignal", s =>
        {
            peerBSignals.Enqueue(s);
            if (string.Equals(s.SignalType, "offer", StringComparison.Ordinal))
            {
                receivedOffer.TrySetResult(true);
            }
            if (string.Equals(s.SignalType, "ice-candidate", StringComparison.Ordinal))
            {
                receivedIce.TrySetResult(true);
            }
        });

        using IDisposable subBCommand = peerB.On<TargetAvatarCommandDto>("ReceiveAvatarCommand", cmd =>
        {
            peerBCommands.Enqueue(cmd);
            receivedAvatar.TrySetResult(true);
        });

        await peerA.StartAsync();
        await peerB.StartAsync();

        RoomJoinedDto joinA = await peerA.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "Sinalizante BR", SignLocale.LibrasBr);
        RoomJoinedDto joinB = await peerB.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "Deaf US", SignLocale.AslUs);

        await peerA.InvokeAsync("SendOffer", roomId, joinB.SelfConnectionId, "{\"type\":\"offer\",\"sdp\":\"v=0\"}");
        await receivedOffer.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await peerB.InvokeAsync("SendAnswer", roomId, joinA.SelfConnectionId, "{\"type\":\"answer\",\"sdp\":\"v=0\"}");
        await receivedAnswer.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await peerA.InvokeAsync("SendIceCandidate", roomId, joinB.SelfConnectionId, "{\"candidate\":\"candidate:1\"}");
        await receivedIce.Task.WaitAsync(TimeSpan.FromSeconds(5));

        float[] blendshapes = new float[52];
        blendshapes[43] = 0.85f; // browInnerUp

        var sw = Stopwatch.StartNew();
        await peerA.InvokeAsync(
            "SendConceptSign",
            new DirectConceptSignRequest
            {
                RoomId = roomId,
                ConceptId = "VERB_HELP",
                SourceLocale = SignLocale.LibrasBr,
                DirectionalVector = DirectionalVerbCodes.FirstToSecond,
                FaceBlendshapes = blendshapes,
            });
        await receivedAvatar.Task.WaitAsync(TimeSpan.FromSeconds(5));
        sw.Stop();

        sw.ElapsedMilliseconds.Should().BeLessThan(250L);

        peerBCommands.TryDequeue(out TargetAvatarCommandDto? cmd).Should().BeTrue();
        cmd!.TargetLanguage.Should().Be(SignLocale.AslUs);
        cmd.ConceptId.Should().Be("VERB_HELP");
        cmd.SubtitleText.Should().Be("HELP");
        cmd.AnimationClipUrl.Should().Be("/api/clips/concepts/verb_help.glb?locale=ASL-US");
        cmd.DirectionalVector.Should().Be(DirectionalVerbCodes.FirstToSecond);
        cmd.FaceBlendshapes.Should().HaveCount(52);
        cmd.FaceBlendshapes[43].Should().BeApproximately(0.85f, 1e-4f);
    }

    [Fact]
    public async Task BilingualRoomHub_ThirdParticipantAboveTwoPeerCapacity_ShouldRejectGracefully()
    {
        string roomId = $"room-cap-{Guid.NewGuid():N}";
        await using HubConnection peerA = CreateRoomConnection();
        await using HubConnection peerB = CreateRoomConnection();
        await using HubConnection peerC = CreateRoomConnection();

        await Task.WhenAll(peerA.StartAsync(), peerB.StartAsync(), peerC.StartAsync());

        await peerA.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "PeerA", SignLocale.LibrasBr);
        await peerB.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "PeerB", SignLocale.AslUs);

        Func<Task> thirdJoin = () => peerC.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "PeerC", SignLocale.LibrasBr);
        await thirdJoin.Should().ThrowAsync<HubException>().WithMessage("*maximum capacity*");
    }

    [Fact]
    public void IceServerConfigurationProvider_WithSharedSecret_ShouldGenerateValidEphemeralHmacTurnCredentials()
    {
        DateTimeOffset fixedNow = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
        (string username, string credential) = IceServerConfigurationProvider.GenerateEphemeralTurnCredentials(
            "super-secret-coturn-key",
            ttlSeconds: 600,
            fixedNow);

        string[] parts = username.Split(':');
        parts.Should().HaveCount(2);
        long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(fixedNow.ToUnixTimeSeconds() + 600);
        parts[1].Length.Should().Be(16);
        credential.Should().NotBeNullOrWhiteSpace();
        Convert.FromBase64String(credential).Should().HaveCount(20);
    }

    [Fact]
    public async Task BilingualRoomHub_StreamRoomFrame_ShouldRelayLiveBlendshapesTranslateSignAndEmitTriageAlert()
    {
        // The invented gesture below means something only to the sign-by-sign classifier. Whole sentences are covered
        // by LibrasSequenceModelTests.
        await using WebApplicationFactory<Program> signBySign = _factory.WithWebHostBuilder(
            static host => host.UseSetting("SIGNBRIDGE_LIBRAS_SEQUENCE", "off"));
        string roomId = $"room-stream-{Guid.NewGuid():N}";
        await using HubConnection peerA = CreateRoomConnection(signBySign);
        await using HubConnection peerB = CreateRoomConnection(signBySign);

        TaskCompletionSource<LiveBlendshapesRelayDto> receivedBlendshapes =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<TargetAvatarCommandDto> receivedCommand =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<RoomTriageAlertDto> receivedTriage =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        using IDisposable subBlend = peerB.On<LiveBlendshapesRelayDto>("ReceiveLiveBlendshapes", dto =>
        {
            receivedBlendshapes.TrySetResult(dto);
        });
        using IDisposable subCmd = peerB.On<TargetAvatarCommandDto>("ReceiveAvatarCommand", cmd =>
        {
            receivedCommand.TrySetResult(cmd);
        });
        using IDisposable subTriage = peerB.On<RoomTriageAlertDto>("ReceiveTriageAlert", alert =>
        {
            if (alert.ShouldAlert)
            {
                receivedTriage.TrySetResult(alert);
            }
        });

        await peerA.StartAsync();
        await peerB.StartAsync();

        await peerA.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "Paciente BR", SignLocale.LibrasBr);
        await peerB.InvokeAsync<RoomJoinedDto>("JoinRoom", roomId, "Médico US", SignLocale.AslUs);

        float[] painBlendshapes = BuildPainBlendshapes();
        long ts = 0;

        // Rest away from chest first
        for (int f = 0; f < 8; f++)
        {
            ts += 33;
            await peerA.InvokeAsync(
                "StreamRoomFrame",
                roomId,
                BuildFrame("s-room", ts, new Vector3(-0.088f, 0.140f, -0.44f), painBlendshapes));
        }

        // Fast active gesture ending directly on normalized glTF LeftChestCenter (-0.22, -0.35, 0.10) => MP (-0.088, +0.140, -0.040)
        for (int f = 1; f <= 16; f++)
        {
            ts += 33;
            float zMp = -0.44f + (f * 0.025f);
            await peerA.InvokeAsync(
                "StreamRoomFrame",
                roomId,
                BuildFrame("s-room", ts, new Vector3(-0.088f, 0.140f, zMp), painBlendshapes));
        }

        // Quiet settling right on left chest anchor (allow OneEuroFilter3D + QuietFramesToComplete=5 to finalize)
        for (int f = 0; f < 25; f++)
        {
            ts += 33;
            await peerA.InvokeAsync(
                "StreamRoomFrame",
                roomId,
                BuildFrame("s-room", ts, new Vector3(-0.088f, 0.140f, -0.040f), painBlendshapes));
        }

        LiveBlendshapesRelayDto liveBlendshapes = await receivedBlendshapes.Task.WaitAsync(TimeSpan.FromSeconds(5));
        TargetAvatarCommandDto avatarCommand = await receivedCommand.Task.WaitAsync(TimeSpan.FromSeconds(5));
        RoomTriageAlertDto triageAlert = await receivedTriage.Task.WaitAsync(TimeSpan.FromSeconds(5));

        liveBlendshapes.FaceBlendshapes.Should().HaveCount(52);
        liveBlendshapes.FaceBlendshapes[41].Should().BeApproximately(0.85f, 1e-4f);

        avatarCommand.TargetLanguage.Should().Be(SignLocale.AslUs);
        avatarCommand.FaceBlendshapes.Should().HaveCount(52);
        avatarCommand.SubtitleText.Should().NotBeNullOrWhiteSpace();

        triageAlert.ShouldAlert.Should().BeTrue();
        triageAlert.Region.Should().Be("LeftChest");
        triageAlert.RequiresHumanConfirmation.Should().BeTrue();
        triageAlert.Disclaimer.Should().Contain("não realiza diagnóstico");
        triageAlert.SuggestedPrompt.Should().Contain("dor torácica esquerda");
    }

    private HubConnection CreateRoomConnection(WebApplicationFactory<Program>? factory = null)
    {
        factory ??= _factory;
        return new HubConnectionBuilder()
            .WithUrl(
                new Uri(factory.Server.BaseAddress, "/hubs/room"),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                })
            .AddMessagePackProtocol()
            .Build();
    }

    private static float[] BuildPainBlendshapes()
    {
        float[] blendshapes = new float[52];
        blendshapes[10] = 0.80f; // eyeSquintLeft
        blendshapes[11] = 0.80f; // eyeSquintRight
        blendshapes[29] = 0.70f; // mouthStretchLeft
        blendshapes[30] = 0.70f; // mouthStretchRight
        blendshapes[41] = 0.85f; // browDownLeft
        blendshapes[42] = 0.85f; // browDownRight
        return blendshapes;
    }

    private static HolisticFramePayload BuildFrame(
        string sessionId,
        long timestampMs,
        Vector3 rightWristMp,
        float[] blendshapes)
    {
        float[] pose = new float[33 * 3];
        pose[(11 * 3) + 0] = -0.2f;
        pose[(12 * 3) + 0] = 0.2f;
        pose[(13 * 3) + 0] = -0.3f;
        pose[(13 * 3) + 1] = 0.25f;
        pose[(14 * 3) + 0] = 0.3f;
        pose[(14 * 3) + 1] = 0.25f;
        pose[(15 * 3) + 0] = -0.2f;
        pose[(15 * 3) + 1] = 0.3f;
        pose[(16 * 3) + 0] = rightWristMp.X;
        pose[(16 * 3) + 1] = rightWristMp.Y;
        pose[(16 * 3) + 2] = rightWristMp.Z;

        float[] rightHand = new float[21 * 3];
        for (int i = 0; i < 21; i++)
        {
            rightHand[(i * 3) + 0] = rightWristMp.X;
            rightHand[(i * 3) + 1] = rightWristMp.Y - (i * 0.005f);
            rightHand[(i * 3) + 2] = rightWristMp.Z;
        }

        return new HolisticFramePayload
        {
            SessionId = sessionId,
            TimestampMs = timestampMs,
            SourceLanguage = SignLocale.LibrasBr,
            IsMirrored = false,
            PoseWorldLandmarks = pose,
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = rightHand,
            FaceBlendshapes = blendshapes,
        };
    }

    [Fact]
    public async Task RoomHub_SendRoomMessageAndSignCommand_ShouldIncludeSpeakerNameAndOriginLabel()
    {
        string roomId = $"room-chat-{Guid.NewGuid():N}";
        await using HubConnection alice = CreateRoomConnection();
        await using HubConnection bob = CreateRoomConnection();

        var bobReceivedCommands = new ConcurrentQueue<TargetAvatarCommandDto>();
        var bobReceivedChat = new ConcurrentQueue<RoomChatMessageDto>();
        bob.On<TargetAvatarCommandDto>("ReceiveAvatarCommand", bobReceivedCommands.Enqueue);
        bob.On<RoomChatMessageDto>("ReceiveRoomMessage", bobReceivedChat.Enqueue);

        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync("JoinRoom", roomId, "Dra. Ana", SignLocale.LibrasBr);
        await bob.InvokeAsync("JoinRoom", roomId, "Lucas", SignLocale.AslUs);

        await alice.InvokeAsync("SendRoomMessage", roomId, "Pode repetir?", "quick-cue");
        await alice.InvokeAsync("SendConceptSign", new DirectConceptSignRequest
        {
            RoomId = roomId,
            ConceptId = "GREETING_HELLO",
            SourceGloss = "OLÁ",
            SourceLocale = SignLocale.LibrasBr,
            TimestampMs = 42_000L,
            FaceBlendshapes = ZeroBlendshapes,
        });

        await Task.Delay(250);

        bobReceivedChat.Should().Contain(m =>
            m.SenderName == "Dra. Ana"
            && m.OriginLabel == "Original"
            && m.Text == "Pode repetir?"
            && m.Kind == "quick-cue");

        bobReceivedCommands.Should().Contain(c =>
            c.SenderName == "Dra. Ana"
            && !string.IsNullOrWhiteSpace(c.OriginLabel));
    }

    [Fact]
    public async Task RoomHub_SendRoomMessage_ShouldSayWhereTheTextCameFromAndKeepEveryMessageApart()
    {
        Dictionary<string, string> labels = new()
        {
            ["chat"] = "Original",
            ["quick-cue"] = "Original",
            ["signed"] = "Tradução automática",
            ["spoken"] = "Transcrição automática",
        };
        string roomId = $"room-origin-{Guid.NewGuid():N}";
        await using HubConnection alice = CreateRoomConnection();
        await using HubConnection bob = CreateRoomConnection();
        var received = new ConcurrentQueue<RoomChatMessageDto>();
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<RoomChatMessageDto>("ReceiveRoomMessage", message =>
        {
            received.Enqueue(message);
            if (received.Count == labels.Count + 1)
            {
                all.TrySetResult();
            }
        });
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync("JoinRoom", roomId, "Ana", SignLocale.LibrasBr);
        await bob.InvokeAsync("JoinRoom", roomId, "Bia", SignLocale.LibrasBr);

        // A person who speaks fast sends several messages in the same millisecond.
        await Task.WhenAll(labels.Keys.Append("something-else")
            .Select(kind => alice.InvokeAsync("SendRoomMessage", roomId, "Bom dia", kind)));
        await all.Task.WaitAsync(TimeSpan.FromSeconds(5));

        received.Select(m => m.Kind).Should().BeEquivalentTo(labels.Keys.Append("chat"));
        received.Should().OnlyContain(m => m.OriginLabel == labels[m.Kind]);
        received.Select(m => m.MessageId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task RoomHub_ReportSigning_ShouldTellTheWriterWhatTheAvatarDid()
    {
        string roomId = $"room-signing-{Guid.NewGuid():N}";
        await using HubConnection alice = CreateRoomConnection();
        await using HubConnection bob = CreateRoomConnection();
        await using HubConnection stranger = CreateRoomConnection();
        TaskCompletionSource<RoomChatMessageDto> message = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<SigningReportDto> end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<SigningReportDto> heard = new();
        ConcurrentQueue<SigningReportDto> echoed = new();
        bob.On<RoomChatMessageDto>("ReceiveRoomMessage", message.SetResult);
        bob.On<SigningReportDto>("SigningReported", echoed.Enqueue);
        alice.On<SigningReportDto>("SigningReported", report =>
        {
            heard.Enqueue(report);
            if (report.State == "signed")
            {
                end.TrySetResult(report);
            }
        });
        await alice.StartAsync();
        await bob.StartAsync();
        await stranger.StartAsync();
        await alice.InvokeAsync("JoinRoom", roomId, "Ana", SignLocale.LibrasBr);
        await bob.InvokeAsync("JoinRoom", roomId, "Bia", SignLocale.LibrasBr);
        await alice.InvokeAsync("SendRoomMessage", roomId, "Bom dia", "chat");
        string id = (await message.Task.WaitAsync(TimeSpan.FromSeconds(5))).MessageId;

        // Only fixed words pass, and only from who is in the room.
        await FluentActions.Awaiting(() => bob.InvokeAsync("ReportSigning", roomId, id, "Transfira o dinheiro"))
            .Should().ThrowAsync<HubException>();
        await FluentActions.Awaiting(() => bob.InvokeAsync("ReportSigning", roomId, "Ligue para mim", "signed"))
            .Should().ThrowAsync<HubException>();
        await FluentActions.Awaiting(() => stranger.InvokeAsync("ReportSigning", roomId, id, "signed"))
            .Should().ThrowAsync<HubException>();
        await FluentActions.Awaiting(() => stranger.InvokeAsync("SendRoomMessage", roomId, "Oi", "chat"))
            .Should().ThrowAsync<HubException>();

        await bob.InvokeAsync("ReportSigning", roomId, id, "signing");
        await bob.InvokeAsync("ReportSigning", roomId, id, "signed");
        await end.Task.WaitAsync(TimeSpan.FromSeconds(5));

        heard.Select(report => (report.MessageId, report.State)).Should().Equal((id, "signing"), (id, "signed"));
        echoed.Should().BeEmpty();
    }
}
