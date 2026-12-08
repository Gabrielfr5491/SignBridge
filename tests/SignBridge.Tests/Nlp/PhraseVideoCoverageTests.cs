using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class PhraseVideoCoverageTests
{
    [Theory]
    [InlineData("Você me ajuda?")]
    [InlineData("Eu te ajudo?")]
    [InlineData("Olá, tudo bem?")]
    [InlineData("Bom dia, eu sou estudante")]
    [InlineData("Muito obrigado pela ajuda")]
    [InlineData("Eu sei ajudar você")]
    [InlineData("Estou melhor, obrigado")]
    public void DoesNotReturnVideoForAnotherSentence(string text)
    {
        var entry = PhraseValidationCatalog.FindMatchingEntry(text, "LIBRAS-BR");

        entry?.LibrasVideoUrl.Should().BeNull();
        entry?.LibrasCaptionVttUrl.Should().BeNull();
    }

    [Theory]
    [InlineData("LIBRAS-BA")]
    [InlineData("LIBRAS-SP")]
    [InlineData("ASL-US")]
    public void DoesNotReturnBrazilianReferenceVideoForAnotherLocale(string locale)
    {
        PhraseValidationCatalog.FindMatchingEntry("Eu te ajudo", locale).Should().BeNull();
    }

    [Theory]
    [InlineData("Eu te ajudo", "eu-te-ajudo.webm")]
    [InlineData("Olá, onde fica o banheiro?", "ola-onde-fica-o-banheiro.webm")]
    public void KeepsMatchingVideoForSupportedSentence(string text, string expectedFile)
    {
        var entry = PhraseValidationCatalog.FindMatchingEntry(text, "LIBRAS-BR");

        entry.Should().NotBeNull();
        entry!.LibrasVideoUrl.Should().EndWith(expectedFile);
    }
}
