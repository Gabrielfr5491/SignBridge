using SignBridge.Nlp;
using SignBridge.Rigging3D.Export;
using SignBridge.Tests.Fixtures;

namespace SignBridge.Tests.Nlp;

/// <summary>The network shipped with the application, loaded once for every test.</summary>
public sealed class ShippedTranslator : IDisposable
{
    public LibrasTranslator Translator { get; } = LibrasTranslator.Load(LibrasTranslator.ShippedDirectory!);

    public void Dispose() => Translator.Dispose();
}

public sealed class LibrasTranslatorTests(ShippedTranslator shipped) : IClassFixture<ShippedTranslator>
{
    private readonly LibrasTranslator _translator = shipped.Translator;

    /// <summary>
    /// The second column was written by export_translation.py with the network before it was compressed: the server has to
    /// prepare the words, search and choose the names in the same way.
    /// </summary>
    [Fact]
    public void Translate_ShouldGiveTheSignsOfTheTrainingCode()
    {
        foreach (string[] columns in FixtureFiles.Rows("libras-translations.tsv"))
        {
            Signs(columns[0]).Should().Be(columns[1], "of «{0}»", columns[0]);
        }
    }

    [Fact]
    public void Translate_EverySign_ShouldBeInTheLibraryOfTheAvatar() =>
        FixtureFiles.Rows("libras-translations.tsv")
            .SelectMany(columns => _translator.Translate(columns[0])!)
            .SelectMany(static sentence => sentence.Signs)
            .Where(static sign => sign.SignName is not null)
            .Should().OnlyContain(static sign => LibrasSignLibrary.Default.Contains(sign.SignName!));

    [Fact]
    public void Translate_SeveralSentences_ShouldTranslateEachOne()
    {
        IReadOnlyList<LibrasTranslation> sentences = _translator.Translate("Bom dia! Você não pode entrar.")!;

        sentences.Should().HaveCount(2);
        sentences[0].Signs.Should().ContainSingle().Which.SignName.Should().Be("BOM_DIA");
        sentences[1].Signs.Should().Contain(static sign => sign.Denies);
    }

    [Theory]
    [InlineData("Não temos troco para 137 reais", "=137")]
    [InlineData("O remédio da Gabriela não chegou", "=Gabriela")]
    [InlineData("Fale com o Wanderson na sala 12", "=Wanderson")]
    public void Translate_NumbersAndNames_ShouldNeverBeLost(string text, string shown) =>
        Signs(text).Split(' ').Should().Contain(shown);

    [Theory]
    [InlineData("Não pode comer nem beber antes do exame")]
    [InlineData("O exame não ficou pronto")]
    [InlineData("Nunca tomei esse remédio")]
    [InlineData("Ninguém atendeu")]
    public void Translate_Negations_ShouldNeverBeLost(string text) =>
        _translator.Translate(text)!.Single().Signs.Should().Contain(static sign => sign.Denies);

    [Fact]
    public void Translate_WordWithAFixedSign_ShouldUseIt()
    {
        FixedWord? OnlyTheBench(IReadOnlyList<string> tokens, int at) => tokens[at] == "banco" ? new FixedWord("BANCO&SENTAR") : null;

        _translator.Translate("Vou ao banco", OnlyTheBench)!.Single().Signs.Select(static sign => sign.SignName)
            .Should().Contain("BANCO&SENTAR").And.NotContain("BANCO&DINHEIRO");
    }

    [Fact]
    public void Translate_WordThatHasToBeSpelled_ShouldBeShownAsItIs()
    {
        FixedWord? OnlyLetters(IReadOnlyList<string> tokens, int at) => tokens[at] == "Rosa" ? new FixedWord(null) : null;

        _translator.Translate("A Rosa chegou", OnlyLetters)!.Single().Signs.Should().Contain(static sign => sign.Token == 1 && sign.SignName == null);
    }

    [Fact]
    public void Translate_SentenceLongerThanTheNetworkReads_ShouldHaveNoTranslation() =>
        _translator.Translate(string.Join(' ', Enumerable.Repeat("palavra", LibrasTranslator.LongestSentence + 1))).Should().BeNull();

    [Fact]
    public async Task Translate_AtTheSameTime_ShouldNotMixSentences()
    {
        string[] texts = [.. FixtureFiles.Rows("libras-translations.tsv").Select(static columns => columns[0]).Take(8)];
        string[] alone = [.. texts.Select(Signs)];

        string[] together = await Task.WhenAll(texts.Select(text => Task.Run(() => Signs(text))));

        together.Should().Equal(alone);
    }

    private string Signs(string text) => string.Join(' ', _translator.Translate(text)!.SelectMany(static sentence =>
        sentence.Signs.Select(sign => sign.SignName ?? $"={sentence.Tokens[sign.Token]}")));
}
