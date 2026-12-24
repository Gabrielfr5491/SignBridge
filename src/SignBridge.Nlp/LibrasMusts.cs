using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// What a translation to Libras can never leave out: numbers, names, words without a sign, negations and the question word.
/// Also the other words that people nearly always sign, which are only left out when no better translation is found. Same
/// rules as <c>tools/libras_translation/musts.py</c>.
/// </summary>
public static class LibrasMusts
{
    private const int Slots = LibrasSignChoices.Slots;
    private const int ClearUse = 170; // people used the sign for that word at least one time in ten

    private static readonly FrozenSet<string> NegativeWords = FrozenSet.ToFrozenSet(
        ["não", "nunca", "jamais", "nem", "sem", "nada", "ninguém", "nenhum", "nenhuma", "nenhuns", "nenhumas"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AlwaysAsk = FrozenSet.ToFrozenSet(
        ["qual", "quais", "quem", "onde", "aonde", "quanto", "quanta", "quantos", "quantas"], StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AskAtTheStart =
        FrozenSet.ToFrozenSet(["quando", "como", "porque"], StringComparer.OrdinalIgnoreCase);

    // "Que horas são" asks even without a question mark, and "que bom" does not.
    private static readonly FrozenSet<string> AfterWhat =
        FrozenSet.ToFrozenSet(["hora", "horas", "dia", "dias"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The words that deny something, one for each part of the sentence, and the range of words whose sign can say so. "Não
    /// quero nada" denies once, and "você vai, não vai?" does not deny.
    /// </summary>
    public static IReadOnlyList<(int At, int First, int End)> Denials(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        List<int> cuts = [.. Enumerable.Range(0, tokens.Count).Where(i => !char.IsLetterOrDigit(tokens[i][0]))];
        List<int> found = [];
        for (int i = 0; i < tokens.Count; i++)
        {
            bool isNo = Is(tokens[i], "não");
            if (!NegativeWords.Contains(tokens[i]) || (isNo && IsTag(tokens, i)) || (found.Count > 0 && Is(tokens[i], "nem")))
            {
                continue;
            }

            int start = StartOf(i);
            if (isNo || Is(tokens[i], "sem") || !found.Exists(other => other >= start))
            {
                found.Add(i);
            }
        }

        // "Não, eu não vi" also denies once.
        List<int> alone = found.FindAll(i => Is(tokens[i], "não") && (i + 1 == tokens.Count || cuts.Contains(i + 1)));
        found = found.Count > alone.Count ? found.FindAll(i => !alone.Contains(i)) : [.. alone.Take(1)];
        return
        [
            .. found.Select((i, order) =>
            {
                int first = order > 0 || Is(tokens[i], "sem") ? i : Math.Max(StartOf(i), i - 2); // "quero não"
                int end = cuts.Where(cut => cut > i).Concat(found.Skip(order + 1)).Append(tokens.Count).Append(i + 7).Min();
                return (i, first, end);
            }),
        ];

        int StartOf(int i) => cuts.FindLast(cut => cut < i) is var cut && cuts.Exists(one => one < i) ? cut + 1 : 0;
    }

    /// <summary>The places, counted from 1, of the word that asks: one word, or two in "o que" and "por que".</summary>
    public static IReadOnlyList<int> QuestionAt(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        bool asks = tokens.Count > 0 && tokens[^1] == "?";
        for (int i = 0; i < tokens.Count; i++)
        {
            bool isStart = i == 0 || (i == 1 && (Is(tokens[0], "e") || Is(tokens[0], "mas")));
            if (!isStart && !asks)
            {
                break;
            }

            string next = i + 1 < tokens.Count ? tokens[i + 1] : string.Empty;
            if (AlwaysAsk.Contains(tokens[i]))
            {
                return [i + 1];
            }

            if (i <= 3 && (Is(tokens[i], "o") || Is(tokens[i], "por")) && Is(next, "que"))
            {
                return [i + 1, i + 2];
            }

            bool isWhat = i == 0 && Is(tokens[i], "que") && (asks ? !Is(next, "tal") : AfterWhat.Contains(next));
            if (isWhat || (i <= 3 && AskAtTheStart.Contains(tokens[i])))
            {
                return [i + 1];
            }
        }

        return [];
    }

    /// <summary>
    /// "Qual o seu nome" is a question even without the mark; "como o médico pediu" may not be. <paramref name="asked"/> is what
    /// <see cref="QuestionAt"/> found.
    /// </summary>
    public static bool AsksWithoutMark(IReadOnlyList<string> tokens, IReadOnlyList<int> asked)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(asked);
        return asked.Count > 0 && !AskAtTheStart.Contains(tokens[asked[0] - 1]);
    }

    /// <summary>
    /// Without a word that denies something, "bom" cannot become NÃO_BOM; "recusado" can still be NÃO_ACEITAR.
    /// </summary>
    internal static WordChoices[] WithoutInventedNegations(IReadOnlyList<string> tokens, WordChoices[] places) =>
        tokens.Any(NegativeWords.Contains)
            ? places
            :
            [
                .. places.Select(static place =>
                {
                    SignChoice[] signs = [.. place.Signs.Where(static choice => !Denies(choice) || IsClear(choice.Features))];
                    return new WordChoices(signs, place.Itself < 0 ? -1 : signs.Length);
                }),
            ];

    /// <summary>For each thing that has to be said, the picks that say it. A pick is <c>place * Slots + slot</c>.</summary>
    internal static IReadOnlyList<HashSet<int>> Of(IReadOnlyList<string> tokens, WordChoices[] places)
    {
        List<HashSet<int>> musts = [];
        for (int at = 1; at < places.Length; at++)
        {
            bool isWordWithoutSign = tokens[at - 1].Length > 1 && char.IsLetter(tokens[at - 1][0]) && places[at].Signs.Count == 0;
            if (char.IsAsciiDigit(tokens[at - 1][0]) || isWordWithoutSign)
            {
                musts.Add([(at * Slots) + places[at].Itself, .. Around(places, at, static _ => true)]);
            }
        }

        foreach ((int at, int first, int end) in Denials(tokens))
        {
            musts.Add(
            [
                .. Around(places, at + 1, Denies),
                .. Enumerable.Range(first + 1, end - first).SelectMany(place => PicksOf(places, place, Denies)),
            ]);
        }

        IReadOnlyList<int> question = QuestionAt(tokens);
        if (question.Count > 0)
        {
            musts.Add([.. question.SelectMany(at => PicksOf(places, at, static _ => true).Concat(Around(places, at, static _ => true)))]);
        }

        return musts.FindAll(static picks => picks.Count > 0);
    }

    /// <summary>The words that people nearly always sign. What comes after the ", não" of a tag question can go.</summary>
    internal static IEnumerable<HashSet<int>> Shoulds(
        IReadOnlyList<string> tokens, WordChoices[] places, Func<string, bool> isDroppable)
    {
        for (int at = 1; at < places.Length && !(Is(tokens[at - 1], "não") && IsTag(tokens, at - 1)); at++)
        {
            if (char.IsLetter(tokens[at - 1][0]) && places[at].Signs.Count > 0 && !isDroppable(tokens[at - 1]))
            {
                HashSet<int> picks = [.. PicksOf(places, at, static _ => true), .. Around(places, at, static _ => true)];
                if (places[at].Itself >= 0)
                {
                    picks.Add((at * Slots) + places[at].Itself);
                }

                yield return picks;
            }
        }
    }

    private static IEnumerable<int> PicksOf(WordChoices[] places, int place, Func<SignChoice, bool> accepts) =>
        Enumerable.Range(0, places[place].Signs.Count)
            .Where(slot => accepts(places[place].Signs[slot]))
            .Select(slot => (place * Slots) + slot);

    /// <summary>The expressions of several words that include that one: "de nada" says "nada".</summary>
    private static IEnumerable<int> Around(WordChoices[] places, int at, Func<SignChoice, bool> accepts) =>
        Enumerable.Range(1, at).SelectMany(place => PicksOf(places, place, accepts).Where(pick =>
        {
            int words = LibrasSignChoices.WordsOf(places[place].Signs[pick % Slots]);
            return words > 1 && place + words > at;
        }));

    private static bool IsClear(byte[] features) =>
        features[LibrasSignChoices.FormFeature] >= ClearUse || features[LibrasSignChoices.LemmaFeature] >= ClearUse
        || features[LibrasSignChoices.ExpressionFeature] >= ClearUse;

    private static bool Denies(SignChoice choice) => choice.Sign.Denies;

    /// <summary>"Você vai, não vai?" asks for a yes.</summary>
    private static bool IsTag(IReadOnlyList<string> tokens, int at) =>
        at > 0 && tokens[at - 1] == "," && tokens.Skip(at + 1).Take(2).Contains("?");

    private static bool Is(string token, string word) => token.Equals(word, StringComparison.OrdinalIgnoreCase);
}
