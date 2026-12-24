using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SignBridge.Nlp;

/// <summary>Who does something, or who receives it.</summary>
public enum Person
{
    /// <summary>The sentence does not say.</summary>
    Unknown = 0,
    Speaker = 1,
    Listener = 2,
    Other = 3,
}

/// <summary>
/// Who does what to whom, read from the words around a verb. Libras verbs such as AJUDAR and AVISAR move from who does it to who
/// receives it, and in Portuguese the pronouns say who that is: "me avise" and "eu te aviso" are two signs. The words around
/// also tell "eu jogo" from "o jogo". Words come in lower case. Same rules as <c>tools/libras_translation/verbs.py</c>.
/// </summary>
public static partial class LibrasVerbs
{
    private const int Farthest = 5; // words between the verb and who receives it: "manda o resultado do exame para mim"

    private static readonly FrozenDictionary<string, Person> Clitics = new Dictionary<string, Person>(StringComparer.Ordinal)
    {
        ["me"] = Person.Speaker, ["nos"] = Person.Speaker, ["te"] = Person.Listener, ["lhe"] = Person.Listener,
        ["lhes"] = Person.Listener,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Person> Subjects = new Dictionary<string, Person>(StringComparer.Ordinal)
    {
        ["eu"] = Person.Speaker, ["nós"] = Person.Speaker, ["você"] = Person.Listener, ["vocês"] = Person.Listener,
        ["senhor"] = Person.Listener, ["senhora"] = Person.Listener, ["senhores"] = Person.Listener,
        ["senhoras"] = Person.Listener, ["ele"] = Person.Other, ["ela"] = Person.Other, ["eles"] = Person.Other,
        ["elas"] = Person.Other, ["alguém"] = Person.Other, ["ninguém"] = Person.Other, ["quem"] = Person.Other,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Person> Receivers = new Dictionary<string, Person>(StringComparer.Ordinal)
    {
        ["mim"] = Person.Speaker, ["nós"] = Person.Speaker, ["você"] = Person.Listener, ["vocês"] = Person.Listener,
        ["ele"] = Person.Other, ["ela"] = Person.Other, ["eles"] = Person.Other, ["elas"] = Person.Other,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> To = Set(["para", "a", "com", "de", "em"]);
    private static readonly FrozenSet<string> Titles = Set(["senhor", "senhora", "senhores", "senhoras"]);
    private static readonly FrozenSet<string> ToThe = Set(["ao", "à", "aos", "às"]);
    private static readonly FrozenSet<string> Articles = Set(["o", "a", "os", "as", .. ToThe]);

    // In "deixe me ajudar", "me" is who helps.
    private static readonly FrozenSet<string> Lets = Set(["deixa", "deixe", "deixem", "permita", "permite", "permitam"]);

    private static readonly FrozenSet<string> Light = Set(
    [
        "não", "já", "também", "só", "sempre", "nunca", "ainda", "mais", "hoje", "agora", "amanhã", "depois", "logo", "mesmo",
        "mesma",
    ]);

    private static readonly FrozenSet<string> IWill = Set(
    [
        "vou", "posso", "quero", "preciso", "devo", "consigo", "estou", "tenho", "queria", "gostaria", "vim", "fui", "tento",
        "pretendo", "prefiro", "irei", "vamos", "podemos", "queremos", "precisamos",
    ]);

    private static readonly FrozenSet<string> OthersWill = Set(
    [
        "vai", "pode", "quer", "precisa", "deve", "consegue", "está", "tem", "poderia", "podia", "vão", "podem", "querem",
        "precisam", "devem", "conseguem", "estão", "têm", "poderiam", "podiam", "vem",
    ]);

    // "Não como antes".
    private static readonly FrozenSet<string> AfterLike = Set(
        ["o", "a", "os", "as", "um", "uma", "se", "no", "na", "em", "antes", "ele", "ela", "você"]);

    // "Tem que pagar", "gostaria de pagar".
    private static readonly FrozenSet<string> Joining = Set(["que", "de", "para", "a"]);

    private static readonly FrozenSet<string> BeforeNouns = Set(
    [
        "o", "a", "os", "as", "um", "uma", "de", "do", "da", "dos", "das", "em", "no", "na", "com", "sem", "pelo", "pela", "meu",
        "minha", "seu", "sua", "nosso", "nossa", "muito", "muita", "algum", "alguma", "qualquer", "outro", "outra",
    ]);

    /// <summary>Who does the verb at that place, and who receives it.</summary>
    public static (Person Doer, Person Receiver) People(IReadOnlyList<string> words, int at)
    {
        ArgumentNullException.ThrowIfNull(words);
        (int start, int end) = SentenceParts.Of(words).Where(part => part.First <= at && at < part.End).Append((at, at + 1)).First();
        string verb = words[at];
        string before = at > start ? words[at - 1] : string.Empty;
        if (Participle().IsMatch(verb))
        {
            return (Person.Unknown, Person.Unknown); // "fui avisado" is the other way around
        }

        if (before == "me" && at - 2 >= start && Lets.Contains(words[at - 2]))
        {
            return (Person.Speaker, Person.Unknown);
        }

        Person receiver = ReceiverOf(words, at, start, end);
        if (verb.EndsWith('r') || verb.EndsWith("ndo", StringComparison.Ordinal) || (at + 1 < end && IsIt(words[at + 1])))
        {
            return (Helped(words, at, start, receiver), receiver);
        }

        // "Preciso de ajuda", "quero ajuda".
        bool isNoun = BeforeNouns.Contains(before) || IWill.Contains(before) || OthersWill.Contains(before);
        return (isNoun ? Person.Unknown : DoerOf(words, at, start, receiver), receiver);
    }

    /// <summary>Whether a word such as "jogo" or "acordo" is a verb there: "eu também jogo", "já te acordo", "não jogo mais".</summary>
    public static bool IsFirstPerson(IReadOnlyList<string> words, int at)
    {
        ArgumentNullException.ThrowIfNull(words);
        string word = words[at];
        int before = at - 1;
        if (before < 0 || word.Length < 4 || !word.EndsWith('o') || NotFirstPerson().IsMatch(word) || Light.Contains(word))
        {
            return false;
        }

        if (words[before] is "me" or "te" or "lhe")
        {
            return before == 0 || Opens(words[before - 1]) || words[before - 1] is "eu" or "que"; // but not "conte me como"
        }

        while (before > 0 && Light.Contains(words[before]))
        {
            before--;
        }

        if (words[before] == "eu")
        {
            return true;
        }

        string after = at + 1 < words.Count ? words[at + 1] : string.Empty;
        if (words[at - 1] is not ("não" or "nunca" or "sempre") || (word == "como" && AfterLike.Contains(after)))
        {
            return false;
        }

        return Light.Contains(words[before]) || (Opens(words[before]) && words.Take(before).Contains("eu"));
    }

    /// <summary>
    /// Whether the sign goes the way the sentence says. And "te chamo" is not "me chamo": it says nobody's name.
    /// </summary>
    internal static bool Agrees(LibrasSignName sign, Person doer, Person receiver)
    {
        if (sign.Has(SignTraits.IsName) && receiver != Person.Unknown && receiver != doer)
        {
            return false;
        }

        if (sign.From == Person.Unknown)
        {
            return true;
        }

        // The avatar has few signs that start at somebody else: for "ele me ajuda", one that starts at the listener also does.
        bool isFromDoer = doer == Person.Unknown || sign.Has(SignTraits.GoesBothWays) || sign.From == doer
            || (doer == Person.Other && sign.From == Person.Listener);
        return isFromDoer && (receiver == Person.Unknown || receiver == doer || sign.To == receiver); // "nos encontramos"
    }

    internal static bool IsClitic(string word) => Clitics.ContainsKey(word);

    /// <summary>Who does it in "vou avisar", "pode me avisar" and "você tem que avisar"; nobody for "avisar" alone.</summary>
    private static Person Helped(IReadOnlyList<string> words, int at, int start, Person receiver)
    {
        int helper = at - 1;
        while (helper >= start && !IWill.Contains(words[helper]) && !OthersWill.Contains(words[helper]))
        {
            helper--;
        }

        (Person subject, int first) = SubjectOf(words, at, start);
        return subject != Person.Unknown || helper < Math.Max(first, start) ? subject
            : IWill.Contains(words[helper]) ? Person.Speaker
            : Somebody(isAlone: first < start, receiver);
    }

    private static Person DoerOf(IReadOnlyList<string> words, int at, int start, Person receiver)
    {
        (Person subject, int first) = SubjectOf(words, at, start);
        return subject != Person.Unknown ? subject
            : FirstPerson().IsMatch(words[at]) || IsFirstPerson(words, at) ? Person.Speaker
            : SecondPerson().IsMatch(words[at]) ? Person.Listener
            : words[at].EndsWith('o') ? Person.Unknown
            : Somebody(isAlone: first < start, receiver);
    }

    /// <summary>The pronoun that does it, and the place of the first word, to the left, that has nothing to do with the verb.</summary>
    private static (Person Subject, int First) SubjectOf(IReadOnlyList<string> words, int at, int start)
    {
        int before = at - 1;
        while (before >= start)
        {
            string word = words[before];
            if (Subjects.TryGetValue(word, out Person subject))
            {
                return (subject, before);
            }

            if (!(Light.Contains(word) || Clitics.ContainsKey(word) || IWill.Contains(word) || OthersWill.Contains(word)
                || Joining.Contains(word) || word == "se"))
            {
                break;
            }

            before--;
        }

        return (Person.Unknown, before);
    }

    /// <summary>
    /// Without a subject, "avise" and "pode me avisar" speak to the listener, and "ligou para você" of somebody else.
    /// </summary>
    private static Person Somebody(bool isAlone, Person receiver) =>
        isAlone && receiver != Person.Listener ? Person.Listener : Person.Other;

    private static Person ReceiverOf(IReadOnlyList<string> words, int at, int start, int end)
    {
        if (at > start && Clitics.TryGetValue(words[at - 1], out Person receiver))
        {
            return receiver;
        }

        string next = After(1);
        if (next != "nos" && Clitics.TryGetValue(next, out receiver))
        {
            return receiver;
        }

        if (Receivers.TryGetValue(next, out receiver))
        {
            return receiver;
        }

        if (IsIt(next))
        {
            return Person.Other;
        }

        if (Articles.Contains(next) && Titles.Contains(After(2)))
        {
            return Person.Listener;
        }

        for (int far = 1; far <= Farthest + 1 && at + far < end; far++)
        {
            string word = After(far);
            if (word is "comigo" or "conosco" or "contigo")
            {
                return word == "contigo" ? Person.Listener : Person.Speaker;
            }

            if (To.Contains(word) && Receivers.TryGetValue(After(far + 1), out receiver))
            {
                return receiver;
            }

            if ((ToThe.Contains(word) && Titles.Contains(After(far + 1)))
                || (To.Contains(word) && Articles.Contains(After(far + 1)) && Titles.Contains(After(far + 2))))
            {
                return Person.Listener;
            }
        }

        return Person.Unknown;

        string After(int far) => at + far < end ? words[at + far] : string.Empty;
    }

    private static bool Opens(string word) => Light.Contains(word) || SentenceParts.Opens(word) || !SentenceParts.IsWord(word);

    /// <summary>"Vê-lo" is "ver".</summary>
    private static bool IsIt(string word) => word is "lo" or "la" or "los" or "las";

    private static FrozenSet<string> Set(string[] words) => words.ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex("[ai]d[oa]s?$")]
    private static partial Regex Participle();

    [GeneratedRegex("(ndo|ado|ido)$")]
    private static partial Regex NotFirstPerson();

    // "Avisei", "pedi" and "avisamos", but not "vai".
    [GeneratedRegex(".(ei|[aei]mos)$|[^aeouáéóú]i$")]
    private static partial Regex FirstPerson();

    // "Como te chamas".
    [GeneratedRegex(".([ae]s|[aei]ste)$")]
    private static partial Regex SecondPerson();
}
