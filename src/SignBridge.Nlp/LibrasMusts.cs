using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SignBridge.Nlp;

/// <summary>
/// What a translation to Libras can never leave out: numbers, names, words without a sign, negations and the question word.
/// Also the other words that people nearly always sign, which are only left out when no better translation is found. Same
/// rules as <c>tools/libras_translation/musts.py</c>.
/// </summary>
public static partial class LibrasMusts
{
    private const int Slots = LibrasSignChoices.Slots;
    private const int ClearUse = LibrasSignChoices.ClearUse;
    private const int SomeUse = 111; // people used the sign for that word at least one time in fifty
    private const int SeenTwice = 47; // the feature that says how many times
    private const string No = "não";

    private static readonly FrozenSet<string> NegativeWords = FrozenSet.ToFrozenSet(
        [No, "nunca", "jamais", "nem", "sem", "nada", "ninguém", "nenhum", "nenhuma", "nenhuns", "nenhumas"],
        StringComparer.OrdinalIgnoreCase);

    // "Sala B".
    private static readonly FrozenSet<string> BeforeALetter = FrozenSet.ToFrozenSet(
        [
            "tamanho", "bloco", "sala", "setor", "portão", "fila", "torre", "ala", "guichê", "vitamina", "hepatite", "plano",
            "letra", "turma", "plataforma", "tipo", "categoria", "opção", "classe", "grupo", "anexo", "quadra", "lote",
        ],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AlwaysAsk = FrozenSet.ToFrozenSet(
        ["qual", "quais", "quem", "onde", "aonde", "quanto", "quanta", "quantos", "quantas"], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AskAtTheStart =
        FrozenSet.ToFrozenSet(["quando", "como", "porque"], StringComparer.OrdinalIgnoreCase);

    // "Que horas são" asks even without a question mark, and "que bom" does not.
    private static readonly FrozenSet<string> AfterWhat =
        FrozenSet.ToFrozenSet(["hora", "horas", "dia", "dias"], StringComparer.Ordinal);

    // "O que eu faço".
    private static readonly FrozenSet<string> IDo = FrozenSet.ToFrozenSet(
        ["faço", "devo", "posso", "preciso", "tenho", "trago", "levo", "digo", "falo"], StringComparer.Ordinal);

    private static readonly FrozenSet<string> Times = FrozenSet.ToFrozenSet(
        ["hoje", "amanhã", "agora", .. PortugueseRewording.Days, .. PortugueseRewording.Months], StringComparer.Ordinal);

    private static readonly FrozenSet<string> BeforeTimes =
        FrozenSet.ToFrozenSet(["o", "a", "os", "as", "ao", "à", "às", "dia"], StringComparer.Ordinal);

    // Before another verb: "não vou voltar".
    private static readonly FrozenSet<string> Going =
        FrozenSet.ToFrozenSet(["vou", "vai", "vamos", "vão", "ia", "iam"], StringComparer.Ordinal);

    // "Vai lá", "vamos embora".
    private static readonly FrozenSet<string> Go =
        FrozenSet.ToFrozenSet(["vou", "vai", "vamos", "vão", "vá", "ir"], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AfterGo = FrozenSet.ToFrozenSet(
        [
            "ao", "à", "aos", "às", "para", "com", "lá", "aí", "ali", "aqui", "embora", "hoje", "amanhã", "agora", "sozinho",
            "sozinha",
        ],
        StringComparer.Ordinal);

    private static readonly FrozenSet<string> Having = FrozenSet.ToFrozenSet(
        [
            "tem", "têm", "tenho", "temos", "tinha", "tinham", "tive", "teve", "tivemos", "tiveram", "terá", "terão", "teria", "ter",
            "tenha", "tenham", "tiver", "tiverem", "tivesse", "há", "havia", "houve", "haverá", "haver", "haja", "houver", "existe",
            "existem", "existia", "existir", "possui", "possuem", "possuo", "possuir",
        ],
        StringComparer.Ordinal);

    // "Não está em casa".
    private static readonly FrozenSet<string> Somewhere = FrozenSet.ToFrozenSet(
        [
            "em", "no", "na", "nos", "nas", "num", "numa", "neste", "nesta", "nesse", "nessa", "naquele", "naquela", "aqui", "aí",
            "ali", "lá", "dentro", "fora", "perto", "longe",
        ],
        StringComparer.Ordinal);

    /// <summary>
    /// The words that deny something, one for each part of the sentence, and the range of words whose sign can say so. "Não
    /// quero nada" denies once, and "você vai, não vai?" does not deny.
    /// </summary>
    public static IReadOnlyList<(int At, int First, int End)> Denials(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        string[] words = LowerCase(tokens);
        IReadOnlyList<(int First, int End)> parts = SentenceParts.Of(words);
        List<int> found = [];
        for (int i = 0; i < words.Length; i++)
        {
            bool isOther = !NegativeWords.Contains(words[i]) || (words[i] == No && IsTag(words, i));
            if (isOther || (words[i] == "nem" && found.Count > 0))
            {
                continue;
            }

            int start = PartOf(i).First;
            if (words[i] is No or "sem" || !found.Exists(other => other >= start))
            {
                found.Add(i);
            }
        }

        // "Não, eu não vi" also denies once.
        List<int> alone = found.FindAll(i => words[i] == No && PartOf(i).End == i + 1);
        found = found.Count > alone.Count ? found.FindAll(i => !alone.Contains(i)) : [.. alone.Take(1)];
        return
        [
            .. found.Select((i, order) =>
            {
                (int start, int end) = PartOf(i);
                bool follows = order > 0 && found[order - 1] >= start;
                int first = follows || words[i] == "sem" ? i : Math.Max(start, i - 2); // "quero não"
                return (i, first, found.Skip(order + 1).Append(end).Append(i + 7).Min());
            }),
        ];

        (int First, int End) PartOf(int i) => parts.First(part => part.First <= i && i < part.End);
    }

    /// <summary>The places, counted from 1, of the word that asks: one word, or two in "o que" and "por que".</summary>
    public static IReadOnlyList<int> QuestionAt(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        string[] words = LowerCase(tokens);
        List<(int Start, int End)> spans = [];
        int start = 0;
        for (int i = 0; i <= words.Length; i++)
        {
            if (i == words.Length || !SentenceParts.IsWord(words[i]))
            {
                if (i > start)
                {
                    spans.Add((start, i));
                }

                start = i + 1;
            }
        }

        if (spans.Count == 0)
        {
            return [];
        }

        // "Perdi o documento, o que eu faço?" asks at the end, and "onde fica, por favor?" at the beginning.
        return words[^1] != "?"
            ? Asks(words, spans[0], isMarked: false)
            : Enumerable.Reverse(spans).Select(span => Asks(words, span, isMarked: true)).FirstOrDefault(static at => at.Length > 0) ?? [];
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
    /// Without a word that denies something, "bom" cannot become NÃO_BOM; "recusado" can still be NÃO_ACEITAR. And no word at
    /// all, the first place, never gives a negation.
    /// </summary>
    internal static WordChoices[] WithoutInventedNegations(IReadOnlyList<string> tokens, WordChoices[] places)
    {
        bool denied = tokens.Any(NegativeWords.Contains);
        return
        [
            .. places.Select((place, at) =>
                place.With(choice => !Denies(choice) || (at > 0 && (denied || IsProven(choice))))),
        ];
    }

    /// <summary>
    /// Of the signs of each verb, the ones that also say what is around it: NÃO_TOCAR for "não toque", and 2S_AVISAR_1S for "me
    /// avise", when people use them. They sign the plain verb half of the times, but then something else says the rest.
    /// </summary>
    internal static WordChoices[] Fullest(IReadOnlyList<string> tokens, WordChoices[] places)
    {
        string[] words = LowerCase(tokens);
        WordChoices[] fullest = [places[0], .. places.Skip(1).Select((place, at) => WithDirection(words, at, place))];
        for (int at = 0; at < words.Length; at++)
        {
            int verb = words[at] == No && !IsTag(words, at) ? DeniedVerb(words, at) : at;
            if (verb == at)
            {
                continue;
            }

            if (!IsLack(words, verb))
            {
                for (int place = at + 1; place <= verb + 1; place++)
                {
                    fullest[place] = fullest[place].With(static choice => !choice.Sign.Has(SignTraits.IsLack));
                }
            }

            if (fullest[verb + 1].Signs.Any(static choice => IsNegativeForm(choice) && IsUsed(choice)) && !IsState(words, verb))
            {
                fullest[at + 1] = fullest[at + 1].With(static choice => !choice.Sign.Has(SignTraits.IsNo));
                fullest[verb + 1] =
                    fullest[verb + 1].With(static choice => IsNegativeForm(choice) || LibrasSignChoices.WordsOf(choice) > 1);
                DenyNothingElse(words, verb, fullest);
            }
        }

        return fullest;
    }

    /// <summary>For each thing that has to be said, the picks that say it. A pick is <c>place * Slots + slot</c>.</summary>
    internal static IReadOnlyList<HashSet<int>> Of(IReadOnlyList<string> tokens, WordChoices[] places)
    {
        List<HashSet<int>> musts = [];
        for (int at = 1; at < places.Length; at++)
        {
            string word = tokens[at - 1];
            if (char.IsAsciiDigit(word[0]) && word != "1")
            {
                musts.Add([.. ItselfAt(places, at)]); // CÉDULA says "nota de 50", but not how much
            }
            else if (word == "1" || (word.Length > 1 && char.IsLetter(word[0]) && places[at].Signs.Count == 0 && !IsNo(word)))
            {
                musts.Add([.. ItselfAt(places, at), .. Around(places, at, static _ => true)]);
            }
            else if (IsLetterOfAPlace(tokens, at - 1))
            {
                string letter = word.ToUpperInvariant();
                musts.Add([.. ItselfAt(places, at), .. PicksOf(places, at, choice => choice.Sign.Text == letter)]);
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

    /// <summary>
    /// The words that people nearly always sign. What comes after the ", não" of a tag question can go. People also leave out
    /// most of the "se", but not the ones of a condition, "se doer, me avise", most of the "até", but not "até as 18 horas", and
    /// most of the "vai" and "acabou", but not "vai lá" nor "o gás acabou". A word whose sign depends on the words around always
    /// has to be said, and one sign says two words: ANO&amp;IDADE is all of "anos de idade". <see cref="Of"/> has the rule of
    /// the "não".
    /// </summary>
    internal static IEnumerable<HashSet<int>> Shoulds(
        IReadOnlyList<string> tokens, WordChoices[] places, Func<string, bool> isDroppable)
    {
        string[] words = LowerCase(tokens);
        for (int at = 1; at < places.Length && !(words[at - 1] == No && IsTag(words, at - 1)); at++)
        {
            if (Joins(words, at - 1))
            {
                HashSet<int> own = [.. PicksOf(places, at, static choice => choice.Sign.Has(SignTraits.Joins))];
                if (own.Count > 0)
                {
                    yield return own;
                }
            }
            else if (char.IsLetter(words[at - 1][0]) && words[at - 1] != No && places[at].Signs.Count > 0)
            {
                List<SignChoice> directed = Directed(words, at - 1, places[at].Signs);
                bool canGo = places[at].Itself >= 0 && directed.Count == 0 && !MeansItself(words, at - 1);
                if (canGo && isDroppable(words[at - 1]))
                {
                    continue;
                }

                int[] clear = [.. PicksOf(places, at, choice => directed.Contains(choice) || Says(choice))];
                yield return
                [
                    .. clear.Length > 0 ? clear : PicksOf(places, at, static _ => true),
                    .. ItselfAt(places, at),
                    .. Around(places, at, static _ => true),
                    .. OfOtherWords(words, places, at),
                ];
            }
        }
    }

    private static int[] Asks(string[] words, (int Start, int End) span, bool isMarked)
    {
        (int start, int end) = span;
        int last = isMarked ? end : Math.Min(end, start + (words[start] is "e" or "mas" ? 2 : 1));
        for (int i = start; i < last; i++)
        {
            string next = i + 1 < end ? words[i + 1] : string.Empty;
            bool isEarly = i <= start + 3;
            bool isWhat = next == "que" && words[i] is "o" or "por" && (isEarly
                || (i + 3 < words.Length && i + 2 < end && words[i + 2] is "eu" or "nós" && IDo.Contains(words[i + 3])));
            if (isWhat)
            {
                return [i + 1, i + 2];
            }

            bool isWhatThing = i == start && words[i] == "que" && (isMarked ? next != "tal" : AfterWhat.Contains(next));
            if (isWhatThing || AlwaysAsk.Contains(words[i]) || (isEarly && AskAtTheStart.Contains(words[i])))
            {
                return [i + 1];
            }
        }

        return [];
    }

    /// <summary>
    /// The place of what the "não" there denies: "toque" in "não me toque", and "achando" in "não estou achando", because there
    /// people nearly always sign NÃO_ENCONTRAR. The place of the "não" itself when nothing comes after it.
    /// </summary>
    private static int DeniedVerb(string[] words, int at)
    {
        int first = After(at);
        int then = After(first);
        bool isHelper = then < words.Length
            && ((PortugueseRewording.Being.Contains(words[first]) && words[then].EndsWith("ndo", StringComparison.Ordinal))
                || (Going.Contains(words[first]) && words[then].EndsWith('r')));
        return isHelper ? then : first < words.Length ? first : at;

        // "Não vou mais voltar".
        int After(int place)
        {
            do
            {
                place++;
            }
            while (place < words.Length && IsBetween(words[place]));

            return place;
        }
    }

    /// <summary>
    /// Whether "não" and the word at that place say that something is not there: "não tem", "não há", "não estou com febre",
    /// "não, ...". People sign NÃO_TER for 9 in 10 of the first ones, and nearly never before the other verbs.
    /// </summary>
    private static bool IsLack(string[] words, int at) =>
        Having.Contains(words[at]) || !SentenceParts.IsWord(words[at])
        || (PortugueseRewording.Being.Contains(words[at]) && at + 1 < words.Length && words[at + 1] == "com");

    /// <summary>"Não estou cansado" is CANSADO NÃO, and "não estou em casa" has NÃO_ESTAR.</summary>
    private static bool IsState(string[] words, int at)
    {
        string after = words.Skip(at + 1).FirstOrDefault(static word => !IsBetween(word), ".");
        return PortugueseRewording.Being.Contains(words[at]) && SentenceParts.IsWord(after) && !Somewhere.Contains(after);
    }

    /// <summary>After NÃO_DEVER, "não devia mentir" has MENTIR and not NÃO_MENTIR.</summary>
    private static void DenyNothingElse(string[] words, int verb, WordChoices[] places)
    {
        for (int at = verb + 1; at < words.Length && SentenceParts.IsWord(words[at]) && !NegativeWords.Contains(words[at]); at++)
        {
            HashSet<int> plain = [.. places[at + 1].Signs.Where(static choice => !IsNegativeForm(choice)).Select(static choice => choice.Verb)];
            places[at + 1] = places[at + 1].With(choice => !IsNegativeForm(choice) || choice.Verb < 0 || !plain.Contains(choice.Verb));
        }
    }

    /// <summary>Between "não" and what it denies: "não vou mais voltar".</summary>
    private static bool IsBetween(string word) => LibrasVerbs.IsClitic(word) || word is "se" or "mais";

    /// <summary>"Sala B" and "tamanho A", but not "sala a".</summary>
    private static bool IsLetterOfAPlace(IReadOnlyList<string> tokens, int at) =>
        at > 0 && tokens[at].Length == 1 && char.IsLetter(tokens[at][0]) && BeforeALetter.Contains(tokens[at - 1])
        && (tokens[at] is "A" or "E" or "O" || !"aàeéo".Contains(char.ToLowerInvariant(tokens[at][0]), StringComparison.Ordinal));

    private static WordChoices WithDirection(string[] words, int at, WordChoices place)
    {
        HashSet<int> verbs = [.. Directed(words, at, place.Signs).Select(static choice => choice.Verb)];
        return verbs.Count == 0
            ? place
            : place.With(choice => !verbs.Contains(choice.Verb) || choice.Sign.From != Person.Unknown || IsNegativeForm(choice));
    }

    /// <summary>
    /// The signs that go from who does it to who receives it, when the sentence says both and people use them for the word.
    /// </summary>
    private static List<SignChoice> Directed(string[] words, int at, IReadOnlyList<SignChoice> signs)
    {
        List<SignChoice> known = [.. signs.Where(static choice => choice.Verb >= 0 && choice.Sign.From != Person.Unknown)];
        (Person doer, Person receiver) = known.Count > 0 ? LibrasVerbs.People(words, at) : default;
        return doer == Person.Unknown || receiver == Person.Unknown || doer == receiver
            ? []
            : known.FindAll(choice => choice.Sign.To == receiver && IsUsed(choice));
    }

    /// <summary>Whether "se", "quando" or "até" is there to say when: "se doer", "quando chegar", "até sexta".</summary>
    private static bool Joins(string[] words, int at)
    {
        IEnumerable<string> after = words.Skip(at + 1).Take(3);
        return words[at] switch
        {
            "quando" => after.Any(static word => InTheFuture().IsMatch(word)),
            "até" => after.FirstOrDefault(static word => !BeforeTimes.Contains(word)) is { } time
                && (char.IsAsciiDigit(time[0]) || Times.Contains(time)),
            _ => SentenceParts.IsCondition(words, at),
        };
    }

    /// <summary>
    /// "Vai lá" and "vamos!" go somewhere, and "o gás acabou" is over. "Vai chover" and "acabou de sair" only say when.
    /// </summary>
    private static bool MeansItself(string[] words, int at)
    {
        string after = at + 1 < words.Length ? words[at + 1] : ".";
        return Ending().IsMatch(words[at])
            ? !Helped().IsMatch(after)
            : Go.Contains(words[at]) && (AfterGo.Contains(after) || !SentenceParts.IsWord(after));
    }

    /// <summary>The pick of the word as it is, when it can be shown.</summary>
    private static IEnumerable<int> ItselfAt(WordChoices[] places, int place) =>
        places[place].Itself < 0 ? [] : [(place * Slots) + places[place].Itself];

    /// <summary>The usual sign of that word, picked for another one. The same word twice has two signs.</summary>
    private static IEnumerable<int> OfOtherWords(string[] words, WordChoices[] places, int at)
    {
        int usual = (places[at].Signs.FirstOrDefault(Says) ?? places[at].Signs[0]).Sign.Movement;
        return Enumerable.Range(0, places.Length)
            .Where(place => place == 0 || words[place - 1] != words[at - 1])
            .SelectMany(place => PicksOf(places, place, choice => choice.Sign.Movement == usual));
    }

    private static IEnumerable<int> PicksOf(WordChoices[] places, int place, Func<SignChoice, bool> accepts) =>
        Enumerable.Range(0, places[place].Signs.Count)
            .Where(slot => accepts(places[place].Signs[slot]))
            .Select(slot => (place * Slots) + slot);

    /// <summary>The expressions of several words that include that one: "de nada" says "nada".</summary>
    private static IEnumerable<int> Around(WordChoices[] places, int at, Func<SignChoice, bool> accepts) =>
        Enumerable.Range(1, at).SelectMany(place => PicksOf(places, place, accepts).Where(pick =>
        {
            SignChoice choice = places[place].Signs[pick % Slots];
            int words = LibrasSignChoices.WordsOf(choice);
            return words > 1 && place + words > at && (choice.Apart >> (at - place) & 1) == 0;
        }));

    /// <summary>Whether a sign says the word it is offered for, and not only a word near it.</summary>
    private static bool Says(SignChoice choice) =>
        LibrasSignChoices.IsOfWord(choice) || (choice.Features[LibrasSignChoices.ExpressionFeature] >= ClearUse && (choice.Apart & 1) == 0);

    private static bool IsProven(SignChoice choice)
    {
        byte[] features = choice.Features;
        return features[LibrasSignChoices.ExpressionFeature] >= ClearUse
            || IsClear(LibrasSignChoices.FormFeature) || IsClear(LibrasSignChoices.LemmaFeature);

        bool IsClear(int share) => features[share] >= ClearUse && features[share + 1] >= SeenTwice;
    }

    /// <summary>Whether people use the sign for that word, even if not often.</summary>
    private static bool IsUsed(SignChoice choice) =>
        Math.Max(choice.Features[LibrasSignChoices.FormFeature], choice.Features[LibrasSignChoices.LemmaFeature]) >= SomeUse;

    private static bool Denies(SignChoice choice) => choice.Sign.Denies;

    private static bool IsNegativeForm(SignChoice choice) => choice.Sign.Has(SignTraits.IsNegativeForm);

    private static bool IsNo(string word) => word.Equals(No, StringComparison.OrdinalIgnoreCase);

    /// <summary>"Você vai, não vai?" asks for a yes.</summary>
    private static bool IsTag(string[] words, int at) =>
        at > 0 && words[at - 1] == "," && words.Skip(at + 1).Take(2).Contains("?");

    internal static string[] LowerCase(IReadOnlyList<string> tokens) => [.. tokens.Select(static token => token.ToLowerInvariant())];

    // "Quando chegar", "quando ele for".
    [GeneratedRegex(@"^(\w+[aei]r(em|mos)?|for(em)?)$")]
    private static partial Regex InTheFuture();

    [GeneratedRegex("^acab(a|am|ou|aram|ava|avam|aria|ariam|ará|arão)$")]
    private static partial Regex Ending();

    // "Acabou de sair", "acabou ficando": what counts is the other verb.
    [GeneratedRegex("^(de|por|se|não|.+ndo)$")]
    private static partial Regex Helped();
}
