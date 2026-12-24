using SignBridge.Nlp;
using SignBridge.Tests.Fixtures;

namespace SignBridge.Tests.Nlp;

public sealed class PortugueseTokensTests
{
    /// <summary>The examples were written by tools/libras_translation/text_tokens.py, which prepares the training sentences.</summary>
    [Fact]
    public void Split_ShouldFollowTheRulesTheTranslationWasTrainedWith()
    {
        foreach (string[] columns in FixtureFiles.Rows("portuguese-tokens.tsv"))
        {
            string.Join(' ', PortugueseTokens.Split(columns[0])).Should().Be(columns[1], "of «{0}»", columns[0]);
        }
    }

    [Fact]
    public void Split_LettersWithSeparateAccents_ShouldGiveTheSameWords() =>
        PortugueseTokens.Split("Não".Normalize(System.Text.NormalizationForm.FormD)).Should().Equal("Não");
}
