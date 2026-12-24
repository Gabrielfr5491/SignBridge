using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SignBridge.Nlp;

/// <summary>
/// Finds what each sign does in a sentence. It goes by how the list writes the sign in Portuguese, except for the verbs
/// that move between people, whose names say who does it to whom: <c>1S_AJUDAR_2S</c>.
/// </summary>
internal static partial class SignWordReader
{
    private static readonly SignWord No = new(SignRole.Not, "não");

    private static readonly FrozenDictionary<string, SignWord> Subjects = new SignWord[]
    {
        new(SignRole.Subject, "eu") { Person = PortuguesePerson.I },
        new(SignRole.Subject, "você"),
        new(SignRole.Subject, "ele"),
        new(SignRole.Subject, "ela") { Feminine = true },
        new(SignRole.Subject, "nós") { Person = PortuguesePerson.We, Plural = true },
        new(SignRole.Subject, "nós dois") { Person = PortuguesePerson.We, Plural = true },
        new(SignRole.Subject, "nós três") { Person = PortuguesePerson.We, Plural = true },
        new(SignRole.Subject, "nós quatro") { Person = PortuguesePerson.We, Plural = true },
        new(SignRole.Subject, "vocês") { Person = PortuguesePerson.They, Plural = true },
        new(SignRole.Subject, "vocês dois") { Person = PortuguesePerson.They, Plural = true },
        new(SignRole.Subject, "eles") { Person = PortuguesePerson.They, Plural = true },
        new(SignRole.Subject, "eles dois") { Person = PortuguesePerson.They, Plural = true },
        new(SignRole.Subject, "elas") { Person = PortuguesePerson.They, Plural = true, Feminine = true },
    }.ToFrozenDictionary(static word => word.Text, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, SignWord> InsideTheVerb =
        new Dictionary<string, SignWord>(StringComparer.Ordinal)
        {
            ["1S"] = Subjects["eu"] with { Inside = true },
            ["2S"] = Subjects["você"] with { Inside = true },
            ["3S"] = new(SignRole.Subject, "essa pessoa") { Feminine = true, Inside = true },
            ["1P"] = Subjects["nós"] with { Inside = true },
            ["2P"] = Subjects["vocês"] with { Inside = true },
            ["3P"] = new(SignRole.Subject, "essas pessoas")
            {
                Person = PortuguesePerson.They, Feminine = true, Plural = true, Inside = true,
            },
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Questions = new[]
    {
        "o que", "que", "quem", "onde", "aonde", "quando", "quanto", "quantos", "quantas", "qual", "quais", "como",
        "por que", "que horas", "que hora", "de quem", "para quê", "cadê", "sobre o quê",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Asked as they are, with nothing to add.</summary>
    private static readonly FrozenSet<string> WholeQuestions = new[]
    {
        "como vai você", "qual é o seu nome", "qual é o seu sinal",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>By the form that agrees with a masculine noun.</summary>
    private static readonly FrozenDictionary<string, string> Owners = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["meu"] = "meu",
        ["minha"] = "meu",
        ["seu"] = "seu",
        ["sua"] = "seu",
        ["teu"] = "seu",
        ["tua"] = "seu",
        ["nosso"] = "nosso",
        ["nossa"] = "nosso",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>By the form that agrees with one masculine noun, and whether they are about many.</summary>
    private static readonly FrozenDictionary<string, (string One, bool Many)> Which =
        new Dictionary<string, (string, bool)>(StringComparer.Ordinal)
        {
            ["este"] = ("este", false),
            ["esta"] = ("este", false),
            ["esse"] = ("esse", false),
            ["essa"] = ("esse", false),
            ["aquele"] = ("aquele", false),
            ["aquela"] = ("aquele", false),
            ["todo"] = ("todo", false),
            ["toda"] = ("todo", false),
            ["todos"] = ("todo", true),
            ["algum"] = ("algum", false),
            ["alguns"] = ("algum", true),
            ["nenhum"] = ("nenhum", false),
            ["outro"] = ("outro", false),
            ["outra"] = ("outro", false),
            ["outras"] = ("outro", true),
            ["vários"] = ("vário", true),
            ["muitas"] = ("muito", true),
            ["ambos"] = ("ambo", true),
            ["ambas"] = ("ambo", true),
            ["cada"] = ("cada", false),
            ["qualquer"] = ("qualquer", false),
            ["primeiro"] = ("primeiro", false),
            ["terceiro"] = ("terceiro", false),
            ["quinto"] = ("quinto", false),
            ["sexto"] = ("sexto", false),
            ["sétimo"] = ("sétimo", false),
            ["oitavo"] = ("oitavo", false),
            ["nono"] = ("nono", false),
            ["décimo"] = ("décimo", false),
            ["penúltimo"] = ("penúltimo", false),
            ["último"] = ("último", false),
            ["próximo"] = ("próximo", false),
            ["um"] = ("um", false),
            ["uma"] = ("um", false),
            ["dois"] = ("dois", true),
            ["duas"] = ("dois", true),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Numbers = new[]
    {
        "três", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez", "onze", "doze", "treze", "quatorze", "quinze",
        "dezesseis", "dezessete", "dezoito", "dezenove", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta",
        "oitenta", "noventa", "cem", "duzentos", "trezentos", "quatrocentos", "mil",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Degrees = new[]
    {
        "muito", "muita", "pouco", "pouca", "um pouco", "bastante", "mais", "menos", "tão", "super",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Without the note they would be a verb or a time: "segundo (tempo)" is another sign.</summary>
    private static readonly FrozenDictionary<string, SignWord> ByTheWholeText = new Dictionary<string, SignWord>(StringComparer.Ordinal)
    {
        ["andar (de prédio)"] = SignWord.Noun(SignRole.Thing, "andar"),
        ["colar (de pescoço)"] = SignWord.Noun(SignRole.Thing, "colar"),
        ["segundo"] = new(SignRole.Which, "segundo"),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>One word in Portuguese that is a preposition and something else: "eu gosto disso".</summary>
    private static readonly FrozenDictionary<string, (string Preposition, string Word)> WithAPreposition =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["daquela"] = ("de", "aquele"),
            ["daquele"] = ("de", "aquele"),
            ["daquilo"] = ("de", "aquilo"),
            ["dele"] = ("de", "ele"),
            ["desse"] = ("de", "esse"),
            ["desta"] = ("de", "este"),
            ["deste"] = ("de", "este"),
            ["disso"] = ("de", "isso"),
            ["disto"] = ("de", "isto"),
            ["naquele"] = ("em", "aquele"),
            ["nesse"] = ("em", "esse"),
            ["neste"] = ("em", "este"),
            ["nisso"] = ("em", "isso"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Before a noun these are said with one more word: "apesar da chuva".</summary>
    private static readonly FrozenDictionary<string, string> BeforeANoun = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["acerca"] = "acerca de",
        ["apesar"] = "apesar de",
        ["invés"] = "ao invés de",
        ["referente"] = "referente a",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Verbs that the list does not write in the infinitive.</summary>
    private static readonly FrozenDictionary<string, string> Conjugated = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["basta"] = "bastar",
        ["contém"] = "conter",
        ["depende"] = "depender",
        ["pretende"] = "pretender",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>What the names of the list write with a slip, or say with more than one Portuguese word.</summary>
    private static readonly FrozenDictionary<string, (string Verb, string With)> VerbsBetweenPeople =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["DEMITIIR"] = ("demitir", ""),
            ["LAGAR"] = ("largar", ""),
            ["ESBOFETEAR"] = ("dar", "um tapa"),
            ["SOCAR"] = ("dar", "um soco"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Três" and "3", which do not change with what is counted.</summary>
    public static bool IsNumber(string text) => Numbers.Contains(text) || IsDigits(text);

    /// <summary>The words of a whole message. Digits signed one after the other are one number.</summary>
    public static List<SignWord> Read(IEnumerable<LibrasWord> signs)
    {
        List<SignWord> words = [];
        foreach (SignWord word in signs.Where(static sign => sign.Text.Length > 0).SelectMany(Read))
        {
            if (words.Count > 0 && IsDigits(words[^1].Text) && IsDigits(word.Text))
            {
                words[^1] = Number(words[^1].Text + word.Text);
            }
            else
            {
                words.Add(word);
            }
        }

        SignWordSenses.Choose(words);
        return words;
    }

    private static bool IsDigits(string text) => text.All(char.IsAsciiDigit);

    private static SignWord Number(string text) => new(SignRole.Which, text) { Plural = text is not "0" and not "1" and not "um" };

    /// <summary>A sign may be more than one word: <c>NÃO_PODER</c>, <c>MEU_NOME</c>, <c>MORAR_ONDE</c>.</summary>
    private static IEnumerable<SignWord> Read(LibrasWord sign)
    {
        string text = LibrasWord.WithoutNote(sign.Text);
        if (sign.Spelled)
        {
            return [SignWord.Noun(SignRole.Name, text) with { Spelled = true }];
        }

        if (ByTheWholeText.TryGetValue(sign.Text, out SignWord? word))
        {
            return [word];
        }

        Match between = BetweenPeople().Match(sign.Gloss);
        return between.Success ? ReadBetweenPeople(between.Groups, text) : ReadText(text);
    }

    private static IEnumerable<SignWord> ReadBetweenPeople(GroupCollection name, string text)
    {
        if (name["verb"].Value is "DO_QUE")
        {
            return [new(SignRole.Adverb, text)]; // "do que eu"
        }

        if (name["verb"].Value is "AZAR")
        {
            return [new(SignRole.WholeSentence, text)];
        }

        (string verb, string rest) = VerbsBetweenPeople.GetValueOrDefault(
            name["verb"].Value, (name["verb"].Value.ToLowerInvariant(), ""));
        SignWord receiver = InsideTheVerb[name["to"].Value];
        bool another = name["from"].Value == "3S" && name["to"].Value == "3S";
        return
        [
            InsideTheVerb[name["from"].Value],
            new(SignRole.Action, verb) { Rest = rest, Receiver = another ? receiver with { Text = "outra" } : receiver },
        ];
    }

    private static IEnumerable<SignWord> ReadText(string text)
    {
        string[] words = text.Split(' ');
        string first = words[0];
        if (ReadClosed(text) is { } known)
        {
            return [known];
        }

        if (WithAPreposition.TryGetValue(text, out var two))
        {
            return [new(SignRole.BeforeANoun, two.Preposition), .. ReadText(two.Word)];
        }

        if (words.Length > 1)
        {
            string rest = text[(first.Length + 1)..];
            if (first is "não" or "nunca")
            {
                return [first == "não" ? No : new(SignRole.Adverb, first), .. ReadDenied(rest)];
            }

            if (words[^1] == "não")
            {
                return [No, .. ReadDenied(text[..^4])];
            }

            if (Owners.TryGetValue(first, out string? owner))
            {
                return [new(SignRole.Owner, owner), .. ReadText(rest)];
            }

            if (text == "morar onde")
            {
                return [new(SignRole.Action, "morar"), new(SignRole.Question, "onde")];
            }
        }

        return [ReadOpen(text, words)];
    }

    /// <summary>Words of which there are only a few: pronouns, question words, "muito", "mas".</summary>
    private static SignWord? ReadClosed(string text)
    {
        if (Subjects.TryGetValue(text, out SignWord? subject))
        {
            return subject;
        }

        if (Which.TryGetValue(text, out var which))
        {
            return new(SignRole.Which, text) { Head = which.One, Plural = which.Many };
        }

        return text switch
        {
            "não" => No,
            "vós" => Subjects["vocês"],
            "tem" => new(SignRole.Action, "ter") { AboutNobody = true },
            "passada" => new(SignRole.Adverb, "passado"),
            _ when Questions.Contains(text) => new(SignRole.Question, text),
            _ when WholeQuestions.Contains(text) => new(SignRole.WholeSentence, text + "?"),
            _ when Owners.TryGetValue(text, out string? owner) => new(SignRole.Owner, owner),
            _ when IsNumber(text) => Number(text),
            _ when Degrees.Contains(text) => new(SignRole.HowMuch, text),
            _ when PortugueseWords.Courtesies.Contains(text) || text == "bem vindo" => new(SignRole.Courtesy, text),
            _ when PortugueseWords.WholeSentences.Contains(text) => new(SignRole.WholeSentence, text),
            _ when PortugueseWords.Pointers.Contains(text) => SignWord.Noun(SignRole.Pointer, text) with { Feminine = false },
            _ when PortugueseWords.BeforeAClause.Contains(text) => new(SignRole.BeforeAClause, text),
            _ when PortugueseWords.BeforeANoun.Contains(text) => new(SignRole.BeforeANoun, text),
            "do que" => new(SignRole.BeforeANoun, text),
            _ when BeforeANoun.TryGetValue(text, out string? before) => new(SignRole.BeforeANoun, before) { Head = text },
            _ when Conjugated.TryGetValue(text, out string? verb) => new(SignRole.Action, verb),
            _ => null,
        };
    }

    /// <summary>What comes after "não": "posso", "é bom", "se preocupar", "querer".</summary>
    private static IEnumerable<SignWord> ReadDenied(string text)
    {
        string[] words = text.Split(' ');
        switch (words)
        {
            case ["posso"]:
                return [new(SignRole.Action, "poder")];
            case ["sei"]:
                return [new(SignRole.Action, "saber")];
            case ["tenho"]:
                return [new(SignRole.Action, "ter")];
            case ["é"]:
                return [new(SignRole.Action, "ser")];
            case ["é" or "está", _]:
                return ReadText(words[1]);
            case ["se", _]:
                return [new(SignRole.Action, words[1]) { ToOneself = true }];
            default:
                return ReadText(text);
        }
    }

    private static SignWord ReadOpen(string text, string[] words)
    {
        string first = words[0].EndsWith("-se", StringComparison.Ordinal) ? words[0][..^3] : words[0];
        if (Said(text) is { Length: > 0 } linking && !PortugueseWords.Persons.Contains(text))
        {
            return new(SignRole.Quality, text) { Linking = linking };
        }

        if (words.Length > 1 && Degrees.Contains(first) && Said(words[^1]) is { Length: > 0 } howMuch)
        {
            return new(SignRole.Quality, words[^1]) { Linking = howMuch, Degree = first }; // "muito cansado"
        }

        if (words is ["um", "pouco", _])
        {
            return new(SignRole.Quality, words[2]) { Linking = Said(words[2]), Degree = "um pouco" };
        }

        if (PortugueseWords.Adverbs.Contains(text) || (text.EndsWith("mente", StringComparison.Ordinal) && text.Length > 7))
        {
            return new(SignRole.Adverb, text);
        }

        if (words.Length > 1 && first is "sem" or "em")
        {
            return new(SignRole.Quality, text) { Linking = "estar" }; // "sem vontade", "em cima da mesa"
        }

        if (PortugueseVerb.IsInfinitive(first) && !PortugueseWords.NotActions.Contains(text))
        {
            return new(SignRole.Action, first)
            {
                Rest = string.Join(' ', words[1..]),
                ToOneself = first.Length < words[0].Length,
            };
        }

        if (char.IsUpper(text[0]) && !PortugueseWords.ThingsInCapitals.Contains(text))
        {
            return SignWord.Noun(SignRole.Name, text);
        }

        SignWord noun = SignWord.Noun(PortugueseWords.Persons.Contains(first) ? SignRole.Person : SignRole.Thing, text);
        return Degrees.Contains(first) ? noun with { Determined = true, Head = words[^1] } : noun; // "muita água"
    }

    /// <summary>The verb between somebody and this word: "estou cansado", "estou com fome", "tenho diabetes", "sou alto".</summary>
    private static string Said(string text) =>
        PortugueseWords.Felt.Contains(text) ? "estar com"
        : PortugueseWords.Had.Contains(text) ? "ter"
        : PortugueseWords.Passing.Contains(text) || PortugueseWords.Where.Contains(text) ? "estar"
        : PortugueseWords.Lasting.Contains(text) ? "ser"
        : "";

    [GeneratedRegex("^(?<from>[123][SP])_(?<verb>.+)_(?<to>[123][SP])$", RegexOptions.CultureInvariant)]
    private static partial Regex BetweenPeople();
}
