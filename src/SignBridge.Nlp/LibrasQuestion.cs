using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// The question of a clause. In Libras the question word often comes last; in Portuguese it comes first, together with what
/// it is about: "VOCÊ TER FILHO QUANTO" is "quantos filhos você tem?".
/// </summary>
internal static class LibrasQuestion
{
    /// <summary>"Quanto custa o remédio" is not about how many.</summary>
    private static readonly FrozenSet<string> AboutMoney = Set("custar pagar gastar cobrar valer ganhar receber");

    /// <summary>What goes before the question word: "do que você precisa?".</summary>
    private static readonly FrozenDictionary<string, string> BeforeWhat = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["de"] = "precisar gostar participar desistir lembrar depender reclamar sofrer cuidar morrer",
        ["em"] = "pensar acreditar confiar votar trabalhar",
        ["com"] = "sonhar trabalhar",
    }.SelectMany(static group => group.Value.Split(' ').Select(verb => (verb, group.Key)))
        .DistinctBy(static pair => pair.verb)
        .ToFrozenDictionary(static pair => pair.verb, static pair => pair.Key, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> BeforeWhom = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["com"] = "falar conversar brigar casar morar combinar sonhar trabalhar ir vir sair viajar",
        ["de"] = "precisar gostar lembrar depender cuidar receber",
        ["em"] = "pensar acreditar confiar votar bater",
        ["para"] = "dar entregar pedir perguntar mostrar enviar mandar emprestar dizer contar explicar ligar olhar devolver responder",
    }.SelectMany(static group => group.Value.Split(' ').Select(verb => (verb, group.Key)))
        .ToFrozenDictionary(static pair => pair.verb, static pair => pair.Key, StringComparer.Ordinal);

    /// <summary>Takes the question word out of the clause, and with it what it asks about: "quantos filhos", "que horas".</summary>
    /// <returns>Nothing when the clause does not ask.</returns>
    public static string Take(List<SignWord> words)
    {
        int asked = words.FindIndex(static word => word.Role == SignRole.Question);
        if (asked < 0)
        {
            return "";
        }

        string question = words[asked].Text;
        words.RemoveAt(asked);
        string before = "";
        if (asked > 0 && words[asked - 1].Role == SignRole.BeforeANoun)
        {
            before = words[--asked].Text; // "com quem", "desde quando"
            words.RemoveAt(asked);
        }

        words.RemoveAll(word => word.Role == SignRole.Question && word.Text == question); // people often sign it twice
        question = TakeWhatItIsAbout(words, question, Math.Min(asked, words.Count));
        return before.Length == 0 ? question
            : question == "o que" && before is "para" or "por" ? $"{before} que"
            : $"{before} {question}";
    }

    /// <summary>"Quantos filhos", "que horas", or the question word alone.</summary>
    private static string TakeWhatItIsAbout(List<SignWord> words, string question, int asked)
    {
        bool which = question is "qual" or "quais" or "que";
        bool howMany = question is "quanto" or "quantos" or "quantas";
        if (which || howMany)
        {
            int hour = words.FindIndex(static word => word.Head is "hora" or "horas");
            if (hour >= 0 && Math.Abs(hour - asked) <= 1)
            {
                words.RemoveAt(hour);
                return "que horas";
            }

            if (words.Exists(static word => word.Role is SignRole.Action or SignRole.Quality)
                && !(howMany && words.Exists(static word => word.Role == SignRole.Action && AboutMoney.Contains(word.Text)))
                && WhatItIsAbout(words, asked) is >= 0 and int thing)
            {
                SignWord noun = words[thing];
                words.RemoveAt(thing);
                string each = "";
                if (noun.Text == "vez" && thing < words.Count && words[thing].Text is "dia" or "semana" or "mês" or "ano")
                {
                    each = $" por {words[thing].Text}"; // "quantas vezes por dia"
                    words.RemoveAt(thing);
                }

                return (howMany ? HowMany(noun) : $"{question} {noun.Text}") + each;
            }
        }

        bool asksWhat = question == "que" && words.Count > 0 && !(asked < words.Count && IsCommonNoun(words[asked]))
            && (words.Exists(static word => word.Role == SignRole.Action) || !words.Exists(static word => word.Role == SignRole.Quality));
        return question switch
        {
            "que hora" => "que horas",
            "quantos" or "quantas" => "quanto",
            "que" when asksWhat => "o que", // "QUE VOCÊ QUERER", but "que bom"
            _ => question,
        };
    }

    /// <summary>The noun after the question word, or the one before it when nothing else comes after.</summary>
    private static int WhatItIsAbout(List<SignWord> words, int asked)
    {
        if (asked < words.Count && IsCommonNoun(words[asked]))
        {
            return asked;
        }

        bool last = words.Skip(asked).All(static word => word.Role == SignRole.Adverb);
        return last && asked > 1 && IsCommonNoun(words[asked - 1]) ? asked - 1 : -1;
    }

    private static bool IsCommonNoun(SignWord word) => word is { Role: SignRole.Thing or SignRole.Person, Determined: false };

    /// <summary>"Quantos filhos", "quanta água", "quanto tempo".</summary>
    private static string HowMany(SignWord noun)
    {
        if (noun.Text == "idade")
        {
            return "quantos anos";
        }

        bool many = !PortugueseWords.Uncountable.Contains(noun.Text);
        return $"{PortugueseAgreement.Agree("quanto", noun.Feminine, many)} "
            + (many ? PortugueseAgreement.InPluralOf(noun.Text) : noun.Text);
    }

    /// <summary>"Do que", "com quem", "aonde": the verb decides what goes before the question word.</summary>
    public static string WithVerb(string question, IReadOnlyList<SignWord> words)
    {
        if (words.LastOrDefault(static word => word.Role is not (SignRole.Adverb or SignRole.Not)) is not { Role: SignRole.Action } verb)
        {
            return question;
        }

        bool somebody = words.Any(static word => word.Role == SignRole.Subject || word.IsNoun);
        return question switch
        {
            "o que" when BeforeWhat.TryGetValue(verb.Text, out string? link) => link == "de" ? "do que" : $"{link} o que",
            "quem" when somebody && BeforeWhom.TryGetValue(verb.Text, out string? link) => $"{link} quem",
            "onde" when verb.Text is "ir" or "voltar" => "aonde",
            "onde" when verb.Text is "vir" or "sair" => "de onde",
            _ => question,
        };
    }

    /// <summary>"NOME VOCÊ QUAL", "ONDE BANHEIRO": questions without a verb. Null when they have one.</summary>
    /// <param name="last">The question word came after what it asks about.</param>
    public static string? WithoutAVerb(string question, IReadOnlyList<SignWord> words, bool last)
    {
        if (question.Length == 0 || words.Any(static word => word.Role is SignRole.Action or SignRole.Quality or SignRole.BeforeANoun))
        {
            return null;
        }

        SignWord[] nouns = [.. words.Where(static word => word.IsNoun || word.Role == SignRole.Subject)];
        string rest = string.Join(' ', words.Where(static word => !(word.IsNoun || word.Role == SignRole.Subject))
            .Select(static word => word.Text));
        string? asked = nouns switch
        {
            [] when question is "que horas" => "que horas são",
            [] => question,
            [{ Role: SignRole.Thing } one] when question is "quanto" && last && MayHaveAPrice(one) => $"{one.Text}, quanto",
            [var one] => AboutOne(question, one),
            [{ Role: SignRole.Subject } who, { IsPlace: true } place] when question is "onde" => $"{who.Text}, {AboutOne(question, place)}",
            [var who, var thing] when question is "quanto" or "qual" && IsCommonNoun(thing) && !IsAPrice(who) => AboutTwo(question, who, thing),
            [var thing, var who] when question is "quanto" or "qual" && IsCommonNoun(thing) => AboutTwo(question, who, thing),
            _ => null,
        };
        return asked is null ? null : $"{asked} {rest}".TrimEnd();
    }

    /// <summary>"SEU FILHO QUANTO ANO" is "quantos anos seu filho tem", and "MÉDICO NOME QUAL" is "qual é o nome do médico".</summary>
    private static string? AboutTwo(string question, SignWord who, SignWord thing) =>
        SignWordOrder.IsAboutSomebody(thing) || IsAPrice(thing)
            ? Which(thing with { Text = $"{thing.Text} {PortugueseVerbLinks.WithPronoun("de", who)}" })
            : question == "quanto" && SignWordOrder.IsSomebody(who)
                ? $"{HowMany(thing)} {who.WithArticle} {PortugueseVerb.Conjugate("ter", who.Person, PortugueseTense.Present)}"
                : null;

    public static bool IsAPrice(SignWord one) => PortugueseWords.Prices.Contains(one.Head) || one.Head == "idade";

    /// <summary>"REMÉDIO QUANTO" may ask how many or how much it costs, so it is left as signed.</summary>
    private static bool MayHaveAPrice(SignWord one) =>
        !IsAPrice(one) && !PortugueseWords.People.Contains(one.Head) && !SignWordOrder.IsATime(one);

    private static string? AboutOne(string question, SignWord one)
    {
        string named = one.WithArticle;
        string are = PortugueseVerb.Conjugate("ser", one.Person, PortugueseTense.Present);
        return question switch
        {
            "quem" => $"quem {are} {named}",
            "que horas" => $"que horas {are} {named}",
            "quando" => $"quando {are} {named}",
            "com quem" => $"com quem {Is(one)} {named}",
            "de quem" or "para quem" or "para que" or "até quando" or "desde quando" => $"{question} {are} {named}",
            "o que" => $"o que {are} {named}",
            "sobre o quê" => $"sobre o que {are} {named}",
            "cadê" => $"cadê {named}",
            "qual" or "quais" => Which(one),
            "quanto" when IsAPrice(one) => Which(one),
            "quanto" when IsCommonNoun(one) => HowMany(one),
            "onde" or "aonde" when IsSomewhere(one) => $"onde {PortugueseVerb.Conjugate("ficar", one.Person, PortugueseTense.Present)} {named}",
            "onde" or "aonde" => $"onde {(one.Role == SignRole.Subject ? $"{one.Text} {Is(one)}" : $"{Is(one)} {named}")}",
            "como" => $"como {(one.Role == SignRole.Subject ? $"{one.Text} {Is(one)}" : $"{Is(one)} {named}")}",
            _ => null,
        };
    }

    private static string Is(SignWord one) => PortugueseVerb.Conjugate("estar", one.Person, PortugueseTense.Present);

    private static bool IsSomewhere(SignWord one) =>
        (one.IsPlace && !one.Determined) || (one.Role == SignRole.Name && (!one.Spelled || char.IsUpper(one.Text[0])));

    /// <summary>"Qual é a sua idade", "quais são os documentos".</summary>
    private static string Which(SignWord one)
    {
        string first = one.Text.Split(' ')[0];
        bool owned = first is "meu" or "minha" or "meus" or "minhas" or "seu" or "sua" or "seus" or "suas" or "nosso" or "nossa";
        string article = owned ? PortugueseAgreement.Article(one.Feminine, one.Plural) + " " : "";
        return $"{(one.Plural ? "quais são" : "qual é")} {article}{one.WithArticle}";
    }

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
