using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// Puts the words of one clause in the order of Portuguese, and joins the ones that work as one. Libras often says the
/// thing first ("CARTÃO EU PERDER"), the owner after what is owned ("NOME MEU") and how much at the end ("CANSADO MUITO").
/// </summary>
internal static class SignWordOrder
{
    /// <summary>After an owner, the sign of an action names the thing: "meu trabalho".</summary>
    private static readonly FrozenDictionary<string, string> Named = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ajudar"] = "ajuda",
        ["almoçar"] = "almoço",
        ["apoiar"] = "apoio",
        ["assinar"] = "assinatura",
        ["atender"] = "atendimento",
        ["cadastrar"] = "cadastro",
        ["casar"] = "casamento",
        ["comer"] = "comida",
        ["comprar"] = "compra",
        ["consultar"] = "consulta",
        ["contratar"] = "contrato",
        ["conversar"] = "conversa",
        ["cirurgiar"] = "cirurgia",
        ["desejar"] = "desejo",
        ["desenhar"] = "desenho",
        ["encomendar"] = "encomenda",
        ["entrevistar"] = "entrevista",
        ["errar"] = "erro",
        ["estudar"] = "estudo",
        ["inscrever"] = "inscrição",
        ["jantar"] = "jantar",
        ["lembrar"] = "lembrança",
        ["matricular"] = "matrícula",
        ["mudar"] = "mudança",
        ["nascer"] = "nascimento",
        ["operar"] = "operação",
        ["pagar"] = "pagamento",
        ["pedir"] = "pedido",
        ["pensar"] = "pensamento",
        ["perguntar"] = "pergunta",
        ["reclamar"] = "reclamação",
        ["reservar"] = "reserva",
        ["responder"] = "resposta",
        ["sentir"] = "sentimento",
        ["sonhar"] = "sonho",
        ["trabalhar"] = "trabalho",
        ["tratar"] = "tratamento",
        ["vacinar"] = "vacina",
        ["viajar"] = "viagem",
        ["votar"] = "voto",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>They are done to a thing, so the action after them is one: "marcar consulta".</summary>
    private static readonly FrozenSet<string> DoneToAnAction = Set(
        "procurar perder achar encontrar arrumar ter marcar desmarcar remarcar agendar fazer pagar receber cancelar confirmar");

    private static readonly FrozenSet<string> ForHelp = Set("precisar querer pedir procurar receber");

    /// <summary>"Gosto muito de pizza", and not "gosto de muita pizza".</summary>
    private static readonly FrozenSet<string> DoneMuch = Set("gostar amar adorar odiar querer precisar agradecer desejar");

    /// <summary>"Conta" and "água" make "conta de água".</summary>
    private static readonly FrozenSet<string> TakesDe = Set(
        "conta falta número data horário hora copo garrafa pacote comprovante cópia foto exame resultado recibo boleto aula curso "
        + "prova professor professora intérprete livro certidão senha chave vaga fila nome endereço telefone lista tipo");

    /// <summary>What a professional does or signs: "consulta médica", "suporte técnico", but "casa do médico".</summary>
    private static readonly FrozenSet<string> OfAProfession = Set(
        "ação agência apoio área assistência atendimento atestado atividade base boletim carreira conhecimento consulta conta "
        + "cooperação curso dado deficiência diário documento educação elemento empréstimo ensino equipe escola esforço exame "
        + "exercício extrato feriado formação igreja inquérito justiça laudo língua norma nota ocorrência operação parecer "
        + "perícia plano problema produto reação receita regime relatório serviço site substância suporte termo tratamento visita");

    /// <summary>"Remédio" and "dor" make "remédio para dor".</summary>
    private static readonly FrozenDictionary<string, string> BeforeAnIllness = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["para"] = "remédio pomada xarope injeção tratamento chá",
        ["contra"] = "vacina",
        ["de"] = "exame teste sintoma crise caso diagnóstico consulta",
    }.SelectMany(static group => group.Value.Split(' ').Select(word => (word, group.Key)))
        .ToFrozenDictionary(static pair => pair.word, static pair => pair.Key, StringComparer.Ordinal);

    /// <summary>Somebody is helped, called or waited for, so a person right before the verb may receive it.</summary>
    private static readonly FrozenSet<string> DoneToSomebody = Set(
        "ajudar procurar chamar querer precisar ver visitar conhecer esperar encontrar amar gostar respeitar contratar buscar "
        + "avisar cuidar abraçar beijar odiar convidar acompanhar atender");

    /// <summary>Somebody signed next to who does these does them too: "Tom e eu viajamos".</summary>
    private static readonly FrozenSet<string> DoneTogether = Set(
        "viajar ir vir sair voltar chegar morar trabalhar estudar jantar almoçar comer brincar jogar dormir andar casar");

    /// <summary>With these, somebody of the family is more often the one it is done to: "EU FILHO TER".</summary>
    private static readonly FrozenSet<string> DoneToRelatives = Set(
        "ter levar trazer deixar perder ajudar procurar chamar querer precisar ver visitar conhecer esperar encontrar amar buscar "
        + "avisar cuidar abraçar beijar convidar acompanhar");

    /// <summary>They go between the subject and the verb: "eu já paguei".</summary>
    private static readonly FrozenSet<string> AfterTheSubject = Set("já ainda sempre nunca também só");

    private static readonly FrozenSet<string> Weekdays = Set(
        "domingo segunda-feira terça-feira quarta-feira quinta-feira sexta-feira sábado");

    private static readonly FrozenSet<string> TimeUnits = Set(
        "semana mês ano dia século hora minuto manhã tarde noite madrugada domingo segunda-feira terça-feira quarta-feira "
        + "quinta-feira sexta-feira sábado");

    /// <summary>These still take an article: "no quinto andar".</summary>
    private static readonly FrozenSet<string> InOrder = Set(
        "primeiro segundo terceiro quinto sexto sétimo oitavo nono décimo penúltimo último próximo");

    private static readonly FrozenSet<string> Pointing = Set("este esse aquele outro último próximo primeiro");

    /// <summary>"Cheguei às 3 horas", but "esperei 3 horas".</summary>
    private static readonly FrozenSet<string> AtAnHour = Set(
        "chegar sair ir vir voltar entrar acordar dormir começar terminar abrir fechar marcar almoçar jantar viajar encontrar");

    /// <summary>A number after one of these tells which one: "sala 3", "dia 25".</summary>
    private static readonly FrozenSet<string> Numbered = Set(
        "sala quarto andar número página senha mesa guichê caixa ônibus rua bloco apartamento capítulo série turma fila porta "
        + "portão grupo nível etapa fase linha questão artigo lei parágrafo loja vaga");

    /// <summary>Asked about somebody without a verb: "qual é o seu nome".</summary>
    private static readonly FrozenSet<string> AboutSomebody = Set("nome sinal idade aniversário endereço profissão telefone");

    /// <summary>"Eu penso no futuro" is not about when.</summary>
    private static readonly FrozenSet<string> AboutATime = Set("pensar sonhar planejar falar conversar gostar imaginar lembrar esquecer");

    public static void Arrange(List<SignWord> words, string question)
    {
        Homes(words, question);
        Relatives(words);
        Owners(words, question);
        Durations(words);
        Degrees(words);
        Descriptions(words);
        Parts(words);
        Company(words);
        PeopleInsideTheVerb(words);
        Receivers(words);
        ThingsAfterTheVerb(words);
        Subjects(words);
    }

    /// <summary>"ESSE SÁBADO", "DIA 25" and "SÁBADO" say when. With a verb they take a preposition: "eu viajo no sábado".</summary>
    private static void Days(List<SignWord> words)
    {
        bool verb = words.Exists(static word => word.Role is SignRole.Action or SignRole.Quality or SignRole.Subject);
        for (int i = words.Count - 1; i >= 0; i--)
        {
            SignWord word = words[i];
            SignWord? next = i + 1 < words.Count ? words[i + 1] : null;
            bool after = i > 0 && words[i - 1].Role is SignRole.BeforeANoun or SignRole.Which or SignRole.Owner;
            if (NearTime(words, i) is { } near)
            {
                words[i] = verb && !after ? new(SignRole.Adverb, PortugueseVerbLinks.At(near.Time)) : near.Time;
                words.RemoveRange(i + 1, near.Signs - 1);
            }
            else if (word.Role == SignRole.Which && next is not null && TimeUnits.Contains(next.Text) && !SignWordReader.IsNumber(word.Text)
                && word.Head is "este" or "esse" or "aquele" or "todo" or "outro" or "cada")
            {
                bool feminine = PortugueseAgreement.IsFeminine(next.Text);
                words[i] = new(SignRole.Adverb, $"{PortugueseAgreement.Agree(word.Head, feminine, plural: false)} {next.Text}");
                words.RemoveAt(i + 1);
            }
            else if (word is { Role: SignRole.Thing, Text: "dia" or "ano" } && next is { Role: SignRole.Which }
                && next.Text.All(char.IsAsciiDigit) && (word.Text == "dia" || next.Text.Length == 4))
            {
                string when = $"{word.Text} {next.Text}";
                words[i] = verb && !after ? new(SignRole.Adverb, word.Text == "dia" ? $"no {when}" : $"em {next.Text}")
                    : word with { Text = when };
                words.RemoveAt(i + 1);
            }
            else if (verb && !after && When(word.Text) is { } day)
            {
                words[i] = new(SignRole.Adverb, day);
                if (i > 0 && words[i - 1].Text == "mês")
                {
                    words.RemoveAt(--i); // "MÊS JANEIRO"
                }
            }
        }
    }

    /// <summary>"PRÓXIMA SEMANA" and "SEMANA PRÓXIMA" are "próxima semana", and "ÚLTIMO 3 MÊS" is "últimos 3 meses".</summary>
    private static (SignWord Time, int Signs)? NearTime(List<SignWord> words, int i)
    {
        SignWord? Unit(int at) => at < words.Count && words[at].Role is SignRole.Thing or SignRole.Adverb && TimeUnits.Contains(words[at].Text)
            ? SignWord.Noun(SignRole.Thing, words[at].Text)
            : null;
        bool Near(int at) => at < words.Count && words[at] is { Role: SignRole.Which, Head: "próximo" or "último" };
        if (Near(i) && Unit(i + 1) is { } unit)
        {
            return (Join(words[i], unit), 2);
        }

        if (Near(i) && words.Count > i + 1 && words[i + 1].Role == SignRole.Which && Unit(i + 2) is { } counted)
        {
            return (Join(words[i], Join(words[i + 1], counted) with { Determined = false }), 3);
        }

        return Unit(i) is { } first && Near(i + 1) ? (Join(words[i + 1], first), 2) : null;
    }

    private static string? When(string text) =>
        Weekdays.Contains(text) ? $"{(PortugueseAgreement.IsFeminine(text) ? "na" : "no")} {text}"
        : PortugueseWords.Months.Contains(text) ? $"em {text}"
        : text switch
        {
            "manhã" or "madrugada" => $"de {text}",
            "tarde" or "noite" => $"à {text}",
            "fim de semana" => "no fim de semana",
            _ => null,
        };

    /// <summary>"SEMANA PASSADO" is "semana passada". Alone, "futuro" and "passado" only say when, and become the tense.</summary>
    public static (bool Past, bool Future, bool OnlyInTheVerb) Times(List<SignWord> words)
    {
        bool past = false;
        bool future = false;
        bool onlyInTheVerb = false;
        for (int i = words.Count - 1; i >= 0; i--)
        {
            string text = words[i].Text;
            if (words[i].Role == SignRole.Adverb && text is "passado" or "futuro")
            {
                SignWord? before = i > 0 ? words[i - 1] : null;
                if (before is { Role: SignRole.Thing or SignRole.Adverb } && TimeUnits.Contains(before.Text))
                {
                    string when = text == "futuro" ? "que vem" : PortugueseAgreement.IsFeminine(before.Text) ? "passada" : "passado";
                    words[i - 1] = new(SignRole.Adverb, $"{before.Text} {when}");
                    words.RemoveAt(i);
                }
                else if (before is { Role: SignRole.Action } && AboutATime.Contains(before.Text))
                {
                    words[i] = SignWord.Noun(SignRole.Thing, text);
                    continue;
                }
                else if (words.Exists(static word => word.Role is SignRole.Action or SignRole.Quality))
                {
                    words.RemoveAt(i);
                    onlyInTheVerb = true;
                }

                past |= text == "passado";
                future |= text == "futuro";
            }
            else if (NearTime(words, i) is { } near)
            {
                past |= near.Time.Text.StartsWith("últim", StringComparison.Ordinal);
                future |= near.Time.Text.StartsWith("próxim", StringComparison.Ordinal);
            }
            else if (words[i].Role == SignRole.Adverb)
            {
                bool since = i > 0 && words[i - 1].Role == SignRole.BeforeANoun; // "desde ontem"
                past |= !since
                    && (text is "ontem" or "anteontem" or "já foi" or "faz tempo" || text.EndsWith(" passado", StringComparison.Ordinal));
                future |= text is "amanhã" or "depois de amanhã" or "em breve" or "mais tarde"
                    || text.EndsWith("que vem", StringComparison.Ordinal);
            }
        }

        Days(words);
        return (past, future, onlyInTheVerb);
    }

    /// <summary>The house is also the sign for living somewhere: "EU CASA BRASIL". With nothing more it is being at home.</summary>
    private static void Homes(List<SignWord> words, string question)
    {
        int home = words.FindIndex(static word => word is { Role: SignRole.Thing, Text: "casa" });
        if (home < 0 || words.Exists(static word => word.Role == SignRole.Action))
        {
            return;
        }

        int who = words[..home].FindLastIndex(static word => word.Role is not (SignRole.Not or SignRole.Adverb));
        SignWord[] after = [.. words.Skip(home + 1).Where(static word => word.Role != SignRole.Adverb)];
        if (after.Length == 0 && who > 0 && words[who].Role == SignRole.Subject && words[who - 1].Role == SignRole.Name)
        {
            after = [words[who - 1]]; // "SALVADOR EU CASA"
            words.Insert(home + 1, words[who - 1]);
            words.RemoveAt(--who);
            home--;
        }

        bool somebody = who < 0 ? question == "quem" : words[who] is { Role: SignRole.Subject or SignRole.Person or SignRole.Name };
        bool somewhere = after.Length > 0
            ? after.Any(static word => PortugueseWords.Where.Contains(word.Text))
                || after.FirstOrDefault(static word => word.IsNoun) is { IsPlace: true } or { Role: SignRole.Name }
            : question is "onde";
        if (somebody && somewhere)
        {
            words[home] = new(SignRole.Action, "morar");
        }
    }

    /// <summary>"EU MÃE DOENTE" is about my mother.</summary>
    private static void Relatives(List<SignWord> words)
    {
        for (int i = 0; i + 2 < words.Count; i++)
        {
            int next = words.FindIndex(i + 1, static word => word.Role != SignRole.Which); // "EU 2 FILHO DOENTE"
            int after = next < 0 ? -1 : words.FindIndex(next + 1, static word => word.Role != SignRole.Which);
            if (after > 0 && words[i] is { Role: SignRole.Subject, Inside: false, Text: "eu" or "você" or "nós" } owner
                && words[next] is { IsNoun: true, Determined: false } relative && PortugueseWords.Relatives.Contains(relative.Text)
                && (words[after].Role is SignRole.Quality or SignRole.Person
                    || (words[after].Role == SignRole.Action && !DoneToRelatives.Contains(words[after].Text))))
            {
                words[i] = new(SignRole.Owner, owner.Text switch { "eu" => "meu", "você" => "seu", _ => "nosso" });
            }
        }
    }

    /// <summary>"EU VIAJAR 5 DIA" says for how long, and "EU CHEGAR 3 HORA" says when.</summary>
    private static void Durations(List<SignWord> words)
    {
        for (int i = 1; i < words.Count; i++)
        {
            SignWord? verb = words.Take(i).LastOrDefault(static word => word.Role == SignRole.Action);
            string number = words[i].Text.Split(' ')[0];
            if (words[i] is not { Role: SignRole.Thing, Determined: true, Head: "dia" or "semana" or "mês" or "ano" or "hora" or "minuto" }
                || verb is null or { Text: "precisar" or "gostar" } || !(SignWordReader.IsNumber(number) || number is "dois" or "duas"))
            {
                continue;
            }

            bool at = words[i].Head == "hora" && AtAnHour.Contains(verb.Text);
            string article = at ? number is "1" or "uma" ? "à " : "às " : "";
            words[i] = new(SignRole.Adverb, article + words[i].Text);
        }
    }

    /// <summary>"NOME MEU" is "meu nome", "FILHO DOIS" is "dois filhos", and what stands alone points at a thing.</summary>
    private static void Owners(List<SignWord> words, string question)
    {
        // "EU CONSULTA QUANDO" asks about my appointment, and "EU DÍVIDA QUANTO" about my debt.
        bool mine = question is "onde" or "quando" or "qual" or "cadê"
            || (question == "quanto" && words.Count > 1 && LibrasQuestion.IsAPrice(words[1]));
        if (mine && words is [{ Role: SignRole.Subject, Text: "eu" or "você" } asker, _, ..]
            && words.Skip(1).All(static word => word.Role is SignRole.Thing or SignRole.Which) && !words[^1].IsPlace)
        {
            words[0] = new(SignRole.Owner, asker.Text == "eu" ? "meu" : "seu");
        }

        for (int i = 0; i + 1 < words.Count; i++)
        {
            // "EU NOME ANA" and "NOME VOCÊ QUAL".
            (int who, int what) = words[i].Role == SignRole.Subject ? (i, i + 1) : (i + 1, i);
            bool verbless = words[i].Role == SignRole.Subject || !words.Exists(static word => word.Role == SignRole.Action);
            if (verbless && words[who] is { Role: SignRole.Subject, Inside: false, Text: "eu" or "você" } && words[what].Role == SignRole.Thing
                && AboutSomebody.Contains(words[what].Text))
            {
                words[who] = new(SignRole.Owner, words[who].Text == "eu" ? "meu" : "seu");
            }
        }

        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].Role is not (SignRole.Owner or SignRole.Which))
            {
                ThingFromAnAction(words, i);
                continue;
            }

            if (OfWhichThere(words, i) is { } counted)
            {
                words[i] = counted;
                words.RemoveRange(i + 1, 2);
                continue;
            }

            SignWord? before = i > 0 ? words[i - 1] : null;
            SignWord? next = i + 1 < words.Count
                ? before is { Role: SignRole.Thing or SignRole.Person or SignRole.Subject } ? AsThing(words[i + 1]) : AsThingOf(words[i], words[i + 1])
                : null;
            bool nextIsNoun = next is { Role: SignRole.Thing or SignRole.Person }
                && (!next.Determined || (words[i].Head == "todo" && next.Determined));
            bool beforeIsNoun = before is { Role: SignRole.Thing or SignRole.Person, Determined: false };
            if (beforeIsNoun && Numbered.Contains(before!.Text) && words[i].Text.All(char.IsAsciiDigit))
            {
                words[i - 1] = before with { Text = $"{before.Text} {words[i].Text}" }; // "sala 3"
                words.RemoveAt(i--);
            }
            else if (nextIsNoun && !(beforeIsNoun && before!.Text == "nome"))
            {
                words[i] = Join(words[i], next!);
                words.RemoveAt(i + 1);
            }
            else if (beforeIsNoun)
            {
                words[i - 1] = Join(words[i], before!);
                words.RemoveAt(i--);
            }
            else if (InOrder.Contains(words[i].Head) && next is null && before is not null && IsSomebody(before))
            {
                words[i] = new(SignRole.Quality, $"o {words[i].Head}") { Linking = "ser" }; // "eu sou o próximo"
            }
            else
            {
                words[i] = words[i] with { Role = SignRole.Pointer, Determined = true };
            }
        }
    }

    /// <summary>"EU PRECISAR AJUDAR" and "EU MARCAR CONSULTAR" are about the help and the appointment.</summary>
    private static void ThingFromAnAction(List<SignWord> words, int i)
    {
        if (i == 0 || words[i] is not { Role: SignRole.Action, Receiver: null, Rest: "" } || words[i - 1].Role != SignRole.Action)
        {
            return;
        }

        bool last = i + 1 == words.Count || words[i + 1].Role is SignRole.Not or SignRole.Adverb or SignRole.HowMuch;
        bool help = words[i].Text == "ajudar" && last && ForHelp.Contains(words[i - 1].Text);
        if (help || (DoneToAnAction.Contains(words[i - 1].Text) && Named.ContainsKey(words[i].Text)))
        {
            words[i] = AsThing(words[i]);
        }
    }

    /// <summary>"Ajudar" as "ajuda". What has no noun here stays as it is.</summary>
    public static SignWord AsThing(SignWord word) =>
        word.Role == SignRole.Action && word.Rest.Length == 0 && Named.TryGetValue(word.Text, out string? name)
            ? SignWord.Noun(SignRole.Thing, name)
            : word;

    /// <summary>"MEU 2 FILHO" and "MEU FILHO 2" are "meus 2 filhos", and "ÚLTIMO 3 MÊS" is "últimos 3 meses".</summary>
    private static SignWord? OfWhichThere(List<SignWord> words, int i)
    {
        if (i + 2 >= words.Count || !(words[i].Role == SignRole.Owner || Pointing.Contains(words[i].Head)))
        {
            return null;
        }

        bool after = words[i + 1].Role != SignRole.Which && words[i + 2].Role == SignRole.Which && !Numbered.Contains(words[i + 1].Text)
            && !(i + 3 < words.Count && words[i + 3].Role is SignRole.Thing or SignRole.Person);
        SignWord which = after ? words[i + 2] : words[i + 1];
        SignWord noun = after ? words[i + 1] : AsThingOf(words[i + 1], words[i + 2]);
        return which.Role == SignRole.Which && (words[i].Role == SignRole.Owner || SignWordReader.IsNumber(which.Text) || which.Head == "dois")
            && noun is { Role: SignRole.Thing or SignRole.Person, Determined: false }
            ? Join(words[i], Join(which, noun) with { Determined = false })
            : null;
    }

    /// <summary>"2 SURDO" is "2 surdos", and "MEU MEDO" is "meu medo".</summary>
    private static SignWord AsThingOf(SignWord which, SignWord word)
    {
        bool counts = which.Role == SignRole.Which
            && (SignWordReader.IsNumber(which.Text) || which.Head is "algum" or "nenhum" || (which.Plural && which.Head != "todo"));
        return word is { Role: SignRole.Quality, Degree: "" } && (word.IsHad || counts)
            ? SignWord.Noun(SignRole.Thing, word.Text)
            : AsThing(word);
    }

    private static SignWord Join(SignWord which, SignWord noun)
    {
        bool plural = noun.Plural || which.Plural;
        string text = which.Plural && !PortugueseWords.Uncountable.Contains(noun.Text) ? PortugueseAgreement.InPluralOf(noun.Text) : noun.Text;
        string agreed = which.Role == SignRole.Which && SignWordReader.IsNumber(which.Text)
            ? which.Text
            : PortugueseAgreement.Agree(which.Head, noun.Feminine, plural);
        if (which is { Plural: true, Head: "todo" or "ambo" } && !noun.Determined)
        {
            agreed += " " + PortugueseAgreement.Article(noun.Feminine, plural); // "todos os problemas"
        }

        return noun with
        {
            Text = $"{agreed} {text}",
            Plural = plural,
            Person = plural ? PortuguesePerson.They : noun.Person,
            Determined = !InOrder.Contains(which.Head),
        };
    }

    /// <summary>"CANSADO MUITO" is "muito cansado", and "MUITO PESSOA" is "muitas pessoas".</summary>
    private static void Degrees(List<SignWord> words)
    {
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].Role != SignRole.HowMuch)
            {
                continue;
            }

            string much = words[i].Text;
            SignWord? next = i + 1 < words.Count ? words[i + 1] : null;
            SignWord? before = i > 0 ? words[i - 1] : null;
            bool forTheVerb = before is { Role: SignRole.Action } && DoneMuch.Contains(before.Text);
            if (next is { Role: SignRole.Quality })
            {
                words[i + 1] = next with { Degree = much };
                words.RemoveAt(i--);
            }
            else if (next is { Role: SignRole.Thing or SignRole.Person, Determined: false } && !forTheVerb)
            {
                words[i + 1] = Counted(much, next);
                words.RemoveAt(i--);
            }
            else if (before is { Role: SignRole.Quality, Degree: "" })
            {
                words[i - 1] = before with { Degree = much };
                words.RemoveAt(i--);
            }
            else if (before is { Role: SignRole.Thing or SignRole.Person, Determined: false })
            {
                bool verbBefore = i > 1 && words[i - 2] is { Role: SignRole.Action } verb && DoneMuch.Contains(verb.Text);
                words.RemoveAt(i--);
                if (verbBefore)
                {
                    words.Insert(i, new(SignRole.HowMuch, much)); // "gosto muito de pizza"
                    i++;
                }
                else
                {
                    words[i] = Counted(much, before);
                }
            }
            else if (next is { Role: SignRole.Action })
            {
                (words[i], words[i + 1]) = (words[i + 1], words[i]);
                i++;
            }
        }
    }

    private static SignWord Counted(string much, SignWord noun)
    {
        if (much is "mais" or "menos" or "tão" or "super")
        {
            return noun with { Text = $"{much} {noun.Text}", Determined = true };
        }

        bool many = !PortugueseWords.Uncountable.Contains(noun.Text);
        string one = much is "muita" or "pouca" ? much[..^1] + "o" : much;
        return Join(new(SignRole.Which, one) { Plural = many }, noun);
    }

    /// <summary>"CASA BONITO" is "casa bonita". After somebody's thing it may be all that is said: "minha água está fria".</summary>
    private static void Descriptions(List<SignWord> words)
    {
        if (words is [{ Role: SignRole.Quality } first, { Role: SignRole.Thing or SignRole.Person, Determined: false } second, ..]
            && first.Linking == "ser")
        {
            (words[0], words[1]) = (second, first); // "BONITO CASA"
        }

        for (int i = 0; i + 1 < words.Count; i++)
        {
            SignWord noun = words[i];
            SignWord word = words[i + 1];
            if (noun.Role is not (SignRole.Thing or SignRole.Person) || PortugueseWords.Where.Contains(word.Text)
                || !(word.Role == SignRole.Quality || IsOfAProfession(noun, word)))
            {
                continue;
            }

            if (noun.Role == SignRole.Thing && !PortugueseWords.People.Contains(noun.Head))
            {
                string? link = word.IsHad ? BeforeAnIllness.GetValueOrDefault(noun.Head)
                    : word.Text == "surdo" && (noun.IsPlace || noun.Head is "associação" or "federação" or "instituto") ? "de"
                    : null;
                if (link is not null)
                {
                    string what = word.IsHad ? word.Text : PortugueseAgreement.InPluralOf(word.Text); // "escola de surdos"
                    words[i] = noun with { Text = $"{noun.Text} {link} {what}" };
                    words.RemoveAt(i + 1);
                    i--;
                    continue;
                }

                if (PortugueseWords.Feelings.Contains(word.Text) || (word.IsHad && word.Text != "frio"))
                {
                    continue; // a thing is not tired and has no fever
                }
            }

            bool afterVerb = words.Take(i).LastOrDefault(static other => other.Role is not (SignRole.Adverb or SignRole.HowMuch or SignRole.Not))
                is { Role: SignRole.Action or SignRole.BeforeANoun };
            bool verbLater = words.Skip(i + 2).Any(static other => other.Role == SignRole.Action);
            bool alone = !noun.Determined && !words.Exists(static other => other.Role is SignRole.Not or SignRole.Subject or SignRole.Action);
            bool profession = word.Role == SignRole.Person && !verbLater;
            if (afterVerb || (verbLater && !word.IsHad && (word.Linking is "ser" or "" || !noun.Determined)) || alone || profession)
            {
                words[i] = noun with { Text = $"{noun.Text} {Describe(word, noun)}" };
                words.RemoveAt(i + 1);
                i--;
            }
        }
    }

    /// <summary>"Consulta médica", unless the doctor does something: "documento, o médico assina".</summary>
    private static bool IsOfAProfession(SignWord noun, SignWord word) =>
        noun.Role == SignRole.Thing && word is { Role: SignRole.Person, Determined: false } && OfAProfession.Contains(noun.Head)
        && PortugueseWords.Lasting.Contains(word.Text);

    /// <summary>"Muito cansada", "com muita fome": the word as it is said of this one.</summary>
    public static string Describe(SignWord word, SignWord about)
    {
        bool cold = word.Text is "frio" && about.Role == SignRole.Thing && !PortugueseWords.People.Contains(about.Head);
        if (word.IsHad && !cold)
        {
            string much = word.Degree is "muito" or "pouco"
                ? PortugueseAgreement.Agree(word.Degree, PortugueseAgreement.IsFeminine(word.Text), plural: false)
                : word.Degree;
            return $"com {much} {word.Text}".Replace("  ", " ", StringComparison.Ordinal);
        }

        return $"{word.Degree} {PortugueseAgreement.Agree(word.Text, about.Feminine, about.Plural)}".TrimStart();
    }

    /// <summary>"CONTA ÁGUA" is "conta de água", and "SENHA MEU CARTÃO" is "senha do meu cartão".</summary>
    private static void Parts(List<SignWord> words)
    {
        for (int i = 0; i + 1 < words.Count; i++)
        {
            SignWord part = words[i];
            SignWord whole = words[i + 1];
            if (part is { Role: SignRole.Thing or SignRole.Person } && TakesDe.Contains(part.Head) && !whole.Spelled
                && whole.Role is SignRole.Thing or SignRole.Person or SignRole.Name && !(whole is { Role: SignRole.Thing, Head: "nome" })
                && !(part.Head is "nome" or "endereço" or "telefone" && whole.Role is not SignRole.Person && !PortugueseWords.Relatives.Contains(whole.Head)))
            {
                bool article = whole.Role != SignRole.Thing;
                words[i] = part with { Text = $"{part.Text} {PortugueseVerbLinks.Join("de", whole, article)}" };
                words.RemoveAt(i + 1);
            }
            else if (PortugueseWords.Relatives.Contains(part.Head) && !part.Determined && whole is { Role: SignRole.Name, Spelled: true })
            {
                words[i] = part with { Text = $"{part.Text} de {whole.Text}" }; // "ESPOSA *Tom"
                words.RemoveAt(i + 1);
            }
            else if (part.Head == "dor" && part.Text.EndsWith("dor", StringComparison.Ordinal) && whole.Role == SignRole.Thing
                && Pain(whole.Text) is { } place)
            {
                words[i] = part with { Text = $"{part.Text} {place}" };
                words.RemoveAt(i + 1);
            }
        }
    }

    private static string? Pain(string place) => place switch
    {
        "cabeça" or "barriga" or "dente" or "garganta" or "ouvido" or "estômago" => $"de {place}",
        "costas" => "nas costas",
        "peito" or "braço" or "pescoço" or "joelho" or "pé" or "olho" or "corpo" or "ombro" or "dedo" => $"no {place}",
        "perna" or "mão" or "coluna" => $"na {place}",
        _ => null,
    };

    /// <summary>"COM MÉDICO EU FALAR" is "eu falo com o médico".</summary>
    private static void Company(List<SignWord> words)
    {
        int verb = words.FindLastIndex(static word => word.Role == SignRole.Action);
        if (verb > 1 && words[0] is { Role: SignRole.BeforeANoun, Text: "com" } && IsSomebody(words[1]) && words[verb].Receiver is null)
        {
            words.InsertRange(verb + 1, [words[0], words[1]]);
            words.RemoveRange(0, 2);
        }
    }

    /// <summary>
    /// "MEU PAI 3S_AJUDAR_1S": the person who was signed takes the place of "essa pessoa", who does it or receives it.
    /// </summary>
    private static void PeopleInsideTheVerb(List<SignWord> words)
    {
        for (int i = 0; i + 1 < words.Count; i++)
        {
            if (words[i] is not { Role: SignRole.Subject, Inside: true } doer || words[i + 1].Role != SignRole.Action)
            {
                continue;
            }

            if (doer.Text == "eu")
            {
                DoneToTheNextOne(words, i + 1);
            }

            SignWord action = words[i + 1];
            int previous = words.FindLastIndex(i, i + 1, static word => word.IsNoun || word is { Role: SignRole.Subject, Inside: false });
            bool clauseBefore = previous >= 0 && words.GetRange(previous, i - previous).Exists(static word => word.Role == SignRole.Action);
            SignWord? somebody = previous >= 0 && !clauseBefore ? words[previous] : null;
            if (action.Receiver is { Text: "essa pessoa" or "essas pessoas" } && i + 2 < words.Count
                && IsSomebody(words[i + 2]) && !(i + 3 < words.Count && words[i + 3].Role is SignRole.Action))
            {
                words[i + 1] = action with { Receiver = words[i + 2] };
                words.RemoveAt(i + 2);
            }
            else if (somebody is not null && doer.Text is not ("essa pessoa" or "essas pessoas")
                && action.Receiver is { Text: "essa pessoa" or "essas pessoas" } && somebody.Text != doer.Text)
            {
                words[i + 1] = action with { Receiver = somebody };
                words.RemoveAt(previous);
                i--;
                continue;
            }

            if (somebody is null)
            {
                continue;
            }

            if (somebody.Text == action.Receiver?.Text)
            {
                words.RemoveAt(previous); // "EU 2S_AJUDAR_1S"
                i--;
            }
            else if (somebody.Text == doer.Text || doer.Text is "essa pessoa" or "essas pessoas"
                || (IsSomebody(somebody) && !(somebody.Text is "eu" or "nós")
                    && words.GetRange(previous + 1, i - previous - 1).TrueForAll(static word => word.Role is SignRole.Adverb or SignRole.Not)
                    && !words.Take(previous).Any(static word => word.Role == SignRole.Subject)))
            {
                words.RemoveAt(i); // "VOCÊ 2S_AJUDAR_1S", "MÉDICO 2S_AJUDAR_1S"
                i--;
            }
        }
    }

    /// <summary>
    /// The movement from me to you is also how the verb is signed when it is about something else: "1S_VER_2S FILME" is "eu
    /// vejo filme", and "1S_PERGUNTAR_2S *Ana" is "eu pergunto a Ana".
    /// </summary>
    private static void DoneToTheNextOne(List<SignWord> words, int verb)
    {
        if (words[verb].Receiver is not { Text: "você" } || verb + 1 >= words.Count || !words[verb + 1].IsNoun || words[verb + 1].IsPlace
            || IsATime(words[verb + 1]) || Acts(words, verb + 1))
        {
            return;
        }

        bool given = PortugueseVerbLinks.IsGivenToSomebody(words[verb].Text);
        if (!given)
        {
            words[verb] = words[verb] with { Receiver = null };
        }
        else if (IsSomebody(words[verb + 1]))
        {
            words[verb] = words[verb] with { Receiver = words[verb + 1] };
            words.RemoveAt(verb + 1);
        }
    }

    /// <summary>Somebody who can do things: "eu", "Ana", "o médico", "minha família".</summary>
    public static bool IsSomebody(SignWord word) =>
        word.Role is SignRole.Person or SignRole.Name || PortugueseWords.People.Contains(word.Head) || PortugueseWords.Relatives.Contains(word.Head)
        || word is { Role: SignRole.Subject, Inside: false };

    /// <summary>"Nome", "endereço": everybody has one, so it is asked with "qual".</summary>
    public static bool IsAboutSomebody(SignWord word) => AboutSomebody.Contains(word.Text);

    /// <summary>"EU AJUDAR VOCÊ": a pronoun after the verb receives it, unless it does something of its own.</summary>
    private static void Receivers(List<SignWord> words)
    {
        for (int i = 0; i + 1 < words.Count; i++)
        {
            if (words[i] is { Role: SignRole.Action, Receiver: null } action && words[i + 1] is { Role: SignRole.Subject, Inside: false }
                && !Acts(words, i + 1))
            {
                words[i] = action with { Receiver = words[i + 1] };
                words.RemoveAt(i + 1);
            }
        }
    }

    /// <summary>Whether this one does something, or is something, in what comes next.</summary>
    public static bool Acts(IReadOnlyList<SignWord> words, int who)
    {
        for (int i = who + 1; i < words.Count; i++)
        {
            switch (words[i].Role)
            {
                case SignRole.Action or SignRole.Quality:
                    return true;
                case SignRole.Not or SignRole.Adverb or SignRole.HowMuch:
                    continue;
                default:
                    return false;
            }
        }

        return false;
    }

    /// <summary>"CARTÃO EU PERDER", "EU CARTÃO PERDER" and "CONTA PAGAR" are about losing the card and paying the bill.</summary>
    private static void ThingsAfterTheVerb(List<SignWord> words)
    {
        int verb = words.FindIndex(static word => word.Role == SignRole.Action);
        int last = verb;
        while (last >= 0 && last + 1 < words.Count && words[last + 1] is { Role: SignRole.Action, Receiver: null }
            && PortugueseVerbLinks.BeforeVerb(words[last].Text) is not null)
        {
            last++; // "REMÉDIO EU PRECISAR COMPRAR"
        }

        if (verb < 1 || words[last] is { Rest.Length: > 0 }
            || !words.Skip(last + 1).All(static word => word.IsPlace || word.Role is SignRole.Adverb or SignRole.Not or SignRole.HowMuch))
        {
            return;
        }

        SignWord action = words[last];
        bool placeAfter = words.Skip(last + 1).Any(static word => word.IsPlace);
        int subject = words.FindIndex(0, verb, static word => word.Role == SignRole.Subject);
        int[] nouns = [.. Enumerable.Range(0, verb).Where(i => words[i].IsNoun)];
        if (nouns.Length == 0 || words.Take(verb).Any(static word => word.Role is SignRole.Quality or SignRole.BeforeANoun))
        {
            return;
        }

        if (DoneTogether.Contains(action.Text) && subject > 0 && nouns.Any(noun => noun < subject && IsSomebody(words[noun])))
        {
            return;
        }

        bool takesIt = words[nouns[^1]].Role != SignRole.Person || words[nouns[^1]].Determined || DoneToSomebody.Contains(action.Text);
        int[] moved = subject >= 0
            ? nouns.All(noun => noun < subject) || nouns.All(noun => noun > subject) && takesIt ? nouns : []
            : nouns switch
            {
                [int one] when !placeAfter && MayBeDoneTo(words[one], action.Text) => nouns,
                [int one, int two] when IsSomebody(words[one]) && words[two].Role == SignRole.Thing => [two],
                _ => [],
            };
        SignWord[] things = [.. moved.Select(i => words[i])];
        words.InsertRange(last + 1, things);
        foreach (int i in moved.Reverse())
        {
            words.RemoveAt(i);
        }
    }

    /// <summary>"CONTA PAGAR" and "LUZ FALTAR", but not "BANCO ABRIR", where the bank does it.</summary>
    private static bool MayBeDoneTo(SignWord noun, string verb) =>
        noun.Role == SignRole.Thing
        && (verb is "faltar" or "existir" or "sobrar" or "ter"
            || (LibrasClauseWriter.DoneToThings.Contains(verb) && !(noun.IsPlace && verb == "abrir")));

    /// <summary>"CANSADO EU" is "eu estou cansado", and "JÁ EU PAGAR" is "eu já paguei".</summary>
    private static void Subjects(List<SignWord> words)
    {
        int who = words.FindIndex(static word => word.Role == SignRole.Subject || word is { IsNoun: true, Determined: true });
        if (who > 0 && words[who - 1] is { Role: SignRole.Quality } && !words.Exists(static word => word.Role == SignRole.Action)
            && words.Take(who - 1).All(static word => word.Role == SignRole.Adverb) && !Acts(words, who))
        {
            (words[who - 1], words[who]) = (words[who], words[who - 1]);
        }

        if (words is [{ Role: SignRole.Action, Text: "parecer" or "estar" or "ficar" }, { Role: SignRole.Quality }, { Role: SignRole.Subject } last])
        {
            words.RemoveAt(2);
            words.Insert(0, last); // "PARECER FELIZ ELE"
        }

        for (int i = 0; i + 1 < words.Count; i++)
        {
            bool goesAfter = words[i] is { Role: SignRole.Adverb } adverb && AfterTheSubject.Contains(adverb.Text);
            if ((goesAfter || (words[i].Role == SignRole.Not && words[i + 1].Inside)) && words[i + 1].Role == SignRole.Subject
                && Acts(words, i + 1))
            {
                (words[i], words[i + 1]) = (words[i + 1], words[i]);
            }
        }
    }

    /// <summary>"Dia", "três anos", "vez".</summary>
    public static bool IsATime(SignWord word)
    {
        string last = word.Text.Split(' ')[^1];
        return last is "vez" or "vezes" or "tempo" || TimeUnits.Contains(last)
            || TimeUnits.Any(unit => PortugueseAgreement.InPluralOf(unit) == last);
    }

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
