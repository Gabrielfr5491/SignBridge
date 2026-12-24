using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace SignBridge.Nlp;

/// <summary>
/// Says what people write in other words, the ones that <c>LibrasTranslator</c> has a sign for: "dá para parcelar?" asks "pode
/// parcelar?", "num sei" is "não sei", "das 8 às 18" is "das 8 até 18", and "na quinta às 19h" is a Thursday, not the fifth of
/// something. Same rules as <c>tools/libras_translation/rewording.py</c>.
/// </summary>
internal static partial class PortugueseRewording
{
    private static readonly FrozenSet<string> End = Set(["", ",", ".", "!", "?", ";", ":"]);

    private static readonly FrozenSet<string> AfterNum = Set(
    [
        "me", "te", "se", "lhe", "sei", "sabe", "sabia", "quero", "quer", "queria", "posso", "pode", "podia", "consigo",
        "consegue", "consegui", "conseguiu", "tenho", "tem", "tinha", "tive", "teve", "vou", "vai", "fui", "foi", "vi", "viu",
        "vem", "veio", "é", "era", "está", "estou", "estava", "precisa", "preciso", "gosto", "gosta", "gostei", "entendo",
        "entende", "entendi", "entendeu", "achei", "achou", "lembro", "lembra", "conheço", "conhece", "dá", "deu", "falo",
        "fala", "falei", "faço", "faz", "fiz", "fez", "funciona", "funcionou", "aceita", "aceito", "ouço", "ouvi", "ouviu",
        "escuto", "escutei", "vejo", "recebi", "recebeu", "chegou", "adianta", "importa", "paguei", "pagou",
    ]);

    private static readonly FrozenSet<string> AfterPera = Set(["aí", "ai", "um", "só"]);

    private static readonly FrozenSet<string> AfterHardly = Set(
    [
        "consigo", "consegue", "conseguem", "consegui", "conseguiu", "conseguia", "conseguiam", "posso", "pode", "podem", "podia",
        "podiam", "pude", "sei", "sabe", "sabem", "sabia", "vejo", "vê", "via", "enxergo", "enxerga", "ouço", "ouve", "ouvia",
        "escuto", "escuta", "conheço", "conhece", "conhecia", "falo", "fala", "come", "comeu", "comi", "dormi", "dormiu", "anda",
        "respira", "lembro", "entendo", "entende", "entendi",
    ]);

    /// <summary>"Passando mal".</summary>
    private static readonly FrozenSet<string> Feeling = Set(
    [
        "passando", "passar", "passou", "passei", "passa", "passo", "estou", "está", "muito", "tão", "sinto", "sente", "sentindo",
        "sentiu", "senti", "de", "do", "o", "um", "por", "faz", "fez", "fazer", "dormi", "dormiu", "durmo", "ficou", "fiquei", "que",
    ]);

    /// <summary>"É aqui, né?" asks the same as "é aqui?".</summary>
    private static readonly FrozenSet<string> Tags = Set(["né", "ne", "hein"]);

    private static readonly FrozenSet<string> Things = Set(["um", "uma", "uns", "umas"]);

    private static readonly FrozenSet<string> TheThings = Set(
        ["o", "a", "os", "as", "meu", "minha", "meus", "minhas", "seu", "sua", "seus", "suas", "nosso", "nossa"]);

    private static readonly FrozenSet<string> AskedFor = Set([.. Things, .. TheThings, "mais", "outro", "outra"]);

    private static readonly FrozenDictionary<string, string> Finding = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["achei"] = "encontrei", ["achou"] = "encontrou", ["achar"] = "encontrar", ["achamos"] = "encontramos",
        ["acharam"] = "encontraram", ["acho"] = "encontro", ["achando"] = "encontrando",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Opinions = Set(
        ["absurdo", "pouco", "máximo", "delícia", "saco", "horror", "bom", "boa", "ótimo", "ótima", "lindo", "linda"]);

    private static readonly FrozenSet<string> AfterThing = Set(
    [
        .. End, "de", "do", "da", "dos", "das", "em", "no", "na", "nos", "nas", "que", "para", "com", "e", "ou", "por", "aqui",
        "ali", "lá", "hoje", "ontem", "agora", "dele", "dela", "perto", "embaixo", "debaixo", "dentro", "quando", "depois",
    ]);

    /// <summary>"Dá para sair".</summary>
    private static readonly FrozenDictionary<string, string> Possibly = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["dá"] = "pode", ["dava"] = "podia", ["daria"] = "poderia", ["deu"] = "conseguiu", ["der"] = "puder", ["dar"] = "poder",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Tem como sair".</summary>
    private static readonly FrozenDictionary<string, string> Somehow = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tem"] = "pode", ["tinha"] = "podia", ["teria"] = "poderia",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The verb of "eu", of "nós" and of several people.</summary>
    private static readonly FrozenDictionary<string, string[]> OfPerson = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["pode"] = ["posso", "podemos", "podem"],
        ["podia"] = ["podia", "podíamos", "podiam"],
        ["poderia"] = ["poderia", "poderíamos", "poderiam"],
        ["conseguiu"] = ["consegui", "conseguimos", "conseguiram"],
        ["puder"] = ["puder", "pudermos", "puderem"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Which of the verbs of <see cref="OfPerson"/> goes with who does it; null for the verb as it is.</summary>
    private static readonly FrozenDictionary<string, int?> Doers = new Dictionary<string, int?>(StringComparer.Ordinal)
    {
        ["eu"] = 0, ["mim"] = 0, ["nós"] = 1, ["vocês"] = 2, ["eles"] = 2, ["elas"] = 2, ["você"] = null, ["ele"] = null, ["ela"] = null,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Me dá para eu ver" asks for the thing.</summary>
    private static readonly FrozenSet<string> GivenTo = Set(["me", "te", "lhe", "nos"]);

    private static readonly FrozenSet<string> BeforeVerb = Set([.. GivenTo, "se", "não"]);
    private static readonly FrozenSet<string> NotVerbs = Set(["qualquer", "mulher", "lugar", "celular", "par", "bar", "mar"]);
    private static readonly FrozenSet<string> AfterImpossible = Set([.. End, "mais", "não", "agora", "hoje", "amanhã"]);

    /// <summary>"Vou estar em casa".</summary>
    private static readonly FrozenDictionary<string, string> Later = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["vou"] = "estou", ["vai"] = "está", ["vamos"] = "estamos", ["vão"] = "estão",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> AfterAbsent = Set([.. End, "hoje", "agora"]);

    /// <summary>"Mas não está" says nobody.</summary>
    private static readonly FrozenSet<string> Nobody = Set(["e", "ou", "mas", "que", "se", "porque", "como", "quando", "ainda", "já", "também"]);

    private static readonly FrozenSet<string> BeforeParents = Set(["os", "dos", "aos", "pelos", "meus", "teus", "seus", "nossos"]);

    /// <summary>"No ano que vem".</summary>
    private static readonly FrozenDictionary<string, string> Coming = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ano"] = "próximo", ["mês"] = "próximo", ["semana"] = "próxima", ["sábado"] = "próximo", ["domingo"] = "próximo",
        ["segunda"] = "próxima", ["terça"] = "próxima", ["quarta"] = "próxima", ["quinta"] = "próxima", ["sexta"] = "próxima",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Estou a fim".</summary>
    private static readonly FrozenDictionary<string, string> Willing = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["estou"] = "quero", ["está"] = "quer", ["estamos"] = "queremos", ["estão"] = "querem", ["estava"] = "queria",
        ["estavam"] = "queriam",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Tem estado".</summary>
    private static readonly FrozenDictionary<string, string> Staying = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tenho"] = "estou", ["tem"] = "está", ["temos"] = "estamos", ["têm"] = "estão",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Tem sido".</summary>
    private static readonly FrozenDictionary<string, string> Remaining = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tenho"] = "sou", ["tem"] = "é", ["temos"] = "somos", ["têm"] = "são",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>"Tem que".</summary>
    private static readonly FrozenDictionary<string, string> Needing = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["tem"] = "precisa", ["tenho"] = "preciso", ["temos"] = "precisamos", ["têm"] = "precisam", ["tinha"] = "precisava",
        ["tive"] = "precisei", ["teve"] = "precisou", ["tiveram"] = "precisaram", ["terá"] = "precisará", ["teria"] = "precisaria",
        ["ter"] = "precisar", ["tiver"] = "precisar",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> ShortDays = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["seg"] = "segunda", ["ter"] = "terça", ["qua"] = "quarta", ["qui"] = "quinta", ["sex"] = "sexta", ["sab"] = "sábado",
        ["sáb"] = "sábado", ["dom"] = "domingo",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Weekdays = Set(["segunda", "terça", "quarta", "quinta", "sexta"]);
    private static readonly FrozenSet<string> Joining = Set(["a", "à", "e", "ou", "até", ","]);
    private static readonly FrozenSet<string> BetweenDays = Set(["a", "à", "as", "às", "na", "nas", "de"]);

    private static readonly FrozenSet<string> AfterDay = Set(
    [
        .. End, "a", "à", "às", "ao", "as", "o", "os", "de", "que", "passada", "eu", "você", "vocês", "ele", "ela", "eles", "elas",
        "nós", "não", "e", "ou", "até", "cedo", "também", "mesmo", "já", "só", "agora", "pela", "por", "para", "com", "sem", "no",
        "se", "tem", "teve", "vai", "vou", "vamos", "posso", "pode", "podemos", "é", "foi", "está", "estou", "estamos", "abre",
        "abrimos", "fecha", "fechamos", "funciona", "funcionamos", "atende", "atendemos", "chega", "volto", "trabalho", "tenho",
        "temos", "venho", "vem", "venha", "feriado",
    ]);

    private static readonly FrozenSet<string> Units = Set(
        ["hora", "horas", "minuto", "minutos", "dia", "dias", "mês", "meses", "ano", "anos", "real", "reais", "feira"]);

    private static readonly Rule[] Rules =
        [Spoken, Tag, Found, Possible, WillBe, Absent, Parents, Next, Wants, HasBeen, HasTo, ShortDay, Until];

    /// <summary>What a rule sees in the sentence, in lower case, at a place; null when it has nothing to change there.</summary>
    private delegate Change? Rule(string[] plain, int at);

    public static IReadOnlyList<string> Months { get; } =
    [
        "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro",
        "dezembro",
    ];

    public static FrozenSet<string> Days { get; } = Set([.. Weekdays, "feira", "sábado", "domingo"]);

    /// <summary>What comes before "achando", as in "não estou achando".</summary>
    public static FrozenSet<string> Being { get; } = Set(["estou", "está", "estamos", "estão", "estava", "estavam"]);

    public static List<string> Reword(List<string> words)
    {
        foreach (Rule rule in Rules)
        {
            words = Rewrite(words, rule);
        }

        string[] plain = LowerCase(words);
        List<string> reworded = new(words.Count + 2);
        for (int at = 0; at < words.Count; at++)
        {
            reworded.Add(words[at]);
            if (IsWeekday(plain, at))
            {
                reworded.Add(plain[at].EndsWith('s') ? "feiras" : "feira");
            }
        }

        return reworded;
    }

    private static List<string> Rewrite(List<string> words, Rule rule)
    {
        string[] plain = LowerCase(words);
        List<string> rewritten = new(words.Count);
        int at = 0;
        while (at < words.Count)
        {
            if (rule(plain, at) is not { } change)
            {
                rewritten.Add(words[at++]);
                continue;
            }

            string[] instead = change.Instead.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (instead.Length > 0 && char.IsUpper(words[at][0]))
            {
                instead[0] = char.ToUpperInvariant(instead[0][0]) + instead[0][1..];
            }

            rewritten.AddRange(instead);
            at += change.Size;
        }

        return rewritten;
    }

    /// <summary>
    /// "De 8 em 8 horas" is "a cada 8 horas", "a gente" is "nós", "num sei" is "não sei", "mal consigo" is "quase não consigo",
    /// "me vê um café" is "me dá um café", and "pois não" offers help, or says yes.
    /// </summary>
    private static Change? Spoken(string[] plain, int at)
    {
        (string after, string third) = (Word(plain, at + 1), Word(plain, at + 2));
        return plain[at] switch
        {
            "de" when third == "em" && IsNumber(after) && after == Word(plain, at + 3) => new Change(4, $"a cada {after}"),
            "a" when after == "gente" => new Change(2, "nós"),
            "a" when after == "pé" => new Change(2, "caminhando"),
            "num" when AfterNum.Contains(after) => new Change(1, "não"),
            "mal" when AfterHardly.Contains(after) && !Feeling.Contains(Word(plain, at - 1)) => new Change(1, "quase não"),
            "me" when after == "vê" && (IsNumber(third) || AskedFor.Contains(third)) => new Change(2, "me dá"),
            "pois" when after == "não" && third == "?" && End.Contains(Word(plain, at - 1)) => new Change(2, "posso ajudar"),
            "pois" when after == "não" && third != "?" && End.Contains(third) && Word(plain, at - 1) is "" or "." or "!" =>
                new Change(2, "sim"),
            "pera" when AfterPera.Contains(after) => new Change(1, "espera"),
            _ => null,
        };
    }

    /// <summary>
    /// "É aqui, né?" and "não está aqui, está?" ask what comes before, and "volte amanhã, tá?" ends with an "ok?".
    /// </summary>
    private static Change? Tag(string[] plain, int at)
    {
        (string word, string after, string third) = (plain[at], Word(plain, at + 1), Word(plain, at + 2));
        if (word == "," && third == "?" && after == "viu")
        {
            return new Change(3, string.Empty);
        }

        if (word == "," && third == "?" && after == "está")
        {
            return new Change(2, SentenceBefore(plain, at).Contains("está") ? string.Empty : ", ok");
        }

        if (word == "," && Tags.Contains(after) && End.Contains(third))
        {
            return new Change(2, string.Empty);
        }

        bool ends = word == "né" ? End.Contains(after) : after == "?";
        return ends && Tags.Contains(word) && !End.Contains(Word(plain, at - 1)) ? new Change(1, string.Empty) : null;
    }

    /// <summary>
    /// "Achei uma chave" finds it, and "achei o preço alto" is what somebody thinks. What one does not "acha" is lost.
    /// </summary>
    private static Change? Found(string[] plain, int at)
    {
        if (!Finding.TryGetValue(plain[at], out string? found))
        {
            return null;
        }

        int before = plain[at] == "achando" && Being.Contains(Word(plain, at - 1)) ? at - 2 : at - 1;
        if (plain[at] is "acho" or "achando" && Word(plain, before) != "não")
        {
            return null;
        }

        if (Things.Contains(Word(plain, at + 1)))
        {
            return Opinions.Contains(Word(plain, at + 2)) ? null : new Change(1, found);
        }

        int thing = at + 1;
        while (TheThings.Contains(Word(plain, thing)))
        {
            thing++;
        }

        return thing > at + 1 && !AfterThing.Contains(Word(plain, thing)) && AfterThing.Contains(Word(plain, thing + 1))
            ? new Change(1, found)
            : null;
    }

    /// <summary>
    /// "Dá para sair" and "tem como sair" are "pode sair", "não dá para eu sair" is "eu não posso sair", "não dá" is "não pode".
    /// </summary>
    private static Change? Possible(string[] plain, int at)
    {
        string no = plain[at] == "não" ? "não " : string.Empty;
        int verb = no.Length > 0 ? at + 1 : at;
        string will = Word(plain, verb) == "vai" && Word(plain, verb + 1) == "dar" ? "vai " : string.Empty;
        verb += will.Length > 0 ? 1 : 0;
        bool isAlone = AfterImpossible.Contains(Word(plain, verb + 1));
        if (no.Length > 0 && isAlone && Word(plain, verb) == (will.Length > 0 ? "dar" : "dá"))
        {
            return new Change(verb + 1 - at, no + will + (will.Length > 0 ? "poder" : "pode"));
        }

        FrozenDictionary<string, string>? ways = Word(plain, verb + 1) switch { "para" => Possibly, "como" => Somehow, _ => null };
        string? can = ways?.GetValueOrDefault(Word(plain, verb));
        if (can is null || (can == "poder" && will.Length == 0) || GivenTo.Contains(Word(plain, at - 1)))
        {
            return null;
        }

        string who = Word(plain, verb + 2);
        if (Doers.TryGetValue(who, out int? person) && Acts(plain, verb + 3))
        {
            can = person is { } one && will.Length == 0 ? OfPerson[can][one] : can;
            return new Change(verb + 3 - at, $"{(who == "mim" ? "eu" : who)} {no}{will}{can}");
        }

        return Acts(plain, verb + 2) ? new Change(verb + 2 - at, no + will + can) : null;
    }

    /// <summary>Whether a verb in the infinitive comes there: "sair", "me ajudar".</summary>
    private static bool Acts(string[] plain, int at)
    {
        string word = Word(plain, BeforeVerb.Contains(Word(plain, at)) ? at + 1 : at);
        return Infinitive().IsMatch(word) && !NotVerbs.Contains(word);
    }

    /// <summary>
    /// "Vou estar em casa amanhã" is "estou em casa amanhã", and "vou estar enviando" is "vou enviar". But "estou com" is also
    /// "tenho", and "vou estar com vocês" is not.
    /// </summary>
    private static Change? WillBe(string[] plain, int at)
    {
        string doing = Word(plain, at + 2);
        return !Later.TryGetValue(plain[at], out string? being) || Word(plain, at + 1) != "estar" || doing == "com" ? null
            : Doing().IsMatch(doing) ? new Change(3, $"{plain[at]} {doing[..^3]}r")
            : new Change(2, being);
    }

    /// <summary>
    /// "O gerente não está hoje" is "o gerente não está aqui hoje"; "mas não está" and "não, ele não está" answer something.
    /// </summary>
    private static Change? Absent(string[] plain, int at)
    {
        if (plain[at] is not ("está" or "estão" or "estava" or "estavam") || Word(plain, at - 1) != "não")
        {
            return null;
        }

        (string who, string after) = (Word(plain, at - 2), Word(plain, at + 1));
        bool saysWho = who.Length > 0 && char.IsLetter(who[0]) && !Nobody.Contains(who) && !SentenceBefore(plain, at - 1).Contains("não");
        bool isAll = AfterAbsent.Contains(after) || (after == "no" && Word(plain, at + 2) == "momento");
        return saysWho && isAll ? new Change(1, plain[at] + " aqui") : null;
    }

    /// <summary>"Meus pais" are two people. "Meu pais" lacks an accent, and "dia dos pais" has a sign of its own.</summary>
    private static Change? Parents(string[] plain, int at) =>
        plain[at] == "pais" && BeforeParents.Contains(Word(plain, at - 1)) && Word(plain, at - 2) != "dia"
            ? new Change(1, "pai mãe")
            : null;

    /// <summary>"No ano que vem" is "no próximo ano"; "o ônibus que vem" is not the next one.</summary>
    private static Change? Next(string[] plain, int at)
    {
        bool isWeekend = plain[at] is "fim" or "final" && Word(plain, at + 1) == "de" && Word(plain, at + 2) == "semana";
        int size = isWeekend ? 3 : Word(plain, at + 1) == "feira" ? 2 : 1;
        string? next = isWeekend ? "próximo" : Coming.GetValueOrDefault(plain[at]);
        return next is not null && Word(plain, at + size) == "que" && Word(plain, at + size + 1) == "vem"
            ? new Change(size + 2, $"{next} {string.Join(' ', plain, at, size)}")
            : null;
    }

    /// <summary>"Não estou a fim" is "não quero", and "está a fim de sair?" is "quer sair?".</summary>
    private static Change? Wants(string[] plain, int at) =>
        !Willing.TryGetValue(plain[at], out string? wants) || Word(plain, at + 1) != "a" || Word(plain, at + 2) != "fim" ? null
        : Word(plain, at + 3) != "de" ? new Change(3, wants)
        : Acts(plain, at + 4) ? new Change(4, wants)
        : null;

    /// <summary>"Ela tem estado ocupada" is "ela está ocupada"; "o país tem estado de emergência" has something.</summary>
    private static Change? HasBeen(string[] plain, int at)
    {
        FrozenDictionary<string, string>? been = Word(plain, at + 1) switch { "estado" => Staying, "sido" => Remaining, _ => null };
        string after = Word(plain, at + 2);
        return been?.GetValueOrDefault(plain[at]) is { } being && !End.Contains(after) && after is not ("de" or "do" or "da")
            ? new Change(2, being)
            : null;
    }

    /// <summary>"Tem que pagar" and "tem de pagar" are "precisa pagar"; "o que tem de comer?" asks what there is.</summary>
    private static Change? HasTo(string[] plain, int at)
    {
        string link = Word(plain, at + 1);
        bool isNeed = link == "que" || (link == "de" && Word(plain, at - 1) != "que");
        return isNeed && Needing.TryGetValue(plain[at], out string? needs) && Acts(plain, at + 2) ? new Change(2, needs) : null;
    }

    /// <summary>"Seg a sex" is "segunda a sexta"; "ter" alone is a verb.</summary>
    private static Change? ShortDay(string[] plain, int at)
    {
        bool isBesideADay = IsDay(Word(plain, at + 2)) && Joining.Contains(Word(plain, at + 1));
        isBesideADay |= IsDay(Word(plain, at - 2)) && Joining.Contains(Word(plain, at - 1));
        return isBesideADay && ShortDays.TryGetValue(plain[at], out string? day) ? new Change(1, day) : null;

        static bool IsDay(string word) => Days.Contains(word) || ShortDays.ContainsKey(word);
    }

    /// <summary>
    /// "Das 8 às 18", "de 2 a 3 dias" and "de segunda a sexta" go until something; "dia 5 às 10" and "2 a 1" do not.
    /// </summary>
    private static Change? Until(string[] plain, int at)
    {
        if (plain[at] is not ("a" or "à" or "às" or "ao"))
        {
            return null;
        }

        int left = at - 1;
        while (left > 0 && Units.Contains(plain[left]))
        {
            left--;
        }

        string first = Word(plain, left);
        string last = Word(plain, Word(plain, at + 1) == "dia" ? at + 2 : at + 1);
        string before = Word(plain, left - 1);
        bool until = !IsNumber(first) || !IsNumber(last)
            ? (Days.Contains(first) && Days.Contains(last)) || (Months.Contains(first) && Months.Contains(last))
            : plain[at] == "às" ? before is "das" or "da" or "de" || plain[at - 1] is "hora" or "horas" or "minutos"
            : IsLess(first, last) && before != "por";
        return until ? new Change(1, "até") : null;
    }

    /// <summary>"Na quinta às 19h" and "de segunda a sexta" are days; "a segunda via" and "a quinta vez" are not.</summary>
    private static bool IsWeekday(string[] plain, int at)
    {
        (string word, string before, string after) = (plain[at], Word(plain, at - 1), Word(plain, at + 1));
        string then = Word(plain, at + 2);
        if (!Weekdays.Contains(Singular(word)) || after is "feira" or "feiras" or "parte" or "partes" || (after == "de" && then == "final"))
        {
            return false;
        }

        if (word == "terça" || IsBesideADay(plain, at, 1) || IsBesideADay(plain, at, -1))
        {
            return true;
        }

        if ((after.Length > 0 && char.IsLetter(after[0]) && !AfterDay.Contains(after)) || OtherOrdinal().IsMatch(then))
        {
            return false;
        }

        if (before is "a" or "uma")
        {
            return after is "às" or "à" or "passada" || (after == "que" && then == "vem")
                || (after == "de" && then is "manhã" or "tarde" or "noite");
        }

        return !word.EndsWith('s') || before is "as" or "às" or "nas";
    }

    /// <summary>Whether the next day of a list is there: "segunda a sexta", "terça, quarta e na quinta".</summary>
    private static bool IsBesideADay(string[] plain, int at, int step)
    {
        bool isJoined = false;
        for (int far = 1; far <= 3; far++)
        {
            string word = Word(plain, at + (far * step));
            if (Days.Contains(Singular(word)))
            {
                return isJoined;
            }

            if (!Joining.Contains(word) && !BetweenDays.Contains(word))
            {
                return false;
            }

            isJoined |= Joining.Contains(word);
        }

        return false;
    }

    private static string Word(string[] plain, int at) => at >= 0 && at < plain.Length ? plain[at] : string.Empty;

    private static ReadOnlySpan<string> SentenceBefore(string[] plain, int at)
    {
        ReadOnlySpan<string> before = plain.AsSpan(0, at);
        return before[(before.LastIndexOfAny(".", "!", "?") + 1)..];
    }

    private static bool IsNumber(string word) => word.Length > 0 && char.IsAsciiDigit(word[0]);

    /// <summary>Of two numbers written with any quantity of digits.</summary>
    private static bool IsLess(string one, string other)
    {
        (one, other) = (one.TrimStart('0'), other.TrimStart('0'));
        return one.Length != other.Length ? one.Length < other.Length : string.CompareOrdinal(one, other) < 0;
    }

    private static string Singular(string word) => word.EndsWith('s') ? word[..^1] : word;

    private static string[] LowerCase(List<string> words) => [.. words.Select(static word => word.ToLowerInvariant())];

    private static FrozenSet<string> Set(string[] words) => words.ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^(\w+[aei]r|ir|pôr)$")]
    private static partial Regex Infinitive();

    [GeneratedRegex("[aei]ndo$")]
    private static partial Regex Doing();

    [GeneratedRegex(@"^(primeir|terceir|sétim|oitav|non|décim|últim)[oa]s?$")]
    private static partial Regex OtherOrdinal();

    /// <param name="Size">How many words go away.</param>
    /// <param name="Instead">The words that take their place.</param>
    private readonly record struct Change(int Size, string Instead);
}
