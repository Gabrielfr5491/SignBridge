using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class GlossToSentenceServiceTests
{
    [Fact]
    public async Task SynthesizeAsync_DirectionalHelp_FirstToSecond_ShouldGeneratePortugueseAndEnglishSentences()
    {
        var service = new DeterministicGlossToSentenceService(chatClient: null);

        GlossToSentenceResult ptResult = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_HELP", "AJUDAR", DirectionalVerbCodes.FirstToSecond, "NEUTRAL"),
            ],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "pt-BR"));

        GlossToSentenceResult enResult = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_HELP", "HELP", DirectionalVerbCodes.FirstToSecond, "NEUTRAL"),
            ],
            SourceSignLocale: SignLocale.AslUs,
            TargetLanguage: "en-US"));

        ptResult.Sentence.Should().Be("Eu te ajudo.");
        ptResult.Engine.Should().Be(GlossToSentenceEngine.RuleBasedFallback);
        ptResult.UsedFallback.Should().BeTrue();
        ptResult.CacheHit.Should().BeFalse();

        enResult.Sentence.Should().Be("I help you.");
        enResult.Engine.Should().Be(GlossToSentenceEngine.RuleBasedFallback);
        enResult.UsedFallback.Should().BeTrue();
    }

    [Fact]
    public async Task SynthesizeAsync_DirectionalHelp_SecondToFirst_ShouldFlipPronounsAndApplyQuestionMark()
    {
        var service = new DeterministicGlossToSentenceService(chatClient: null);

        GlossToSentenceResult ptStatement = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_HELP", "AJUDAR", DirectionalVerbCodes.SecondToFirst, "NEUTRAL"),
            ],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "pt-BR"));

        GlossToSentenceResult enStatement = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_HELP", "HELP", DirectionalVerbCodes.SecondToFirst, "NEUTRAL"),
            ],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "en-US"));

        GlossToSentenceResult ptQuestion = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_HELP", "AJUDAR", DirectionalVerbCodes.FirstToSecond, "QUESTION_RAISED_BROWS", FacialExpressionConfirmed: true),
            ],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "pt-BR"));

        ptStatement.Sentence.Should().Be("Você me ajuda.");
        enStatement.Sentence.Should().Be("You help me.");
        ptQuestion.Sentence.Should().Be("Eu te ajudo?");
    }

    [Fact]
    public async Task SynthesizeAsync_MedicalAndWantCompositions_ShouldSynthesizeFluentSentences()
    {
        var service = new DeterministicGlossToSentenceService(chatClient: null);

        GlossToSentenceResult ptPain = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("SYMPTOM_PAIN", "DOR", FacialExpressionHint: "PAIN_BROW_FURROW"),
                new GlossTokenInput("NOUN_HEAD", "CABECA"),
            ],
            TargetLanguage: "pt-BR"));

        GlossToSentenceResult enPain = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("SYMPTOM_PAIN", "PAIN", FacialExpressionHint: "PAIN_BROW_FURROW"),
                new GlossTokenInput("NOUN_HEAD", "HEAD"),
            ],
            TargetLanguage: "en-US"));

        GlossToSentenceResult ptWantWater = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_WANT", "QUERER"),
                new GlossTokenInput("NOUN_WATER", "AGUA"),
            ],
            TargetLanguage: "pt-BR"));

        GlossToSentenceResult enWantWater = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("VERB_WANT", "WANT"),
                new GlossTokenInput("NOUN_WATER", "WATER"),
            ],
            TargetLanguage: "en-US"));

        ptPain.Sentence.Should().Be("Estou com dor de cabeça.");
        enPain.Sentence.Should().Be("I have a headache.");
        ptWantWater.Sentence.Should().Be("Eu quero água.");
        enWantWater.Sentence.Should().Be("I want water.");
    }

    [Fact]
    public async Task SynthesizeAsync_WithStubChatClient_ShouldEnforceTemperatureSeedJsonSchemaAndCache()
    {
        string jsonPayload = JsonSerializer.Serialize(new
        {
            sentence = "Eu te ajudo.",
        });

        using var stubClient = new RecordingStubChatClient(
            _ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, jsonPayload))));
        var service = new DeterministicGlossToSentenceService(stubClient);

        var request = new GlossToSentenceRequest(
            Tokens: [new GlossTokenInput("VERB_HELP", "AJUDAR", DirectionalVerbCodes.FirstToSecond)],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "pt-BR");

        GlossToSentenceResult first = await service.SynthesizeAsync(request);
        GlossToSentenceResult second = await service.SynthesizeAsync(request);

        stubClient.CallCount.Should().Be(1);
        stubClient.LastOptions.Should().NotBeNull();
        stubClient.LastOptions!.Temperature.Should().BeApproximately(0.1f, 1e-6f);
        stubClient.LastOptions.Seed.Should().Be(42L);
        stubClient.LastOptions.ResponseFormat.Should().BeOfType<ChatResponseFormatJson>();
        ((ChatResponseFormatJson)stubClient.LastOptions.ResponseFormat!).Schema.Should().NotBeNull();

        first.Engine.Should().Be(GlossToSentenceEngine.OllamaLlm);
        first.UsedFallback.Should().BeFalse();
        first.CacheHit.Should().BeFalse();
        first.Sentence.Should().Be("Eu te ajudo.");

        second.Engine.Should().Be(GlossToSentenceEngine.OllamaLlm);
        second.CacheHit.Should().BeTrue();
        second.Sentence.Should().Be("Eu te ajudo.");
    }

    [Fact]
    public async Task SynthesizeAsync_WhenChatClientFailsTimesOutOrReturnsInvalidJson_ShouldFallbackGracefully()
    {
        using var failingClient = new RecordingStubChatClient(
            _ => throw new HttpRequestException("Ollama offline"));
        var failingService = new DeterministicGlossToSentenceService(failingClient);

        var helpRequest = new GlossToSentenceRequest(
            Tokens: [new GlossTokenInput("VERB_HELP", "AJUDAR", DirectionalVerbCodes.FirstToSecond)],
            TargetLanguage: "pt-BR");

        GlossToSentenceResult httpFallback = await failingService.SynthesizeAsync(helpRequest);
        httpFallback.Engine.Should().Be(GlossToSentenceEngine.RuleBasedFallback);
        httpFallback.UsedFallback.Should().BeTrue();
        httpFallback.Sentence.Should().Be("Eu te ajudo.");

        using var slowClient = new RecordingStubChatClient(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "{\"sentence\":\"\"}"));
        });
        var timeoutService = new DeterministicGlossToSentenceService(
            slowClient,
            new DeterministicTextToGlossOptions(LlmTimeoutMs: 50));

        GlossToSentenceResult timeoutFallback = await timeoutService.SynthesizeAsync(helpRequest);
        timeoutFallback.Engine.Should().Be(GlossToSentenceEngine.RuleBasedFallback);
        timeoutFallback.UsedFallback.Should().BeTrue();
        timeoutFallback.Sentence.Should().Be("Eu te ajudo.");

        using var invalidClient = new RecordingStubChatClient(
            _ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"))));
        var invalidService = new DeterministicGlossToSentenceService(invalidClient);

        GlossToSentenceResult invalidFallback = await invalidService.SynthesizeAsync(helpRequest);
        invalidFallback.Engine.Should().Be(GlossToSentenceEngine.RuleBasedFallback);
        invalidFallback.UsedFallback.Should().BeTrue();
        invalidFallback.Sentence.Should().Be("Eu te ajudo.");
    }

    [Fact]
    public async Task SynthesizeAsync_NegatedWantWater_ShouldProduceNegatedSentenceInPortugueseAndEnglish()
    {
        var service = new DeterministicGlossToSentenceService(chatClient: null);

        GlossToSentenceResult ptNegated = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("RESPONSE_NO", "NAO", DirectionalVerbCodes.None, "NEGATION"),
                new GlossTokenInput("VERB_WANT", "QUERER", DirectionalVerbCodes.None, "NEGATION"),
                new GlossTokenInput("NOUN_WATER", "AGUA", DirectionalVerbCodes.None, "NEGATION"),
            ],
            SourceSignLocale: SignLocale.LibrasBr,
            TargetLanguage: "pt-BR"));

        GlossToSentenceResult enNegated = await service.SynthesizeAsync(new GlossToSentenceRequest(
            Tokens:
            [
                new GlossTokenInput("RESPONSE_NO", "NO", DirectionalVerbCodes.None, "NEGATION"),
                new GlossTokenInput("VERB_WANT", "WANT", DirectionalVerbCodes.None, "NEGATION"),
                new GlossTokenInput("NOUN_WATER", "WATER", DirectionalVerbCodes.None, "NEGATION"),
            ],
            SourceSignLocale: SignLocale.AslUs,
            TargetLanguage: "en-US"));

        ptNegated.Sentence.Should().Be("Eu não quero água.");
        enNegated.Sentence.Should().Be("I do not want water.");
    }

    private sealed class RecordingStubChatClient(Func<CancellationToken, Task<ChatResponse>> handler) : IChatClient
    {
        public int CallCount { get; private set; }

        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastOptions = options;
            return handler(cancellationToken);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }
}

