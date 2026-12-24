using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class PortugueseSentencesTests
{
    [Theory]
    [InlineData("Bom dia! Como posso ajudar?", "Bom dia !|Como posso ajudar ?")]
    [InlineData("Espere aqui\nO médico já vem", "Espere aqui|O médico já vem")]
    [InlineData("A senha é 45. A sala é 3.", "A senha é 45 .|A sala é 3 .")]
    [InlineData("Obrigado.", "Obrigado .")]
    public void Split_ShouldCutAtTheEndOfEachSentence(string message, string sentences) =>
        Joined(message).Should().Be(sentences);

    [Theory]
    [InlineData("O Dr. Paulo chegou.", "O Dr . Paulo chegou .")]
    [InlineData("Fale com a Sra. Ana", "Fale com a Sra . Ana")]
    public void Split_TheDotOfAnAbbreviation_ShouldNotCut(string message, string sentences) =>
        Joined(message).Should().Be(sentences);

    [Theory]
    [InlineData("Sério?!", "Sério ?")]
    [InlineData("Que bom!!!", "Que bom !")]
    [InlineData("Espere...", "Espere .")]
    [InlineData("Como assim!?", "Como assim ?")]
    public void Split_MarksInARow_ShouldCountAsOneAndKeepTheQuestion(string message, string sentences) =>
        Joined(message).Should().Be(sentences);

    [Theory]
    [InlineData("VOCÊ TEM FEBRE?", "você tem febre ?")]
    [InlineData("RG", "RG")]
    [InlineData("Traga o RG", "Traga o RG")]
    public void Split_TextOnlyInCapitals_ShouldBeReadAsUsual(string message, string sentences) =>
        Joined(message).Should().Be(sentences);

    [Theory]
    [InlineData("")]
    [InlineData(" \n ")]
    [InlineData("?!")]
    public void Split_WithoutWords_ShouldHaveNoSentence(string message) =>
        PortugueseSentences.Split(message).Should().BeEmpty();

    private static string Joined(string message) =>
        string.Join('|', PortugueseSentences.Split(message).Select(static tokens => string.Join(' ', tokens)));
}
