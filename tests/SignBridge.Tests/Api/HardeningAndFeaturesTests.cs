using System.Net;
using System.Net.Http.Json;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using SignBridge.Api.Training;
using SignBridge.Api.Via1;
using SignBridge.Core.Contracts;
using SignBridge.Core.Pivot;
using SignBridge.ML;
using SignBridge.Nlp;

namespace SignBridge.Tests.Api;

public sealed class HardeningAndFeaturesTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HardeningAndFeaturesTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task HealthAndReadyzEndpoints_ShouldReportDatabaseOnnxClipsAndTrainingStatus()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage healthResp = await client.GetAsync("/health");
        healthResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using JsonDocument healthDoc = JsonDocument.Parse(await healthResp.Content.ReadAsStringAsync());
        JsonElement root = healthDoc.RootElement;

        root.GetProperty("status").GetString().Should().Be("ok");
        root.GetProperty("database").GetProperty("healthy").GetBoolean().Should().BeTrue();
        root.GetProperty("onnx").TryGetProperty("librasLoaded", out _).Should().BeTrue();
        root.GetProperty("onnx").TryGetProperty("aslLoaded", out _).Should().BeTrue();
        root.GetProperty("onnx").TryGetProperty("usingFallback", out _).Should().BeTrue();
        foreach (string model in (string[])["librasSequence", "librasSigns", "librasLetters", "librasTranslation"])
        {
            root.GetProperty("onnx").GetProperty(model).GetString().Should().MatchRegex(@"^\d{4}\.\d+\.\d+$", "it says which {0} is in use", model);
        }

        root.GetProperty("clips").GetProperty("concepts").GetInt32().Should().Be(40);
        root.GetProperty("clips").GetProperty("letters").GetInt32().Should().Be(26);
        root.GetProperty("clips").GetProperty("librasSigns").GetInt32().Should().BeGreaterThan(10_000);
        root.GetProperty("clips").GetProperty("locales").GetInt32().Should().BeGreaterThanOrEqualTo(2);

        using HttpResponseMessage readyResp = await client.GetAsync("/readyz");
        readyResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public void HolisticFrameValidator_ShouldRejectOversizedAndNonFiniteFrames()
    {
        var valid = new HolisticFramePayload
        {
            SessionId = "s-valid",
            TimestampMs = 100L,
            SourceLanguage = SignLocale.LibrasBr,
            PoseWorldLandmarks = new float[33 * 3],
            LeftHandWorldLandmarks = new float[21 * 3],
            RightHandWorldLandmarks = [],
            FaceBlendshapes = new float[52],
        };
        HolisticFrameValidator.TryValidate(valid, out _).Should().BeTrue();

        var oversizedPose = valid with { PoseWorldLandmarks = new float[200] };
        HolisticFrameValidator.TryValidate(oversizedPose, out string? poseErr).Should().BeFalse();
        poseErr.Should().Contain("PoseWorldLandmarks");

        var nanHand = valid with { LeftHandWorldLandmarks = [float.NaN, 0f, 0f] };
        HolisticFrameValidator.TryValidate(nanHand, out string? nanErr).Should().BeFalse();
        nanErr.Should().Contain("LeftHandWorldLandmarks");

        var oversizedBlendshapes = valid with { FaceBlendshapes = new float[128] };
        HolisticFrameValidator.TryValidate(oversizedBlendshapes, out string? bsErr).Should().BeFalse();
        bsErr.Should().Contain("FaceBlendshapes");
    }

    [Fact]
    public void Via1SessionCoordinator_ShouldDiscardLowConfidenceSegmentsAndBufferMultiTokenSentences()
    {
        var sequence = new[]
        {
            new SignClassificationResult(6, "PRONOUN_I", 0.91f, 5L),
            new SignClassificationResult(8, "VERB_WANT", 0.89f, 5L),
            new SignClassificationResult(9, "NOUN_WATER", 0.92f, 5L),
            new SignClassificationResult(0, "GREETING_HELLO", 0.18f, 5L), // below 0.55 threshold
        };
        using var stubClassifier = new SequenceStubClassifier(sequence);
        using var registry = new Via1ClassifierRegistry(stubClassifier, stubClassifier);
        var coordinator = new Via1SessionCoordinator(
            registry,
            new Via1SessionOptions(
                MinConfidenceThreshold: 0.55f,
                LowConfidenceWarningThreshold: 0.70f,
                SentenceWindowSilenceMs: 1800L,
                MaxTokensPerSentence: 6));

        long ts = 0;

        // Gesture 1: PRONOUN_I
        Via1SegmentDispatch? d1 = FeedSingleSignGesture(coordinator, "conn-buf", ref ts);
        d1.Should().NotBeNull();
        d1!.Provisional.ProvisionalGloss.Should().Be("EU");
        d1.Provisional.TokenCount.Should().Be(1);

        // Gesture 2 within 1.8s silence window: VERB_WANT
        ts += 400;
        Via1SegmentDispatch? d2 = FeedSingleSignGesture(coordinator, "conn-buf", ref ts);
        d2.Should().NotBeNull();
        d2!.Provisional.ProvisionalGloss.Should().Be("EU QUERER");
        d2.Provisional.TokenCount.Should().Be(2);

        // Gesture 3 within 1.8s silence window: NOUN_WATER -> synthesized together cleanly
        ts += 400;
        Via1SegmentDispatch? d3 = FeedSingleSignGesture(coordinator, "conn-buf", ref ts);
        d3.Should().NotBeNull();
        d3!.Provisional.ProvisionalGloss.Should().Be("EU QUERER AGUA");
        d3.Provisional.TokenCount.Should().Be(3);

        GlossToSentenceResult sentence = RuleBasedGlossToSentenceSynthesizer.Synthesize(d3.RefinementRequest);
        sentence.Sentence.Should().Be("Eu quero água.");

        // Gesture 4 has confidence 0.18 < 0.55 -> must be discarded completely
        ts += 400;
        Via1SegmentDispatch? discarded = FeedSingleSignGesture(coordinator, "conn-buf", ref ts);
        discarded.Should().BeNull();
    }

    [Fact]
    public async Task TrainingStudioService_ShouldReloadPersistedSamplesOnRestartAndEnforceTokenOwnershipAndMaxFrames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"sb-studio-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string? priorDir = Environment.GetEnvironmentVariable(TrainingStudioService.StorageDirEnvVar);

        try
        {
            Environment.SetEnvironmentVariable(TrainingStudioService.StorageDirEnvVar, tempDir);
            var env = new StubWebHostEnvironment(tempDir);
            var studio1 = new TrainingStudioService(env);

            // MaxFramesPerSample (> 300) must fail
            await FluentActions.Awaiting(() => studio1.SaveDualPurposeSampleAsync(new TrainingSampleUploadRequest
            {
                ParticipantId = "p-owner-1",
                ConceptId = "VERB_HELP",
                Locale = SignLocale.LibrasBr,
                ConsentAccepted = true,
                ConsentVersion = "lgpd-v1",
                Frames = BuildSyntheticStudioFrames(301),
            })).Should().ThrowAsync<ArgumentException>().WithMessage("*300*");

            // Valid save with owner token bound
            const string ownerToken = "token-secreto-participante-01";
            studio1.AuthorizeParticipantOperation("p-owner-1", ownerToken, apiKey: null, bindOwnerIfPresent: true)
                .Should().Be(ParticipantAccessStatus.Allowed);

            TrainingSampleResponse saved = await studio1.SaveDualPurposeSampleAsync(new TrainingSampleUploadRequest
            {
                ParticipantId = "p-owner-1",
                ConceptId = "VERB_HELP",
                Locale = SignLocale.LibrasBr,
                ConsentAccepted = true,
                ConsentVersion = "lgpd-v1",
                Frames = BuildSyntheticStudioFrames(10),
            });

            // Simulate container restart with a fresh TrainingStudioService instance
            var studioAfterRestart = new TrainingStudioService(env);
            studioAfterRestart.CachedSampleCount.Should().Be(1);
            studioAfterRestart.ListSamples("p-owner-1").Should().ContainSingle(s => s.SampleId == saved.SampleId);

            (byte[]? glbBytes, string? etag) = await studioAfterRestart.TryGetClipBytesAsync(saved.SampleId);
            glbBytes.Should().NotBeNull();
            etag.Should().NotBeNullOrWhiteSpace();

            // Ownership enforcement: wrong/missing token must receive Forbidden
            studioAfterRestart.AuthorizeParticipantOperation("p-owner-1", "wrong-token-12345678", apiKey: null, bindOwnerIfPresent: false)
                .Should().Be(ParticipantAccessStatus.Forbidden);
            studioAfterRestart.AuthorizeParticipantOperation("p-owner-1", ownerToken, apiKey: null, bindOwnerIfPresent: false)
                .Should().Be(ParticipantAccessStatus.Allowed);
        }
        finally
        {
            Environment.SetEnvironmentVariable(TrainingStudioService.StorageDirEnvVar, priorDir);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task RateLimiter_WhenNlpThresholdExceeded_ShouldReturn429WithRetryAfterHeader()
    {
        using WebApplicationFactory<Program> limitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimit:NlpPerMin", "2");
        });
        using HttpClient client = limitedFactory.CreateClient();

        for (int i = 0; i < 2; i++)
        {
            using HttpResponseMessage okResp = await client.PostAsJsonAsync(
                "/api/translate/text-to-sign",
                new { text = "olá", sourceLanguage = "pt-BR", targetSignLocale = "LIBRAS-BR" });
            okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using HttpResponseMessage limitedResp = await client.PostAsJsonAsync(
            "/api/translate/text-to-sign",
            new { text = "olá", sourceLanguage = "pt-BR", targetSignLocale = "LIBRAS-BR" });

        limitedResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limitedResp.Headers.TryGetValues("Retry-After", out IEnumerable<string>? retryAfterValues).Should().BeTrue();
        retryAfterValues!.Should().NotBeEmpty();
    }

    [Fact]
    public async Task BoundedPhraseCache_ShouldEvictOldestEntriesAtMaxCacheEntriesAndUseUnifiedDefaultModel()
    {
        OllamaChatClientFactory.DefaultModelId.Should().Be("qwen2.5:7b-instruct");

        string jsonPayload = JsonSerializer.Serialize(new
        {
            items = new[]
            {
                new
                {
                    conceptId = "GREETING_HELLO",
                    isFingerspelling = false,
                    fingerspellingWord = (string?)null,
                    directionalVector = "NONE",
                    facialExpressionHint = "POLITE_SMILE",
                },
            },
        });

        using var stubClient = new CountingStubChatClient(jsonPayload);
        var service = new DeterministicTextToGlossService(
            stubClient,
            new DeterministicTextToGlossOptions(MaxCacheEntries: 2));

        await service.SynthesizeAsync(new TextToGlossRequest("phrase one", "en-US", SignLocale.AslUs));
        await service.SynthesizeAsync(new TextToGlossRequest("phrase two", "en-US", SignLocale.AslUs));
        // Cache size = 2. Next distinct phrase evicts "phrase one".
        await service.SynthesizeAsync(new TextToGlossRequest("phrase three", "en-US", SignLocale.AslUs));
        stubClient.CallCount.Should().Be(3);

        // "phrase three" is still cached
        TextToGlossResult hit = await service.SynthesizeAsync(new TextToGlossRequest("phrase three", "en-US", SignLocale.AslUs));
        hit.CacheHit.Should().BeTrue();
        stubClient.CallCount.Should().Be(3);

        // "phrase one" was evicted -> triggers fresh call
        TextToGlossResult evicted = await service.SynthesizeAsync(new TextToGlossRequest("phrase one", "en-US", SignLocale.AslUs));
        evicted.CacheHit.Should().BeFalse();
        stubClient.CallCount.Should().Be(4);
    }

    [Fact]
    public async Task SignHub_Ping_ShouldReturnValidServerTimestamp()
    {
        await using HubConnection connection = new HubConnectionBuilder()
            .WithUrl(
                new Uri(_factory.Server.BaseAddress, "/hubs/sign"),
                options =>
                {
                    options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                })
            .AddMessagePackProtocol()
            .Build();

        await connection.StartAsync();
        long serverTs = await connection.InvokeAsync<long>("Ping", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        serverTs.Should().BeGreaterThan(0L);
    }

    private static Via1SegmentDispatch? FeedSingleSignGesture(
        Via1SessionCoordinator coordinator,
        string connectionId,
        ref long timestampMs)
    {
        Via1SegmentDispatch? latest = null;
        for (int f = 0; f < 8; f++)
        {
            timestampMs += 33;
            coordinator.TryProcessFrame(connectionId, BuildPoseFrame(timestampMs, new Vector3(0.2f, 0.3f, 0.0f)), "pt-BR", out _);
        }

        for (int f = 0; f < 16; f++)
        {
            timestampMs += 33;
            float zMp = -0.05f * f;
            if (coordinator.TryProcessFrame(connectionId, BuildPoseFrame(timestampMs, new Vector3(0.2f, 0.0f, zMp)), "pt-BR", out Via1SegmentDispatch? d))
            {
                latest = d;
            }
        }

        for (int f = 0; f < 15; f++)
        {
            timestampMs += 33;
            if (coordinator.TryProcessFrame(connectionId, BuildPoseFrame(timestampMs, new Vector3(0.2f, 0.0f, -0.75f)), "pt-BR", out Via1SegmentDispatch? d))
            {
                latest = d;
            }
        }

        return latest;
    }

    private static HolisticFramePayload BuildPoseFrame(long timestampMs, Vector3 rightWristMp)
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
            SessionId = "s-test",
            TimestampMs = timestampMs,
            SourceLanguage = SignLocale.LibrasBr,
            IsMirrored = false,
            PoseWorldLandmarks = pose,
            LeftHandWorldLandmarks = [],
            RightHandWorldLandmarks = rightHand,
            FaceBlendshapes = new float[52],
        };
    }

    private static TrainingFrameInputDto[] BuildSyntheticStudioFrames(int count)
    {
        var frames = new TrainingFrameInputDto[count];
        for (int i = 0; i < count; i++)
        {
            float[] pose = new float[33 * 3];
            pose[(11 * 3) + 0] = -0.2f;
            pose[(12 * 3) + 0] = 0.2f;
            pose[(16 * 3) + 0] = 0.2f;
            pose[(16 * 3) + 1] = 0.1f;
            pose[(16 * 3) + 2] = -0.2f;
            frames[i] = new TrainingFrameInputDto(1000L + (i * 33L), pose);
        }

        return frames;
    }

    private sealed class SequenceStubClassifier(IReadOnlyList<SignClassificationResult> results) : ISignClassifier
    {
        private int _index;

        public bool IsUsingZeroAllocationBinding => false;

        public SignClassificationResult Classify(ReadOnlySpan<float> normalizedSequence4860)
        {
            int idx = Math.Min(_index++, results.Count - 1);
            return results[idx];
        }

        public SignClassificationResult ClassifyRawFrames(ReadOnlySpan<float> rawNormalizedFrames, int frameCount)
        {
            return Classify(rawNormalizedFrames);
        }

        public void Dispose()
        {
        }
    }

    private sealed class CountingStubChatClient(string jsonResponse) : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, jsonResponse)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class StubWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "SignBridge.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
