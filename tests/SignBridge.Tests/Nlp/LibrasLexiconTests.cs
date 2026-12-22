using SignBridge.Core.Pivot;
using SignBridge.Nlp;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Tests.Nlp;

public sealed class LibrasLexiconTests
{
    [Theory]
    [InlineData("Quero comer", "QUERER COMER")]
    [InlineData("Estou com fome", "FOME")]
    [InlineData("Minha mãe foi ao mercado ontem", "MEU MÃE IR MERCADO ONTEM")]
    [InlineData("Foi bom", "BOM")]
    [InlineData("Eu tenho dor de cabeça", "EU DOR CABECA")]
    [InlineData("Tenho dois filhos", "TER DOIS FILHO")]
    [InlineData("Vou comprar pão", "COMPRAR PÃO")]
    [InlineData("Vou ao mercado", "IR MERCADO")]
    [InlineData("O que você quer?", "O QUE VOCE QUERER")]
    [InlineData("Olá, onde fica o banheiro?", "OLA ONDE BANHEIRO")]
    [InlineData("Boa tarde! Como vai?", "BOA TARDE TUDO BEM")]
    [InlineData("Nós moramos em São Paulo", "NÓS MORAR SÃO PAULO")]
    [InlineData("Meu avô e minha avó", "MEU AVÔ MEU AVÓ")]
    [InlineData("Meu telefone é 71 9", "MEU TELEFONE 7 1 9")]
    [InlineData("Gosto da rosa", "GOSTAR ROSA")]
    [InlineData("nao sei onde esta meu pai", "NAO SABER ONDE MEU PAI")]
    public void Synthesize_EverydayPortuguese_ShouldUseTheSignOfEachWord(string text, string expected)
    {
        TextToGlossResult result = Synthesize(text);

        string.Join(' ', result.Items.Select(static i => i.Gloss)).Should().Be(expected);
        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Covered);
    }

    [Fact]
    public void Synthesize_NameThatIsAlsoAWord_ShouldBeSpelled()
    {
        TextToGlossResult result = Synthesize("Eu vi a Rosa com João");

        result.Items.Where(static i => i.IsFingerspelling).Select(static i => i.FingerspellingWord).Should().Equal("ROSA", "JOAO");
    }

    [Fact]
    public void Synthesize_FamilyRoles_ShouldNotCollapseIntoFamily()
    {
        TextToGlossResult result = Synthesize("Minha irmã ajuda meu irmão");

        result.Items.Select(static i => i.SignName ?? i.Gloss).Should().Equal("MEU", "IRMÃ", "AJUDAR", "MEU", "IRMÃO");
    }

    [Theory]
    [InlineData("Vou ao banco pagar a conta", null, "BANCO&DINHEIRO")]
    [InlineData("Vou sentar no banco da praça", null, "BANCO&SENTAR")]
    [InlineData("Vou ao banco", "BANK_SEAT", "BANCO&SENTAR")]
    public void Synthesize_AmbiguousWord_ShouldShowTheSignOfTheRightSense(string text, string? choice, string sign)
    {
        TextToGlossResult result = RuleBasedTextToGlossSynthesizer.Synthesize(
            new TextToGlossRequest(text, "pt-BR", SignLocale.LibrasBr, choice));

        result.Items.Should().ContainSingle(i => i.SignName == sign);
        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Covered);
    }

    [Fact]
    public void Synthesize_UnknownWord_ShouldStayVisibleAsUntranslated()
    {
        TextToGlossResult result = Synthesize("quero um blorfe azul");

        result.CoverageStatus.Should().Be(PhraseCoverageStatuses.Partial);
        result.UntranslatedSpans.Should().Equal("blorfe");
    }

    [Fact]
    public void Synthesize_Asl_ShouldNotUseLibrasSigns()
    {
        TextToGlossResult result = RuleBasedTextToGlossSynthesizer.Synthesize(
            new TextToGlossRequest("minha mãe quer comer", "pt-BR", SignLocale.AslUs));

        result.Items.Should().OnlyContain(static i => i.SignName == null);
    }

    [Fact]
    public void EveryWord_ShouldPointToASignTheAvatarHas()
    {
        LibrasSignLibrary library = LibrasSignLibrary.Default;

        File.ReadLines(SignBridge.Core.Data.ModelFiles.Find("avatar-signs/words.tsv"))
            .Select(static line => line.Split('\t')[1])
            .Distinct()
            .Should().OnlyContain(sign => library.Contains(sign));
    }

    private static TextToGlossResult Synthesize(string text) =>
        RuleBasedTextToGlossSynthesizer.Synthesize(new TextToGlossRequest(text, "pt-BR", SignLocale.LibrasBr));
}
