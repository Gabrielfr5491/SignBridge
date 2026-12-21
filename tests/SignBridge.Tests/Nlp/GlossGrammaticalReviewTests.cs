using SignBridge.Core.Geometry;
using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class GlossGrammaticalReviewTests
{
    private static GlossTokenInput Want(string? hint = null, bool confirmed = false) =>
        new("VERB_WANT", "QUERER", FacialExpressionHint: hint, FacialExpressionConfirmed: confirmed);
    private static GlossTokenInput Water(string? hint = null, bool confirmed = false) =>
        new("NOUN_WATER", "ÁGUA", FacialExpressionHint: hint, FacialExpressionConfirmed: confirmed);
    private static GlossTokenInput No() => new("RESPONSE_NO", "NÃO");
    private static GlossToSentenceRequest Request(params GlossTokenInput[] tokens) => new(tokens);

    [Fact]
    public async Task UnmarkedAffirmationRemainsUnchanged()
    {
        var result = await new DeterministicGlossToSentenceService().SynthesizeAsync(Request(Want(), Water()));
        result.Sentence.Should().Be("Eu quero água.");
        result.RequiresReview.Should().BeFalse();
    }

    [Theory]
    [InlineData("pt-BR", "Eu não quero água.")]
    [InlineData("en-US", "I do not want water.")]
    public async Task ExplicitReviewedNegationPreservesPolarity(string language, string expected)
    {
        var service = new DeterministicGlossToSentenceService();
        var result = await service.SynthesizeAsync(
            Request(Want("NEGATION_HEAD_SHAKE", true), Water()) with { TargetLanguage = language });
        result.Sentence.Should().Be(expected);
        result.RequiresReview.Should().BeFalse();
    }

    [Fact]
    public async Task UnconfirmedFaceDoesNotBecomeAffirmationOrNegationAndCannotPoisonConfirmedCache()
    {
        var service = new DeterministicGlossToSentenceService();
        var unconfirmed = await service.SynthesizeAsync(Request(Want("NEGATION_HEAD_SHAKE"), Water()));
        unconfirmed.RequiresReview.Should().BeTrue();
        unconfirmed.Sentence.Should().BeEmpty();
        unconfirmed.Engine.Should().Be(GlossToSentenceEngine.ReviewRequired);
        unconfirmed.ReviewReason.Should().Be("UNCONFIRMED_NEGATION_CUE");

        var confirmed = await service.SynthesizeAsync(Request(Want("NEGATION_HEAD_SHAKE", true), Water()));
        confirmed.RequiresReview.Should().BeFalse();
        confirmed.CacheHit.Should().BeFalse();
        confirmed.Sentence.Should().Be("Eu não quero água.");

        var plain = await service.SynthesizeAsync(Request(Want(), Water()));
        plain.Sentence.Should().Be("Eu quero água.");
        plain.RequiresReview.Should().BeFalse();
    }

    [Fact]
    public async Task LexicalNoPrefixIsEvidenceEvenWithoutAValidatedFaceModel()
    {
        var result = await new DeterministicGlossToSentenceService().SynthesizeAsync(
            Request(No(), Want("NEGATION_HEAD_SHAKE"), Water()));
        result.Sentence.Should().Be("Eu não quero água.");
        result.RequiresReview.Should().BeFalse();
    }

    [Fact]
    public async Task TrailingNoOnlyResolvesKnownScopeWhenExplicitlyConfirmed()
    {
        var service = new DeterministicGlossToSentenceService();
        var uncertain = await service.SynthesizeAsync(Request(Want(), Water(), No()));
        uncertain.RequiresReview.Should().BeTrue();
        uncertain.Sentence.Should().BeEmpty();
        var reviewed = await service.SynthesizeAsync(Request(Want("NEGATION_HEAD_SHAKE", true), Water(), No()));
        reviewed.Sentence.Should().Be("Eu não quero água.");
        reviewed.RequiresReview.Should().BeFalse();
    }

    [Fact]
    public async Task UnconfirmedAndConfirmedYesNoQuestionDifferAndWhMustNotInventAWord()
    {
        var service = new DeterministicGlossToSentenceService();
        var unsure = await service.SynthesizeAsync(Request(Want(), Water("QUESTION_RAISED_BROWS")));
        unsure.RequiresReview.Should().BeTrue();
        unsure.Sentence.Should().BeEmpty();
        var yesNo = await service.SynthesizeAsync(Request(Want(), Water("QUESTION_RAISED_BROWS", true)));
        yesNo.Sentence.Should().Be("Eu quero água?");
        yesNo.RequiresReview.Should().BeFalse();
        var wh = await service.SynthesizeAsync(Request(new GlossTokenInput("NOUN_BATHROOM", "BANHEIRO",
            FacialExpressionHint: "WH_QUESTION", FacialExpressionConfirmed: true)));
        wh.RequiresReview.Should().BeTrue();
        wh.Sentence.Should().BeEmpty();
        wh.ReviewReason.Should().Be("WH_QUESTION_NEEDS_LEXICAL_REVIEW");
    }

    [Fact]
    public async Task ConflictingOrMultipleClauseCuesRequireReviewWithoutGuessingScope()
    {
        var service = new DeterministicGlossToSentenceService();
        var combined = await service.SynthesizeAsync(Request(Want("NEGATION_HEAD_SHAKE", true), Water("QUESTION_RAISED_BROWS", true)));
        combined.RequiresReview.Should().BeTrue();
        combined.Sentence.Should().BeEmpty();
        var mixedYesNo = await service.SynthesizeAsync(Request(new GlossTokenInput("RESPONSE_YES", "SIM"), No(), Want(), Water()));
        mixedYesNo.RequiresReview.Should().BeTrue();
        mixedYesNo.Sentence.Should().BeEmpty();
        var longClause = await service.SynthesizeAsync(Request(Want("NEGATION_HEAD_SHAKE", true), Water(), new GlossTokenInput("NOUN_HOME", "CASA")));
        longClause.RequiresReview.Should().BeTrue();
        longClause.Sentence.Should().BeEmpty();
        var directional = await service.SynthesizeAsync(Request(new GlossTokenInput("VERB_HELP", "AJUDAR",
            DirectionalVerbCodes.FirstToSecond, "NEGATION_HEAD_SHAKE", true)));
        directional.RequiresReview.Should().BeTrue();
        directional.Sentence.Should().BeEmpty();
    }
}
