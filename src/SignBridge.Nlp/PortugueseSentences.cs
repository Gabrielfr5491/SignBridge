using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>Cuts a message into sentences, each one as the words, numbers and punctuation of <see cref="PortugueseTokens"/>.</summary>
public static class PortugueseSentences
{
    private static readonly FrozenSet<string> Abbreviations = FrozenSet.ToFrozenSet(
        [
            "sr", "sra", "srta", "dr", "dra", "prof", "profa", "av", "r", "tel", "n", "apto", "ap", "ex", "obs", "pág", "jr", "st",
            "sto", "sta",
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A sentence ends with its line, or after ".", "!" and "?", but not at the dot of "Dr.". Several marks in a row count as
    /// one, and text only in capitals is read as usual.
    /// </summary>
    public static IEnumerable<IReadOnlyList<string>> Split(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string text = IsShouted(message) ? message.ToLowerInvariant() : message;
        foreach (string line in text.Split('\n'))
        {
            List<string> sentence = [];
            foreach (string token in PortugueseTokens.Split(line))
            {
                bool wasEnd = sentence.Count > 0 && IsEnd(sentence[^1]);
                if (IsEnd(token) && (wasEnd || sentence.Count == 0))
                {
                    if (wasEnd && token == "?")
                    {
                        sentence[^1] = token;
                    }

                    continue;
                }

                if (wasEnd && !IsInsideSentence(sentence, token))
                {
                    yield return sentence;
                    sentence = [];
                }

                sentence.Add(token);
            }

            if (sentence.Exists(static token => char.IsLetterOrDigit(token[0])))
            {
                yield return sentence;
            }
        }
    }

    private static bool IsEnd(string token) => token is "." or "!" or "?";

    /// <summary>The dot of "Dr. Paulo" or of "versão 2.5".</summary>
    private static bool IsInsideSentence(List<string> sentence, string next) =>
        sentence[^1] == "." && sentence.Count > 1
        && (Abbreviations.Contains(sentence[^2]) || (char.IsAsciiDigit(sentence[^2][0]) && char.IsAsciiDigit(next[0])));

    /// <summary>"RG" alone is not shouted.</summary>
    private static bool IsShouted(string message) =>
        message.Any(char.IsUpper) && !message.Any(char.IsLower) && message.Count(char.IsLetter) > 4
        && message.Trim().Any(char.IsWhiteSpace);
}
