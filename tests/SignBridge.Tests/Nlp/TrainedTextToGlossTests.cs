using SignBridge.Core.Pivot;
using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

/// <summary>From the Portuguese message to what the avatar plays, with the trained translation.</summary>
public sealed class TrainedTextToGlossTests(ShippedTranslator shipped) : IClassFixture<ShippedTranslator>
{
    private readonly DeterministicTextToGlossService _service = new(translator: shipped.Translator);

    [Fact]
    public async Task Sentence_ShouldBeSignedAsInLibrasAndNotWordByWord()
    {
        TextToGlossResult result = await Translate("Você não pode entrar sem máscara.");

        result.Engine.Should().Be(TextToGlossEngine.TrainedTranslation);
        result.UsedFallback.Should().BeFalse();
        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Covered);
        result.Items.Select(static item => item.Gloss).Should().Equal("VOCÊ", "NÃO PODER", "ENTRAR", "SEM", "MÁSCARA");
        result.Items.Should().OnlyContain(static item => item.SignName != null && !item.IsFingerspelling);
        result.Items[1].FacialExpressionHint.Should().Be("NEGATION_HEAD_SHAKE");
    }

    [Fact]
    public async Task VerbBetweenTheTwoPeople_ShouldBeReadAsWhoDoesWhatToWhom()
    {
        TextToGlossResult result = await Translate("Eu te ajudo.");

        result.Items.Should().ContainSingle(static item => item.SignName == "1S_AJUDAR_2S").Which.Gloss.Should().Be("EU AJUDAR VOCÊ");
    }

    [Theory]
    [InlineData("Tenho uma pergunta.", "1S_PERGUNTAR_2S", "PERGUNTAR")]
    [InlineData("Eu te ajudo com a sua pergunta.", "1S_AJUDAR_2S", "EU AJUDAR VOCÊ")]
    [InlineData("Obrigado pela ajuda.", "2S_AJUDAR_1S", "VOCÊ AJUDAR EU")]
    public async Task SignThatGoesForward_ShouldOnlySayWhoWhenTheSentenceDoes(string text, string sign, string gloss)
    {
        TextToGlossResult result = await Translate(text);

        result.Items.Should().ContainSingle(item => item.SignName == sign).Which.Gloss.Should().Be(gloss);
    }

    [Theory]
    [InlineData("Estou com dor de cabeça.", "EU · DOR CABEÇA")]
    [InlineData("Quero marcar uma consulta.", "EU · QUERER · MARCAR · CONSULTAR")]
    [InlineData("Você me ajuda?", "VOCÊ · AJUDAR EU")]
    [InlineData("Eu paguei você ontem.", "EU PAGAR · VOCÊ · ONTEM")]
    public async Task Caption_ShouldSayAllThatTheSentenceSaysAndOnlyOnce(string text, string captions) =>
        string.Join(" · ", (await Translate(text)).Items.Select(static item => item.Gloss)).Should().Be(captions);

    [Fact]
    public async Task QuestionWithQual_ShouldFurrowTheBrowsAndLeaveTheGreetingAlone()
    {
        TextToGlossResult result = await Translate("Bom dia, qual é o seu nome?");

        result.Items.Single(static item => item.SignName == "QUAL").FacialExpressionHint.Should().Be("QUESTION_FURROWED_BROWS");
        result.Items.Single(static item => item.SignName == "NOME").FacialExpressionHint.Should().Be("QUESTION_FURROWED_BROWS");
        result.Items.Single(static item => item.SignName == "BOM_DIA").FacialExpressionHint.Should().NotStartWith("QUESTION");
    }

    [Fact]
    public async Task QuestionAnsweredWithYesOrNo_ShouldRaiseTheBrows() =>
        (await Translate("Você tem febre?")).Items.Should().OnlyContain(static item => item.FacialExpressionHint == "QUESTION_RAISED_BROWS");

    [Fact]
    public async Task SignTaughtByTheTutor_ShouldLeadToItsLesson()
    {
        TextToGlossResult result = await Translate("Eu quero água.");

        result.Items.Select(static item => item.Gloss).Should().Equal("QUERER", "ÁGUA");
        result.Items.Select(static item => item.ConceptId).Should().Equal("VERB_WANT", "NOUN_WATER");
    }

    [Fact]
    public async Task Number_ShouldBeSignedDigitByDigit()
    {
        TextToGlossResult result = await Translate("A sua senha é 145.");

        result.Items.Select(static item => item.SignName).Should().ContainInConsecutiveOrder("1", "4", "5");
        result.Items.Where(static item => item.SignName is "1" or "4" or "5").Should().OnlyContain(static item => item.PreservedSurfaceText == "145");
        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Covered);
    }

    [Theory]
    [InlineData("Meu nome é Gabriel.", "GABRIEL")]
    [InlineData("A Rosa já chegou.", "ROSA")]
    public async Task Name_ShouldBeSpelled(string text, string letters) =>
        (await Translate(text)).Items.Should().ContainSingle(static item => item.IsFingerspelling).Which.FingerspellingWord.Should().Be(letters);

    [Fact]
    public async Task FlowerAndName_ShouldNotShareTheAnswerKeptInMemory()
    {
        TextToGlossResult name = await Translate("Eu vi a Rosa.");
        TextToGlossResult flower = await Translate("Eu vi a rosa.");

        name.Items.Should().Contain(static item => item.IsFingerspelling);
        flower.Items.Should().NotContain(static item => item.IsFingerspelling);
    }

    [Fact]
    public async Task WordWithoutASign_ShouldStayInWritingAndBeReported()
    {
        TextToGlossResult result = await Translate("Você trouxe o xpto?");

        result.UntranslatedSpans.Should().Equal("xpto");
        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Partial);
        result.Items.Should().ContainSingle(static item => item.TokenKind == TokenCoverageKinds.UncoveredText);
    }

    [Fact]
    public async Task AmbiguousWord_ShouldStillAskAndThenUseTheChoice()
    {
        TextToGlossResult asked = await Translate("Vou ao banco");
        TextToGlossResult bench = await Translate("Vou ao banco", "BANK_SEAT");

        asked.CoverageStatus.Should().Be(PhraseCoverageStatuses.Ambiguous);
        bench.Engine.Should().Be(TextToGlossEngine.TrainedTranslation);
        bench.Items.Should().ContainSingle(static item => item.SignName == "BANCO&SENTAR").Which.Gloss.Should().Contain("Banco para sentar");
    }

    [Fact]
    public async Task WordAlone_ShouldKeepTheSignOfTheList()
    {
        TextToGlossResult result = await Translate("Obrigado");

        result.Engine.Should().Be(TextToGlossEngine.RuleBasedFallback);
        result.Items.Should().ContainSingle().Which.ConceptId.Should().Be("COURTESY_THANK_YOU");
    }

    [Theory]
    [InlineData("I want water", "en-US", SignLocale.LibrasBr)]
    [InlineData("quero água", "pt-BR", SignLocale.AslUs)]
    public async Task OtherLanguages_ShouldNotUseTheTranslation(string text, string source, string target) =>
        (await _service.SynthesizeAsync(new TextToGlossRequest(text, source, target))).Engine
            .Should().NotBe(TextToGlossEngine.TrainedTranslation);

    private Task<TextToGlossResult> Translate(string text, string? choice = null) =>
        _service.SynthesizeAsync(new TextToGlossRequest(text, "pt-BR", SignLocale.LibrasBr, choice));
}
