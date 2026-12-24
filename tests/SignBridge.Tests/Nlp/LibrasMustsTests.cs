using SignBridge.Nlp;
using SignBridge.Tests.Fixtures;

namespace SignBridge.Tests.Nlp;

public sealed class LibrasMustsTests
{
    /// <summary>The training code (tools/libras_translation: musts.py and sentence_parts.py) reads the same examples.</summary>
    [Fact]
    public void DenialsQuestionsAndParts_ShouldBeTheOnesTheTrainingFinds()
    {
        foreach (string[] columns in FixtureFiles.Rows("libras-musts.tsv"))
        {
            IReadOnlyList<string> tokens = PortugueseTokens.Split(columns[0]);

            string.Join(' ', LibrasMusts.Denials(tokens).Select(static one => $"{one.At}:{one.First}-{one.End}"))
                .Should().Be(columns[1], "of the denials of «{0}»", columns[0]);
            string.Join(' ', LibrasMusts.QuestionAt(tokens)).Should().Be(columns[2], "of the question of «{0}»", columns[0]);
            string.Join(' ', SentenceParts.Of([.. tokens.Select(static token => token.ToLowerInvariant())]).Select(static part => $"{part.First}-{part.End}"))
                .Should().Be(columns[3], "of the parts of «{0}»", columns[0]);
        }
    }

    [Theory]
    [InlineData("Qual o seu nome", true)]
    [InlineData("Que horas são", true)]
    [InlineData("Como o médico pediu", false)]
    [InlineData("Espere aqui", false)]
    public void AsksWithoutMark_ShouldNotTakeEveryQuestionWordForAQuestion(string text, bool asks)
    {
        IReadOnlyList<string> tokens = PortugueseTokens.Split(text);

        LibrasMusts.AsksWithoutMark(tokens, LibrasMusts.QuestionAt(tokens)).Should().Be(asks);
    }
}
