using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Numerics;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SignBridge.Core.Contracts;
using SignBridge.Core.Geometry;

namespace SignBridge.Tests.Api;

public sealed class Via1EndpointsIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public Via1EndpointsIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostGlossToSentence_DirectionalHelp_ShouldReturnNaturalSentenceInPortugueseAndEnglish()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage ptResponse = await client.PostAsJsonAsync(
            "/api/translate/gloss-to-sentence",
            new
            {
                tokens = new[]
                {
                    new
                    {
                        conceptId = "VERB_HELP",
                        gloss = "AJUDAR",
                        directionalVector = "1S_TO_2S",
                        facialExpressionHint = "NEUTRAL",
                    },
                },
                sourceSignLocale = "LIBRAS-BR",
                targetLanguage = "pt-BR",
            });

        ptResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument ptDoc = JsonDocument.Parse(await ptResponse.Content.ReadAsStringAsync());
        ptDoc.RootElement.GetProperty("sentence").GetString().Should().Be("Eu te ajudo.");
        ptDoc.RootElement.GetProperty("targetLanguage").GetString().Should().Be("pt-BR");

        using HttpResponseMessage enResponse = await client.PostAsJsonAsync(
            "/api/translate/gloss-to-sentence",
            new
            {
                tokens = new[]
                {
                    new
                    {
                        conceptId = "VERB_HELP",
                        gloss = "AJUDAR",
                        directionalVector = "1S_TO_2S",
                        facialExpressionHint = "NEUTRAL",
                    },
                },
                sourceSignLocale = "LIBRAS-BR",
                targetLanguage = "en-US",
            });

        enResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument enDoc = JsonDocument.Parse(await enResponse.Content.ReadAsStringAsync());
        enDoc.RootElement.GetProperty("sentence").GetString().Should().Be("I help you.");
    }

    [Fact]
    public async Task PostGlossToSentence_WithEmptyTokens_ShouldReturnBadRequest()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/translate/gloss-to-sentence",
            new
            {
                tokens = Array.Empty<object>(),
                sourceSignLocale = "LIBRAS-BR",
                targetLanguage = "pt-BR",
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task StreamHolisticFrame_OverMessagePackHub_ShouldEmitProvisionalGlossThenAsyncRefinedSentence()
    {
        // Sign-by-sign path: still used for ASL, and for Libras when the sentence model is switched off.
        await using WebApplicationFactory<Program> factory = _factory.WithWebHostBuilder(
            static builder => builder.UseSetting("SIGNBRIDGE_LIBRAS_SEQUENCE", "off"));
        await using HubConnection connection = new HubConnectionBuilder()
            .WithUrl(
                new Uri(factory.Server.BaseAddress, "/hubs/sign"),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                })
            .AddMessagePackProtocol()
            .Build();

        ConcurrentQueue<UnifiedTranslationResult> updates = new();
        TaskCompletionSource<bool> receivedBothStages =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        using IDisposable subscription = connection.On<UnifiedTranslationResult>(
            "TranslationUpdate",
            update =>
            {
                updates.Enqueue(update);
                bool hasProvisional = updates.Any(static u => !u.IsFinal);
                bool hasFinal = updates.Any(static u => u.IsFinal);
                if (hasProvisional && hasFinal)
                {
                    receivedBothStages.TrySetResult(true);
                }
            });

        await connection.StartAsync();

        long timestampMs = 0;

        for (int f = 0; f < 8; f++)
        {
            timestampMs += 33;
            await connection.InvokeAsync<UnifiedTranslationResult?>(
                "StreamHolisticFrame",
                BuildSyntheticFrame("via1-e2e-session", timestampMs, new Vector3(0.2f, 0.3f, 0.0f)),
                "pt-BR");
        }

        for (int f = 0; f < 16; f++)
        {
            timestampMs += 33;
            float zMp = -0.05f * f;
            await connection.InvokeAsync<UnifiedTranslationResult?>(
                "StreamHolisticFrame",
                BuildSyntheticFrame("via1-e2e-session", timestampMs, new Vector3(0.2f, 0.0f, zMp)),
                "pt-BR");
        }

        for (int f = 0; f < 8; f++)
        {
            timestampMs += 33;
            await connection.InvokeAsync<UnifiedTranslationResult?>(
                "StreamHolisticFrame",
                BuildSyntheticFrame("via1-e2e-session", timestampMs, new Vector3(0.2f, 0.0f, -0.75f)),
                "pt-BR");
        }

        await receivedBothStages.Task.WaitAsync(TimeSpan.FromSeconds(5));

        UnifiedTranslationResult[] snapshot = updates.ToArray();
        snapshot.Should().Contain(static u =>
            !u.IsFinal
            && !string.IsNullOrWhiteSpace(u.ProvisionalGloss)
            && u.RefinedSentence == null
            && u.DirectionalVector == DirectionalVerbCodes.FirstToSecond);

        snapshot.Should().Contain(static u =>
            u.IsFinal
            && !string.IsNullOrWhiteSpace(u.ProvisionalGloss)
            && !string.IsNullOrWhiteSpace(u.RefinedSentence)
            && u.DirectionalVector == DirectionalVerbCodes.FirstToSecond);
    }

    [Fact]
    public void TryProcessFrame_WhenHandsMissingForThreeFrames_ShouldEmitHandsOutOfFrameStatus()
    {
        var registry = _factory.Services.GetRequiredService<SignBridge.Api.Via1.Via1ClassifierRegistry>();
        var coordinator = new SignBridge.Api.Via1.Via1SessionCoordinator(registry);

        float[] pose = new float[33 * 3];
        pose[(11 * 3) + 0] = -0.2f;
        pose[(12 * 3) + 0] = 0.2f;
        pose[(15 * 3) + 0] = -0.25f;
        pose[(16 * 3) + 0] = 0.25f;

        SignBridge.Api.Via1.Via1CameraRecognitionStatus? latestStatus = null;
        for (int i = 0; i < 4; i++)
        {
            var noHandFrame = new HolisticFramePayload
            {
                SessionId = "no-hands-test",
                TimestampMs = 1_000L + (i * 40L),
                SourceLanguage = "LIBRAS-BR",
                IsMirrored = false,
                PoseWorldLandmarks = pose,
                LeftHandWorldLandmarks = [],
                RightHandWorldLandmarks = [],
                FaceBlendshapes = new float[52],
            };

            coordinator.TryProcessFrame("conn-no-hands", noHandFrame, "pt-BR", out _, out var status);
            if (status is not null)
            {
                latestStatus = status;
            }
        }

        latestStatus.Should().NotBeNull();
        latestStatus!.State.Should().Be("HANDS_OUT_OF_FRAME");
        latestStatus.Message.Should().Contain("Mãos fora do quadro");
    }

    private static HolisticFramePayload BuildSyntheticFrame(
        string sessionId,
        long timestampMs,
        Vector3 rightWristMp)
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
            SourceLanguage = "LIBRAS-BR",
            IsMirrored = false,
            PoseWorldLandmarks = pose,
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = rightHand,
            FaceBlendshapes = new float[52],
        };
    }
}

