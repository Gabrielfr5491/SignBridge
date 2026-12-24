using System.Globalization;
using SignBridge.Nlp;
using SignBridge.Tests.Fixtures;

namespace SignBridge.Tests.Nlp;

public sealed class LibrasVerbsTests
{
    /// <summary>
    /// The training code (tools/libras_translation/verbs.py) reads the same examples: who does the verb at that place and who
    /// receives it, and which words are verbs of "eu".
    /// </summary>
    [Fact]
    public void People_ShouldBeTheOnesTheTrainingFinds()
    {
        foreach (string[] columns in FixtureFiles.Rows("libras-verbs.tsv"))
        {
            string[] words = [.. PortugueseTokens.Split(columns[0]).Select(static token => token.ToLowerInvariant())];
            (Person doer, Person receiver) = LibrasVerbs.People(words, int.Parse(columns[1], CultureInfo.InvariantCulture));

            $"{Digit(doer)}>{Digit(receiver)}".Should().Be(columns[2], "of the verb of «{0}»", columns[0]);
            string.Join(' ', Enumerable.Range(0, words.Length).Where(at => LibrasVerbs.IsFirstPerson(words, at)))
                .Should().Be(columns[3], "of the verbs of «eu» in «{0}»", columns[0]);
        }
    }

    private static string Digit(Person person) => person == Person.Unknown ? string.Empty : $"{(int)person}";
}
