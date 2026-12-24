using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// The parts of a sentence: "não toque, está quente" has two, and what the first one denies is in the first one. Words come in
/// lower case. Same rules as <c>tools/libras_translation/sentence_parts.py</c>.
/// </summary>
public static class SentenceParts
{
    // They start a part of the sentence.
    private static readonly FrozenSet<string> Opening = FrozenSet.ToFrozenSet(
        ["porque", "mas", "pois", "então", "senão", "quando", "enquanto", "e", "ou"], StringComparer.Ordinal);

    // "Desde quando" starts nothing.
    private static readonly FrozenSet<string> Until = FrozenSet.ToFrozenSet(["desde", "até", "de", "para"], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AfterIf = FrozenSet.ToFrozenSet(
        [
            "eu", "você", "vocês", "ele", "ela", "eles", "elas", "nós", "o", "a", "os", "as", "um", "uma", "meu", "minha", "seu",
            "sua", "alguém", "ninguém", "não", "já", "é", "está", "tem", "quer", "precisa", "pode", "vai", "dói", "for", "forem",
            "tiver", "tiverem", "estiver", "estiverem", "quiser", "quiserem", "puder", "puderem", "vier", "vierem", "der",
            "fizer", "souber", "houver", "precisar", "precisarem", "chover", "doer", "piorar", "melhorar", "demorar",
            "acontecer", "continuar", "faltar", "sobrar", "possível", "necessário",
        ],
        StringComparer.Ordinal);

    /// <summary>The first word of each part, and the place after its last word.</summary>
    public static IReadOnlyList<(int First, int End)> Of(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        List<(int First, int End)> parts = [];
        int first = 0;
        for (int i = 0; i < words.Count; i++)
        {
            if (!IsWord(words[i]))
            {
                parts.Add((first, i));
                first = i + 1;
            }
            else if (i + 1 < words.Count && IsWord(words[i + 1]) && HasContent(first, i) && Starts(i))
            {
                parts.Add((first, i));
                first = i;
            }
        }

        parts.Add((first, words.Count));
        return parts.FindAll(static part => part.First < part.End);

        bool HasContent(int from, int to) => Enumerable.Range(from, to - from).Any(i => !Opening.Contains(words[i]));

        bool Starts(int i) =>
            (Opening.Contains(words[i]) && !(words[i] == "quando" && Until.Contains(words[i - 1]))) || IsCondition(words, i);
    }

    /// <summary>Whether that "se" is an "if": "se doer", "não sei se ele vem", but not "ela se cuida".</summary>
    public static bool IsCondition(IReadOnlyList<string> words, int at)
    {
        ArgumentNullException.ThrowIfNull(words);
        return words[at] == "se" && at + 1 < words.Count && AfterIf.Contains(words[at + 1]);
    }

    internal static bool Opens(string word) => Opening.Contains(word);

    internal static bool IsWord(string token) => char.IsLetterOrDigit(token[0]);
}
