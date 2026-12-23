using System.Collections.Frozen;
using System.Text;

namespace SignBridge.Nlp;

/// <param name="Gloss">Name in the sign list, such as <c>QUERER</c>.</param>
/// <param name="Text">How it is written inside a Portuguese sentence, such as "querer", "água" or "Brasil".</param>
/// <param name="Spelled">It has no sign and was spelled with the hand, as names are.</param>
public sealed record LibrasWord(string Gloss, string Text, bool Spelled = false);

/// <summary>
/// Writes the signs of a sentence, in the order they were made, as simple Portuguese: <c>EU QUERER ÁGUA</c> becomes
/// "Eu quero água." Rules only. What they do not cover stays as signed, so the message never says more than the signs.
/// </summary>
public static class LibrasSentenceComposer
{
    private static readonly FrozenDictionary<string, (PortuguesePerson Person, string Text)> Subjects =
        new Dictionary<string, (PortuguesePerson, string)>(StringComparer.Ordinal)
        {
            ["EU"] = (PortuguesePerson.I, "eu"),
            ["VOCÊ"] = (PortuguesePerson.HeOrYou, "você"),
            ["ELE"] = (PortuguesePerson.HeOrYou, "ele"),
            ["ELA"] = (PortuguesePerson.HeOrYou, "ela"),
            ["NÓS"] = (PortuguesePerson.We, "nós"),
            ["NÓS_DOIS"] = (PortuguesePerson.We, "nós dois"),
            ["NÓS_TRÊS"] = (PortuguesePerson.We, "nós três"),
            ["NÓS_QUATRO"] = (PortuguesePerson.We, "nós quatro"),
            ["VOCÊS"] = (PortuguesePerson.They, "vocês"),
            ["ELES"] = (PortuguesePerson.They, "eles"),
            ["ELAS"] = (PortuguesePerson.They, "elas"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Questions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["O_QUE"] = "o que",
        ["QUEM"] = "quem",
        ["ONDE"] = "onde",
        ["AONDE"] = "aonde",
        ["QUANDO"] = "quando",
        ["QUANTO"] = "quanto",
        ["QUANTOS"] = "quantos",
        ["QUANTAS"] = "quantas",
        ["QUAL"] = "qual",
        ["COMO"] = "como",
        ["POR_QUE"] = "por que",
        ["QUE_HORA"] = "que horas",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Said before or after the sentence, separated by a comma.</summary>
    private static readonly FrozenSet<string> Courtesies = Set(
        "OI", "OLÁ", "BOM_DIA", "BOA_TARDE", "BOA_NOITE", "TCHAU", "OBRIGADO", "OBRIGADA", "POR_FAVOR", "DESCULPA",
        "COM_LICENÇA", "LICENÇA", "PARABÉNS", "SIM", "BEM_VINDO", "ATÉ_AMANHÃ", "DE_NADA", "TUDO_BEM");

    private static readonly FrozenSet<string> PastTimes = Set("ONTEM", "ANTEONTEM", "PASSADO", "ANO_PASSADO", "JÁ_FOI");
    private static readonly FrozenSet<string> FutureTimes = Set("AMANHÃ", "DEPOIS_DE_AMANHÃ", "FUTURO", "ANO_QUE_VEM");

    /// <summary>"Eu" and "fome" make "eu estou com fome".</summary>
    private static readonly FrozenSet<string> Felt = Set(
        "FOME", "SEDE", "DOR", "FEBRE", "MEDO", "FRIO", "CALOR", "SONO", "GRIPE", "TOSSE", "ENJOO", "VERGONHA", "SAUDADE",
        "RAIVA", "DÚVIDA", "DÚVIDAS", "PREGUIÇA", "DOR_CABEÇA", "DOR_DE_BARRIGA", "DOR_NO_PEITO", "PRESSA", "CIÚME");

    /// <summary>"Eu" and "doente" make "eu estou doente".</summary>
    private static readonly FrozenSet<string> Passing = Set(
        "DOENTE", "CANSADO", "TRISTE", "FELIZ", "NERVOSO", "PREOCUPADO", "ATRASADO", "GRÁVIDA", "CONFUSO", "SOZINHO", "BEM",
        "MAL", "PERDIDO", "OCUPADO", "PRONTO", "BRAVO", "ANSIOSO", "MELHOR", "PIOR", "TONTO", "ASSUSTADO", "CALMO", "AQUI",
        "LÁ", "ALI", "PERTO", "LONGE", "SATISFEITO", "DESEMPREGADO", "MACHUCADO");

    /// <summary>"Eu" and "surdo" make "eu sou surdo".</summary>
    private static readonly FrozenSet<string> Lasting = Set(
        "SURDO", "OUVINTE", "SURDO_CEGO", "CEGO", "SOLTEIRO", "CASADO", "DIVORCIADO", "VIÚVO", "PROFESSOR", "MÉDICO",
        "ENFERMEIRO", "ADVOGADO", "INTÉRPRETE", "ESTUDANTE", "ALUNO", "MOTORISTA", "DIRETOR", "AMIGO", "BONITO", "ALTO",
        "BRASILEIRO", "IDOSO", "JOVEM", "MÃE", "PAI", "FILHO", "FILHA", "IRMÃO", "IRMÃ", "MARIDO", "ESPOSA", "ALÉRGICO",
        "INTELIGENTE", "APOSENTADO", "BANCÁRIO", "PSICÓLOGO", "DENTISTA", "ENGENHEIRO", "GERENTE", "ATENDENTE", "POLICIAL");

    /// <summary>They stand for a thing already mentioned, so "ISSO MEU" is not "meu isso".</summary>
    private static readonly FrozenSet<string> Pointing = Set(
        "ISSO", "ISTO", "AQUILO", "ESTE", "ESSE", "AQUELE", "ESTA", "ESSA", "AQUELA", "QUALQUER", "TODO", "TODOS", "ALGUM",
        "OUTRO", "OUTRA", "NENHUM", "NINGUÉM", "ALGUÉM", "TUDO", "NADA");

    /// <summary>Words about when, where or how much. They do not take part in who does what.</summary>
    private static readonly FrozenSet<string> Adverbs = Set(
        "HOJE", "AGORA", "JÁ", "AINDA", "SÓ", "TAMBÉM", "SEMPRE", "NUNCA", "TALVEZ", "MUITO", "MAIS", "MENOS", "AQUI", "LÁ",
        "ALI", "DEPOIS", "ANTES", "LOGO", "DE_NOVO", "RÁPIDO", "DEVAGAR", "ONTEM", "ANTEONTEM", "PASSADO", "ANO_PASSADO",
        "JÁ_FOI", "AMANHÃ", "DEPOIS_DE_AMANHÃ", "FUTURO", "ANO_QUE_VEM", "ÀS_VEZES", "BREVE", "CEDO", "TARDE", "MANHÃ",
        "NOITE", "SE", "MAS", "PORQUE", "ENTÃO");

    /// <summary>Without a subject, these are about the person signing.</summary>
    private static readonly FrozenSet<string> AboutMe = Set(
        "querer", "precisar", "gostar", "sentir", "preferir", "desejar", "entender", "saber", "conseguir", "esquecer",
        "perder", "lembrar", "conhecer", "morar", "ter", "estar", "adorar", "odiar", "achar");

    /// <summary>Without a subject, these are about a thing or a fact.</summary>
    private static readonly FrozenSet<string> AboutIt = Set(
        "custar", "doer", "faltar", "funcionar", "demorar", "acontecer", "adiantar", "combinar", "chover", "existir",
        "valer", "ser", "começar", "terminar", "poder", "dever", "caber", "ficar");

    /// <summary>Told after they happened, unless a sign says when.</summary>
    private static readonly FrozenSet<string> AlreadyHappened = Set(
        "esquecer", "perder", "quebrar", "cair", "morrer", "nascer", "roubar", "desmaiar", "vomitar", "bater", "acontecer",
        "chegar");

    private static readonly FrozenDictionary<string, string> BeforeAnotherVerb =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["gostar"] = "de",
            ["parar"] = "de",
            ["terminar"] = "de",
            ["acabar"] = "de",
            ["esquecer"] = "de",
            ["lembrar"] = "de",
            ["desistir"] = "de",
            ["começar"] = "a",
            ["aprender"] = "a",
            ["ajudar"] = "a",
            ["ensinar"] = "a",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> BeforeANoun =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["precisar"] = "de",
            ["gostar"] = "de",
            ["depender"] = "de",
            ["desistir"] = "de",
            ["participar"] = "de",
            ["morar"] = "em",
            ["nascer"] = "em",
            ["trabalhar"] = "em",
            ["entrar"] = "em",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> DoneToThings = Set(
        "pagar", "comprar", "fazer", "trocar", "cancelar", "marcar", "pegar", "assinar", "receber", "retirar", "entregar",
        "enviar", "buscar", "procurar", "querer", "perder", "esquecer", "quebrar", "roubar", "tomar", "comer", "beber",
        "pedir", "vender", "mostrar", "imprimir", "copiar", "preencher", "consertar", "limpar", "usar");

    private static readonly FrozenSet<string> SaidToSomeone = Set(
        "dar", "perguntar", "enviar", "mostrar", "entregar", "explicar", "dizer", "contar", "pedir");

    private static readonly FrozenDictionary<string, (string Man, string Woman)> Owners =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["MEU"] = ("meu", "minha"),
            ["SEU"] = ("seu", "sua"),
            ["TEU"] = ("seu", "sua"),
            ["TUA"] = ("seu", "sua"),
            ["NOSSO"] = ("nosso", "nossa"),
            ["NOSSA"] = ("nosso", "nossa"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Feminine = Set(
        "mãe", "mulher", "mão", "foto", "chave", "carne", "pele", "febre", "fome", "sede", "dor", "flor", "noite", "tarde",
        "luz", "voz", "vez", "cor", "gripe", "tosse", "parte", "gente", "morte", "sorte", "ponte", "fonte", "rede", "nuvem",
        "ordem", "vacina", "irmã", "manhã", "lei", "televisão", "reunião", "mensagem", "viagem", "conta", "saúde", "ave",
        "árvore", "classe", "base", "fase", "frase", "chuva", "tv", "internet", "moto", "libras", "maçã", "lã", "avó");

    private static readonly FrozenSet<string> Masculine = Set(
        "dia", "problema", "mapa", "sistema", "programa", "telefonema", "tema", "clima", "cinema", "idioma", "poema",
        "planeta", "pijama", "drama", "trauma", "diploma", "sintoma", "aroma", "sofá", "motorista", "dentista", "chá",
        "atleta", "turista", "artista", "eletricista", "coração", "avião", "caminhão", "cartão", "pão", "feijão", "botão",
        "chão", "balcão", "portão", "irmão", "limão", "fogão", "violão", "leão", "cristão", "alemão", "verão", "macarrão",
        "sabão", "colchão", "órgão", "calção", "algodão", "pulmão", "patrão", "mamão", "melão", "papelão", "guarda");

    public static string Compose(IReadOnlyList<LibrasWord> signs)
    {
        ArgumentNullException.ThrowIfNull(signs);
        List<LibrasWord> left = [.. Unfold(signs)];
        List<string> before = [];
        while (left.Count > 0 && Courtesies.Contains(left[0].Gloss))
        {
            before.Add(left[0].Text);
            left.RemoveAt(0);
        }

        List<string> after = [];
        while (left.Count > 0 && Courtesies.Contains(left[^1].Gloss))
        {
            after.Insert(0, left[^1].Text);
            left.RemoveAt(left.Count - 1);
        }

        (string sentence, bool asks) = left.Count > 0 ? Clause(left) : ("", false);
        string text = string.Join(", ", before.Append(sentence).Concat(after).Where(static part => part.Length > 0));
        if (text.Length == 0)
        {
            return "";
        }

        string last = text[^1] is '.' or '!' or '?' ? "" : asks ? "?" : ".";
        return char.ToUpperInvariant(text[0]) + text[1..] + last;
    }

    /// <summary>One entry per word: <c>QUERER_NÃO</c>, <c>NUNCA_VER</c> and <c>1S_AJUDAR_2S</c> are several.</summary>
    private static IEnumerable<LibrasWord> Unfold(IEnumerable<LibrasWord> signs)
    {
        foreach (LibrasWord sign in signs)
        {
            string[] parts = sign.Gloss.Split('_');
            if (parts is ["1S" or "2S", _, "1S" or "2S"])
            {
                string verb = parts[1].ToLowerInvariant();
                yield return parts[0] == "1S" ? new("EU", "eu") : new("VOCÊ", "você");
                if (parts[2] == "1S")
                {
                    yield return new("ME", "me");
                }

                yield return new(parts[1], verb);
                if (parts[2] == "2S")
                {
                    yield return new("PARA_VOCÊ", verb is "dar" or "perguntar" ? "para você" : "você");
                }
            }
            else if (parts is ["NÃO" or "NUNCA", _] or [_, "NÃO"])
            {
                (string no, string other) = parts[1] == "NÃO" ? (parts[1], parts[0]) : (parts[0], parts[1]);
                yield return new(no, no.ToLowerInvariant());
                yield return new(other, other.ToLowerInvariant());
            }
            else
            {
                yield return sign;
            }
        }
    }

    private static (string Text, bool Asks) Clause(List<LibrasWord> signs)
    {
        AskTheTime(signs);
        string question = "";
        if (signs.FindIndex(static sign => Questions.ContainsKey(sign.Gloss)) is >= 0 and int asked)
        {
            question = Questions[signs[asked].Gloss];
            signs.RemoveAt(asked);
            if (ShortQuestion(question, signs) is { } known)
            {
                return (known, true);
            }
        }

        PutOwnersFirst(signs);
        PutTheThingAfterTheVerb(signs);
        var clause = new ClauseWriter(signs, question.Length > 0);
        string body = clause.Write();
        return (question.Length > 0 ? $"{question} {body}".TrimEnd() : body, question.Length > 0 || clause.Asks);
    }

    /// <summary>"HORA QUAL" asks for the time.</summary>
    private static void AskTheTime(List<LibrasWord> signs)
    {
        int hour = signs.FindIndex(static sign => sign.Gloss is "HORA" or "HORAS");
        int which = signs.FindIndex(static sign => sign.Gloss is "QUAL" or "QUANTO" or "QUANTAS");
        if (hour >= 0 && which >= 0 && Math.Abs(hour - which) == 1)
        {
            signs[Math.Min(hour, which)] = new LibrasWord("QUE_HORA", "que horas");
            signs.RemoveAt(Math.Max(hour, which));
        }
    }

    /// <summary>"CONTA PAGAR" is about paying the bill, not about what the bill does.</summary>
    private static void PutTheThingAfterTheVerb(List<LibrasWord> signs)
    {
        if (signs is [var thing, var verb, ..] && IsNoun(thing) && !thing.Spelled && !Lasting.Contains(thing.Gloss)
            && DoneToThings.Contains(verb.Text))
        {
            (signs[0], signs[1]) = (verb, thing);
        }
    }

    /// <summary>"NOME VOCÊ QUAL", "ONDE BANHEIRO" and "QUANTO CUSTAR", asked without a verb of their own.</summary>
    private static string? ShortQuestion(string question, List<LibrasWord> signs)
    {
        PutOwnersFirst(signs);
        switch (question)
        {
            case "que horas" when signs.Count == 0:
                return "que horas são";
            case "qual" when signs is [{ Gloss: "VOCÊ" or "SEU" }, { Gloss: "NOME" }] or [{ Gloss: "NOME" }, { Gloss: "VOCÊ" }]:
                return "qual é o seu nome";
            case "quem" when signs is [var only] && Subjects.TryGetValue(only.Gloss, out var subject):
                return $"quem {PortugueseVerb.Conjugate("ser", subject.Person, PortugueseTense.Present)} {subject.Text}";
        }

        if (signs.Count is 0 or > 3 || signs.Any(static sign => IsVerb(sign) || Subjects.ContainsKey(sign.Gloss)))
        {
            return null;
        }

        string thing = string.Join(' ', signs.Select(static sign => sign.Text));
        bool owned = Owners.ContainsKey(signs[0].Gloss);
        bool feminine = IsFeminine(signs[owned && signs.Count > 1 ? 1 : 0].Text);
        string article = TakesNoArticle(signs[0]) ? "" : feminine ? "a " : "o ";
        return question switch
        {
            "onde" => owned ? $"onde está {thing}" : $"onde fica {article}{thing}",
            "qual" => $"qual é {article}{thing}",
            "quanto" or "quantos" or "quantas" => $"{(feminine ? "quantas" : "quantos")} {thing}",
            _ => null,
        };
    }

    /// <summary>"NOME MEU" and "MEU NOME" are the same, and the owner agrees with what is owned.</summary>
    private static void PutOwnersFirst(List<LibrasWord> signs)
    {
        for (int i = 0; i + 1 < signs.Count; i++)
        {
            if (signs[i + 1].Gloss == "NOME" && signs[i].Gloss is "EU" or "VOCÊ")
            {
                signs[i] = signs[i].Gloss == "EU" ? new("MEU", "meu") : new("SEU", "seu"); // "EU NOME ANA"
            }
        }

        for (int i = 0; i < signs.Count; i++)
        {
            if (!Owners.TryGetValue(signs[i].Gloss, out var owner))
            {
                continue;
            }

            bool beforeNoun = i + 1 < signs.Count && IsOwned(signs[i + 1]);
            if (i > 0 && (signs[i - 1].Gloss == "NOME" || (!beforeNoun && IsOwned(signs[i - 1]))))
            {
                (signs[i - 1], signs[i]) = (signs[i], signs[i - 1]);
                signs[i - 1] = signs[i - 1] with { Text = IsFeminine(signs[i].Text) ? owner.Woman : owner.Man };
            }
            else
            {
                signs[i] = signs[i] with { Text = beforeNoun && IsFeminine(signs[i + 1].Text) ? owner.Woman : owner.Man };
                i++;
            }
        }
    }

    /// <summary>Walks the signs once, deciding for each verb who does it and when.</summary>
    private sealed class ClauseWriter(List<LibrasWord> signs, bool asked)
    {
        private readonly bool _past = signs.Any(static sign => PastTimes.Contains(sign.Gloss));
        private readonly bool _future = signs.Any(static sign => FutureTimes.Contains(sign.Gloss));
        private readonly bool _already = signs.Any(static sign => sign.Gloss == "JÁ");
        private readonly List<string> _words = [];
        private PortuguesePerson? _who; // the subject whose verb has not come yet
        private string? _verb; // the verb the next word may depend on
        private int _verbAt = -1; // where the last conjugated verb is, for a "não" signed after it
        private bool _conjugated;

        /// <summary>It is a question even without a question word: "PODER AJUDAR".</summary>
        public bool Asks { get; private set; }

        public string Write()
        {
            for (int i = 0; i < signs.Count; i++)
            {
                LibrasWord sign = signs[i];
                LibrasWord? next = i + 1 < signs.Count ? signs[i + 1] : null;
                if (Subjects.TryGetValue(sign.Gloss, out var subject))
                {
                    WriteSubject(subject.Person, subject.Text, next);
                }
                else if (sign.Gloss == "NÃO")
                {
                    WriteNot(next);
                }
                else if (sign.Gloss == "ME")
                {
                    _words.Add("me");
                }
                else if (IsVerb(sign) && !(i > 0 && Owners.ContainsKey(signs[i - 1].Gloss)))
                {
                    WriteVerb(sign.Text, next);
                }
                else
                {
                    WriteOther(sign);
                    if (sign.Gloss == "DOR" && next is not null && Pain(next.Text) is { } place)
                    {
                        _words.Add(place);
                        i++;
                    }
                }
            }

            return string.Join(' ', _words);
        }

        private void WriteSubject(PortuguesePerson person, string text, LibrasWord? next)
        {
            if (_verb is not null && !(next is not null && (IsVerb(next) || next.Gloss == "NÃO")))
            {
                _words.AddRange(AsObject(_verb, text));
                _verb = null;
                return;
            }

            _who = person;
            _verb = null;
            _conjugated = false;
            _words.Add(text);
        }

        private void WriteNot(LibrasWord? next)
        {
            // "EU QUERER NÃO" is "eu não quero".
            bool afterVerb = _verbAt >= 0 && !(next is not null && IsVerb(next)) && !_words.Contains("não");
            _words.Insert(afterVerb ? _verbAt : _words.Count, "não");
        }

        private void WriteVerb(string infinitive, LibrasWord? next)
        {
            if (_conjugated)
            {
                WriteSecondVerb(infinitive, next);
                return;
            }

            bool me = _words.Count > 0 && _words[^1] == "me";
            bool happened = AlreadyHappened.Contains(infinitive);
            PortuguesePerson? who = _who
                ?? (AboutMe.Contains(infinitive) ? PortuguesePerson.I
                    : AboutIt.Contains(infinitive) || happened || signs.Take(_words.Count).Any(IsNoun) ? PortuguesePerson.HeOrYou
                    : _already ? PortuguesePerson.I
                    : null);
            bool already = _already && !AboutMe.Contains(infinitive) && !AboutIt.Contains(infinitive); // "já paguei", "já sei"
            PortugueseTense tense = _future ? PortugueseTense.Future
                : _past || already || (!asked && happened) ? PortugueseTense.Past
                : PortugueseTense.Present;
            Asks |= infinitive == "poder" && _who is null && _words.Count == 0;
            _verbAt = me ? _words.Count - 1 : _words.Count;
            if (_verbAt > 0 && _words[_verbAt - 1] == "não")
            {
                _verbAt--;
            }

            _words.Add(who is { } person ? PortugueseVerb.Conjugate(infinitive, person, tense) : infinitive);
            _verb = infinitive;
            _conjugated = true;
            _who = null;
        }

        private void WriteSecondVerb(string infinitive, LibrasWord? next)
        {
            if (infinitive == "ajudar" && next is null && _verb is "precisar" or "querer")
            {
                _words.Add(_verb == "precisar" ? "de ajuda" : "ajuda");
                return;
            }

            if (_verb is not null && BeforeAnotherVerb.TryGetValue(_verb, out string? link))
            {
                _words.Add(link);
            }

            _words.Add(infinitive);
            _verb = infinitive;
        }

        private void WriteOther(LibrasWord sign)
        {
            if (Linking(sign.Gloss) is { } linking && !_conjugated
                && (_who is not null || (signs.Any(static s => Owners.ContainsKey(s.Gloss)) && signs[^1] == sign && signs.Count > 2)))
            {
                _verbAt = _words.Count;
                _words.Add(PortugueseVerb.Conjugate(
                    linking.Verb, _who ?? PortuguesePerson.HeOrYou, _past ? PortugueseTense.Past : PortugueseTense.Present));
                _words.Add(linking.With);
                _conjugated = true;
            }
            else if (_words.Count == 2 && _words[1] == "nome" && Owners.ContainsKey(signs[0].Gloss))
            {
                _words.Add("é"); // "MEU NOME ANA"
            }
            else if (_verb is not null && IsNoun(sign))
            {
                _words.Add(Between(_verb, sign));
            }

            _words.Add(sign.Text);
            _words.RemoveAll(static word => word.Length == 0);
            if (!Adverbs.Contains(sign.Gloss))
            {
                _verb = null;
                _who = null;
            }
        }
    }

    private static bool IsOwned(LibrasWord sign) => IsNoun(sign) && !Pointing.Contains(sign.Gloss);

    private static (string Verb, string With)? Linking(string gloss) =>
        Felt.Contains(gloss) ? ("estar", "com")
        : Passing.Contains(gloss) ? ("estar", "")
        : Lasting.Contains(gloss) ? ("ser", "")
        : null;

    /// <summary>What goes between a verb and the noun after it.</summary>
    private static string Between(string verb, LibrasWord noun)
    {
        string article = TakesNoArticle(noun) ? "" : IsFeminine(noun.Text) ? " a" : " o";
        return verb switch
        {
            "ir" or "voltar" => noun.Gloss == "CASA" ? "para" : "para" + article,
            "falar" or "conversar" when noun.Spelled || Lasting.Contains(noun.Gloss) => "com" + article,
            "esquecer" or "perder" or "quebrar" => article.TrimStart(),
            _ => BeforeANoun.GetValueOrDefault(verb, ""),
        };
    }

    private static string[] AsObject(string verb, string pronoun)
    {
        if (verb is "precisar" or "gostar" or "lembrar" or "esquecer")
        {
            return pronoun switch
            {
                "eu" => ["de mim"],
                "ele" or "ela" or "eles" or "elas" => ["d" + pronoun],
                _ => ["de", pronoun],
            };
        }

        if (verb is "falar" or "conversar")
        {
            return pronoun == "eu" ? ["comigo"] : ["com", pronoun];
        }

        return SaidToSomeone.Contains(verb) ? ["para", pronoun == "eu" ? "mim" : pronoun] : [pronoun];
    }

    private static string? Pain(string place) => place switch
    {
        "cabeça" or "barriga" or "dente" or "garganta" or "ouvido" or "estômago" => $"de {place}",
        "costas" => "nas costas",
        "peito" or "braço" or "pescoço" or "joelho" or "pé" or "olho" or "corpo" => $"no {place}",
        "perna" or "mão" or "coluna" => $"na {place}",
        _ => null,
    };

    /// <summary>The list writes TRABALHO as "trabalhar": it is one sign for the work and for working.</summary>
    private static bool IsVerb(LibrasWord sign) => !sign.Spelled && PortugueseVerb.IsInfinitive(sign.Text);

    private static bool TakesNoArticle(LibrasWord noun) => noun.Spelled || Pointing.Contains(noun.Gloss);

    private static bool IsNoun(LibrasWord sign) =>
        !IsVerb(sign) && !Subjects.ContainsKey(sign.Gloss) && !Questions.ContainsKey(sign.Gloss)
        && !Owners.ContainsKey(sign.Gloss) && !Passing.Contains(sign.Gloss) && !Adverbs.Contains(sign.Gloss)
        && sign.Gloss is not "NÃO" and not "ME" and not "PARA_VOCÊ";

    private static bool IsFeminine(string noun)
    {
        string first = noun.Split(' ')[0].ToLowerInvariant();
        return Feminine.Contains(first)
            || (!Masculine.Contains(first)
                && (first.EndsWith('a') || first.EndsWith("ção", StringComparison.Ordinal)
                    || first.EndsWith("são", StringComparison.Ordinal) || first.EndsWith("dade", StringComparison.Ordinal)
                    || first.EndsWith("gem", StringComparison.Ordinal)));
    }

    private static FrozenSet<string> Set(params string[] values) => values.ToFrozenSet(StringComparer.Ordinal);
}
