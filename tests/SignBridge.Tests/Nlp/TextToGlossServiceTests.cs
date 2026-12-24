using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class TextToGlossServiceTests
{
    [Fact]
    public async Task SynthesizeAsync_QuestionWordWithoutSign_ShouldNotReportCompleteCoverage()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);
        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("Where is my home?", "en-US", SignLocale.AslUs));

        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Partial);
        result.UntranslatedSpans.Should().Contain("Where");
        result.Items.Should().Contain(static item => item.TokenKind == TokenCoverageKinds.UncoveredText
            && item.PreservedSurfaceText == "Where");
    }

    [Theory]
    [InlineData("Olá, onde fica o banheiro?", "ONDE")]
    [InlineData("Quando você trabalha?", "QUANDO")]
    public async Task SynthesizeAsync_LibrasQuestionWord_ShouldBeSigned(string text, string sign)
    {
        var service = new DeterministicTextToGlossService(chatClient: null);
        TextToGlossResult result = await service.SynthesizeAsync(new TextToGlossRequest(text, "pt-BR", SignLocale.LibrasBr));

        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Covered);
        result.Items.Should().ContainSingle(item => item.SignName == sign)
            .Which.FacialExpressionHint.Should().Be("QUESTION_FURROWED_BROWS");
    }

    [Theory]
    [InlineData("Você tem febre?", "QUESTION_RAISED_BROWS")]
    [InlineData("Quando você chegar, eu aviso", "NEUTRAL")]
    [InlineData("Qual seu nome", "QUESTION_FURROWED_BROWS")]
    public async Task SynthesizeAsync_LibrasFace_ShouldTellTheKindsOfQuestionApart(string text, string face)
    {
        var service = new DeterministicTextToGlossService(chatClient: null);
        TextToGlossResult result = await service.SynthesizeAsync(new TextToGlossRequest(text, "pt-BR", SignLocale.LibrasBr));

        result.Items.Should().NotBeEmpty().And.OnlyContain(item => item.FacialExpressionHint == face);
    }

    [Theory]
    [InlineData("Where is my home?", "en-US", SignLocale.AslUs)]
    [InlineData("Olá, onde fica o banheiro?", "pt-BR", SignLocale.LibrasBr)]
    public async Task SynthesizeAsync_QuestionWord_ShouldNotBeErasedByLlm(string text, string source, string locale)
    {
        using var stub = new RecordingStubChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"))));
        var service = new DeterministicTextToGlossService(stub);
        TextToGlossResult result = await service.SynthesizeAsync(new TextToGlossRequest(text, source, locale));

        result.Items.Should().Contain(static item => item.SignName == "ONDE" || item.PreservedSurfaceText == "Where");
        stub.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task SynthesizeAsync_PortugueseQueroAgua_ShouldProduceWantAndWaterConcepts()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("quero água", "pt-BR", SignLocale.LibrasBr));

        result.UsedFallback.Should().BeTrue();
        result.Engine.Should().Be(TextToGlossEngine.RuleBasedFallback);
        result.CacheHit.Should().BeFalse();
        result.Items.Select(static i => i.ConceptId).Should().Equal("VERB_WANT", "NOUN_WATER");
        result.Items.Select(static i => i.Gloss).Should().Equal("QUERER", "AGUA");
        result.Items.Should().OnlyContain(static i => !i.IsFingerspelling);
    }

    [Fact]
    public async Task SynthesizeAsync_EnglishIWantWater_ShouldProduceAslGlossSequence()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("I want water", "en-US", SignLocale.AslUs));

        result.Items.Select(static i => i.ConceptId).Should().Equal("PRONOUN_I", "VERB_WANT", "NOUN_WATER");
        result.Items.Select(static i => i.Gloss).Should().Equal("ME", "WANT", "WATER");
    }

    [Fact]
    public async Task SynthesizeAsync_WithOutOfVocabularyProperNoun_ShouldEmitFingerspellingItem()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("quero água Gabriel", "pt-BR", SignLocale.LibrasBr));

        result.Items.Should().HaveCount(3);
        result.Items[0].ConceptId.Should().Be("VERB_WANT");
        result.Items[1].ConceptId.Should().Be("NOUN_WATER");
        result.Items[2].ConceptId.Should().Be(CrossSignTranslationService.FingerspellingConceptId);
        result.Items[2].IsFingerspelling.Should().BeTrue();
        result.Items[2].FingerspellingWord.Should().Be("GABRIEL");
        result.Items[2].Gloss.Should().Be("GABRIEL");
    }

    [Fact]
    public async Task SynthesizeAsync_DirectionalVerbPhrases_ShouldInferFirstAndSecondPersonVectors()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult firstToSecond = await service.SynthesizeAsync(
            new TextToGlossRequest("eu te ajudo", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult secondToFirst = await service.SynthesizeAsync(
            new TextToGlossRequest("você me ajuda", "pt-BR", SignLocale.LibrasBr));

        firstToSecond.Items.Should().ContainSingle(static i => i.ConceptId == "VERB_HELP");
        firstToSecond.Items.Single(static i => i.ConceptId == "VERB_HELP")
            .DirectionalVector.Should().Be(DirectionalVerbCodes.FirstToSecond);

        secondToFirst.Items.Should().ContainSingle(static i => i.ConceptId == "VERB_HELP");
        secondToFirst.Items.Single(static i => i.ConceptId == "VERB_HELP")
            .DirectionalVector.Should().Be(DirectionalVerbCodes.SecondToFirst);
    }

    [Fact]
    public async Task SynthesizeAsync_WithStubChatClient_ShouldEnforceTemperatureSeedJsonSchemaAndPhraseCache()
    {
        string jsonPayload = JsonSerializer.Serialize(new
        {
            items = new object[]
            {
                new
                {
                    conceptId = "VERB_WANT",
                    isFingerspelling = false,
                    fingerspellingWord = (string?)null,
                    directionalVector = "NONE",
                    facialExpressionHint = "NEUTRAL",
                },
                new
                {
                    conceptId = "NOUN_WATER",
                    isFingerspelling = false,
                    fingerspellingWord = (string?)null,
                    directionalVector = "NONE",
                    facialExpressionHint = "NEUTRAL",
                },
            },
        });

        using var stubClient = new RecordingStubChatClient(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, jsonPayload))));
        var service = new DeterministicTextToGlossService(stubClient);

        TextToGlossResult first = await service.SynthesizeAsync(
            new TextToGlossRequest("quero água", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult second = await service.SynthesizeAsync(
            new TextToGlossRequest("  Quero   água ", "pt-BR", SignLocale.LibrasBr));

        stubClient.CallCount.Should().Be(1);
        stubClient.LastOptions.Should().NotBeNull();
        stubClient.LastOptions!.Temperature.Should().BeApproximately(0.1f, 1e-6f);
        stubClient.LastOptions.Seed.Should().Be(42L);
        stubClient.LastOptions.ResponseFormat.Should().BeOfType<ChatResponseFormatJson>();
        ((ChatResponseFormatJson)stubClient.LastOptions.ResponseFormat!).Schema.Should().NotBeNull();

        first.Engine.Should().Be(TextToGlossEngine.OllamaLlm);
        first.UsedFallback.Should().BeFalse();
        first.CacheHit.Should().BeFalse();
        first.Items.Select(static i => i.ConceptId).Should().Equal("VERB_WANT", "NOUN_WATER");

        second.CacheHit.Should().BeTrue();
        second.Engine.Should().Be(TextToGlossEngine.OllamaLlm);
        second.Items.Select(static i => i.ConceptId).Should().Equal("VERB_WANT", "NOUN_WATER");
    }

    [Fact]
    public async Task SynthesizeAsync_WhenChatClientThrowsOrTimesOut_ShouldFallbackToRuleBasedSynthesizer()
    {
        using var failingClient = new RecordingStubChatClient(_ => throw new HttpRequestException("Ollama unreachable"));
        var service = new DeterministicTextToGlossService(failingClient);

        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("quero água", "pt-BR", SignLocale.LibrasBr));

        failingClient.CallCount.Should().Be(1);
        result.Engine.Should().Be(TextToGlossEngine.RuleBasedFallback);
        result.UsedFallback.Should().BeTrue();
        result.FallbackReason.Should().Contain("Ollama unreachable");
        result.Items.Select(static i => i.ConceptId).Should().Equal("VERB_WANT", "NOUN_WATER");
    }

    [Fact]
    public async Task SynthesizeAsync_WhenChatClientExceedsTimeout_ShouldFallbackGracefully()
    {
        using var slowClient = new RecordingStubChatClient(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"));
        });

        var options = new DeterministicTextToGlossOptions(LlmTimeoutMs: 60);
        var service = new DeterministicTextToGlossService(slowClient, options);

        TextToGlossResult result = await service.SynthesizeAsync(
            new TextToGlossRequest("olá obrigado", "pt-BR", SignLocale.LibrasBr));

        result.Engine.Should().Be(TextToGlossEngine.RuleBasedFallback);
        result.UsedFallback.Should().BeTrue();
        result.Items.Select(static i => i.ConceptId).Should().Equal("GREETING_HELLO", "COURTESY_THANK_YOU");
    }

    [Fact]
    public async Task SynthesizeAsync_NaturalGreetingsAndClinicalPhrases_ShouldResolveWithoutFingerspelling()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult greeting = await service.SynthesizeAsync(
            new TextToGlossRequest("Bom dia, preciso de médico e remédio por favor", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult emergency = await service.SynthesizeAsync(
            new TextToGlossRequest("Socorro estou passando mal no peito", "pt-BR", SignLocale.LibrasBr));

        greeting.Items.Should().OnlyContain(static i => !i.IsFingerspelling);
        greeting.Items.Select(static i => i.ConceptId).Should().Equal(
            "GREETING_HELLO", "VERB_NEED", "NOUN_DOCTOR", "NOUN_MEDICINE", "COURTESY_PLEASE");

        emergency.Items.Should().OnlyContain(static i => !i.IsFingerspelling);
        emergency.Items.Select(static i => i.ConceptId).Should().Equal(
            "URGENCY_EMERGENCY", "ADJ_BAD", "NOUN_CHEST");
    }

    [Fact]
    public async Task SynthesizeAsync_VouAoBanco_ShouldRequestDisambiguationAndApplyChoice()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult ambiguous = await service.SynthesizeAsync(
            new TextToGlossRequest("Vou ao banco", "pt-BR", SignLocale.LibrasBr));

        ambiguous.CoverageStatus.Should().Be(PhraseCoverageStatuses.Ambiguous);
        ambiguous.Ambiguity.Should().NotBeNull();
        ambiguous.Ambiguity!.Options.Should().HaveCount(2);

        TextToGlossResult bankFinancial = await service.SynthesizeAsync(
            new TextToGlossRequest("Vou ao banco", "pt-BR", SignLocale.LibrasBr, DisambiguationChoice: "BANK_FINANCE"));
        TextToGlossResult bankBench = await service.SynthesizeAsync(
            new TextToGlossRequest("Vou ao banco", "pt-BR", SignLocale.LibrasBr, DisambiguationChoice: "BANK_SEAT"));

        bankFinancial.Items.Should().Contain(static i => i.Gloss.Contains("Banco financeiro"));
        bankBench.Items.Should().Contain(static i => i.Gloss.Contains("Banco para sentar"));
        bankFinancial.CoverageStatus.Should().NotBe(PhraseCoverageStatuses.Ambiguous);
    }

    [Fact]
    public async Task SynthesizeAsync_MeaningPairs_TimeRolesAndNegation_ShouldDifferentiateCleanly()
    {
        var service = new DeterministicTextToGlossService(chatClient: null);

        TextToGlossResult time14 = await service.SynthesizeAsync(
            new TextToGlossRequest("A reunião é às 14h", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult time15 = await service.SynthesizeAsync(
            new TextToGlossRequest("A reunião é às 15h", "pt-BR", SignLocale.LibrasBr));

        time14.Items.Should().Contain(static i => i.TokenKind == TokenCoverageKinds.PreservedNumberTime && i.PreservedSurfaceText == "14h");
        time15.Items.Should().Contain(static i => i.TokenKind == TokenCoverageKinds.PreservedNumberTime && i.PreservedSurfaceText == "15h");
        time14.UntranslatedSpans.Should().NotBeEmpty();

        TextToGlossResult sisterHelpsBrother = await service.SynthesizeAsync(
            new TextToGlossRequest("Minha irmã ajuda meu irmão", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult brotherHelpsSister = await service.SynthesizeAsync(
            new TextToGlossRequest("Meu irmão ajuda minha irmã", "pt-BR", SignLocale.LibrasBr));

        sisterHelpsBrother.Items.First(static i => i.ConceptId == "VERB_HELP").DirectionalVector
            .Should().Be(DirectionalVerbCodes.LeftToRight);
        brotherHelpsSister.Items.First(static i => i.ConceptId == "VERB_HELP").DirectionalVector
            .Should().Be(DirectionalVerbCodes.RightToLeft);

        TextToGlossResult wantWater = await service.SynthesizeAsync(
            new TextToGlossRequest("Quero água", "pt-BR", SignLocale.LibrasBr));
        TextToGlossResult dontWantWater = await service.SynthesizeAsync(
            new TextToGlossRequest("Não quero água", "pt-BR", SignLocale.LibrasBr));

        wantWater.Items.Select(static i => i.ConceptId).Should().NotContain("RESPONSE_NO");
        dontWantWater.Items.Select(static i => i.ConceptId).Should().Contain("RESPONSE_NO");

        PhraseValidationCatalog.Entries.Should().HaveCountGreaterThanOrEqualTo(20);
        PhraseValidationCatalog.Entries.Select(static p => p.Category).Should().Contain(["greeting", "info", "campus"]);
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

