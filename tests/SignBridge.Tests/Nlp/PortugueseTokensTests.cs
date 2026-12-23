using SignBridge.Nlp;

namespace SignBridge.Tests.Nlp;

public sealed class PortugueseTokensTests
{
    /// <summary>The examples were written by tools/libras_translation/text_tokens.py, which prepares the training sentences.</summary>
    [Fact]
    public void Split_ShouldFollowTheRulesTheTranslationWasTrainedWith()
    {
        foreach (string line in File.ReadLines(FixturePath("portuguese-tokens.tsv")))
        {
            string[] columns = line.Split('\t');

            string.Join(' ', PortugueseTokens.Split(columns[0])).Should().Be(columns[1], "of «{0}»", columns[0]);
        }
    }

    [Fact]
    public void Split_LettersWithSeparateAccents_ShouldGiveTheSameWords() =>
        PortugueseTokens.Split("Não".Normalize(System.Text.NormalizationForm.FormD)).Should().Equal("Não");

    private static string FixturePath(string name)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "SignBridge.Tests", "Fixtures", name);
    }
}
