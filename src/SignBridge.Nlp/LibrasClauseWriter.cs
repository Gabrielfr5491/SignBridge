using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <param name="Asked">The question word, such as "quando", or nothing.</param>
/// <param name="Past">A sign says that it already happened.</param>
/// <param name="Future">A sign says that it has not happened yet.</param>
/// <param name="OnlyInTheVerb">The sign for the time is not a word of the sentence, so only the verb can tell.</param>
/// <param name="Before">Who the clause before this one is about.</param>
/// <param name="First">The form of the first verb after "se" or "quando": "se você quiser, eu ajudo".</param>
internal sealed record LibrasClauseContext(
    string Asked, bool Past, bool Future, bool OnlyInTheVerb, PortuguesePerson? Before, PortugueseTense? First);

/// <summary>
/// Writes one clause whose words are already in order, with what the signs leave out: the form of the verb, "ser" and
/// "estar", articles and prepositions.
/// </summary>
internal sealed class LibrasClauseWriter(IReadOnlyList<SignWord> words, LibrasClauseContext context)
{
    /// <summary>"CONTA PAGAR" is about paying the bill, not about what the bill does.</summary>
    public static readonly FrozenSet<string> DoneToThings = Set(
        "pagar comprar fazer trocar cancelar marcar desmarcar remarcar agendar pegar assinar receber retirar entregar enviar "
        + "buscar procurar querer perder esquecer roubar tomar comer beber pedir vender mostrar imprimir copiar preencher "
        + "consertar limpar usar precisar renovar emitir solicitar tirar abrir confirmar alugar devolver levar trazer lavar");

    /// <summary>Without a subject, these are about the person signing.</summary>
    private static readonly FrozenSet<string> AboutMe = Set(
        "querer precisar gostar sentir preferir desejar entender saber conseguir esquecer perder lembrar conhecer morar ter estar "
        + "adorar odiar achar amar necessitar agradecer");

    /// <summary>Without a subject, these are about a thing or a fact.</summary>
    private static readonly FrozenSet<string> AboutIt = Set(
        "bastar custar depender doer faltar funcionar demorar acontecer adiantar chover existir valer caber durar sobrar nevar "
        + "ventar");

    /// <summary>The same, unless the clause before is about somebody.</summary>
    private static readonly FrozenSet<string> MaybeAboutIt = Set("combinar ser começar terminar poder dever ficar acabar parecer");

    /// <summary>Told after they happened, unless a sign says when.</summary>
    private static readonly FrozenSet<string> AlreadyHappened = Set(
        "esquecer perder quebrar cair morrer nascer roubar desmaiar vomitar bater acontecer chegar machucar engravidar falecer "
        + "adoecer assaltar furtar sumir estragar rasgar acabar terminar atrasar errar");

    /// <summary>In a question, these have not happened yet: "que horas termina?".</summary>
    private static readonly FrozenSet<string> StillToHappen = Set("chegar acabar terminar");

    /// <summary>
    /// Only the other person knows what they want or know, so "VOCÊ SABER LIBRAS" asks, even without a question word.
    /// </summary>
    private static readonly FrozenSet<string> OnlyYouKnow = Set("querer saber entender gostar conhecer lembrar ter preferir conseguir poder");

    /// <summary>They last, so what is so tomorrow is said as it is now, and what was so yesterday has a form of its own.</summary>
    private static readonly FrozenSet<string> Lasting = Set(
        "querer precisar poder dever gostar saber ter preferir desejar conhecer entender achar adorar amar odiar morar parecer");

    private static readonly FrozenSet<string> AlwaysToOneself = Set(
        "acostumar preocupar arrepender comprometer queixar esforçar divertir dedicar adaptar aposentar formar divorciar "
        + "candidatar envergonhar alistar");

    /// <summary>"Eu me machuquei", but "eu machuquei o pé".</summary>
    private static readonly FrozenSet<string> AloneToOneself = Set(
        "machucar cortar queimar ferir vestir inscrever cadastrar matricular apresentar levantar assustar confundir cansar irritar "
        + "atrasar preparar separar vacinar afogar deitar");

    /// <summary>"Vou para o banco pagar conta".</summary>
    private static readonly FrozenSet<string> Moving = Set("ir vir voltar sair viajar entrar passar");

    /// <summary>"Preciso de intérprete para conversar".</summary>
    private static readonly FrozenSet<string> WithAPurpose = Set(
        "querer precisar ter comprar usar pedir procurar trazer faltar buscar pegar levar receber marcar");

    /// <summary>"Ajudo minha mãe a cozinhar".</summary>
    private static readonly FrozenSet<string> GetsSomebodyTo = Set("ajudar ensinar obrigar convidar pedir deixar mandar ver ouvir");

    private static readonly FrozenSet<string> DoneByWhoIsCalled = Set(
        "vir chegar ligar ir voltar sair entrar atender responder pagar trabalhar assinar falar esperar");

    /// <summary>With these the state of somebody is "com fome", and it agrees: "ela ficou cansada".</summary>
    private static readonly FrozenSet<string> States = Set("ficar estar continuar andar viver");

    private static readonly FrozenSet<string> Here = Set("aqui ali aí lá");

    private static readonly FrozenSet<string> AgreesWithTheDoer = Set("ser parecer sentir virar nascer morrer chegar voltar sair");

    /// <summary>Somebody who comes or starts is often said after it: "chegou o médico".</summary>
    private static readonly FrozenSet<string> SaidBeforeItsDoer = Set(
        "chegar vir sair entrar nascer morrer falecer acontecer começar terminar acabar custar funcionar abrir fechar");

    private static readonly FrozenSet<string> InvertedQuestions = Set("quanto onde quando como aonde") // and "que horas"
        .Append("que horas").ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> AfterQualities = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["de"] = "medo vergonha saudade raiva orgulhoso cheio nojo inveja ciúme diferente perto longe cansado oriundo proveniente",
        ["com"] = "feliz satisfeito preocupado chateado bravo ocupado decepcionado insatisfeito animado parecido cuidadoso",
        ["a"] = "alergia alérgico igual acostumado",
        ["para"] = "pronto apto importante",
    }.SelectMany(static group => group.Value.Split(' ').Select(word => (word, group.Key)))
        .ToFrozenDictionary(static pair => pair.word, static pair => pair.Key, StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> BetweenQualityAndVerb = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["de"] = "cansado capaz incapaz medo vergonha vontade preguiça saudade orgulhoso",
        ["para"] = "pronto apto",
        ["a"] = "acostumado",
        ["em"] = "feliz contente",
        [""] = "difícil fácil possível impossível importante necessário proibido obrigatório melhor bom ruim ótimo",
    }.SelectMany(static group => group.Value.Split(' ').Select(word => (word, group.Key)))
        .ToFrozenDictionary(static pair => pair.word, static pair => pair.Key, StringComparer.Ordinal);

    /// <summary>Said of somebody without a verb: "EU FÉRIAS" is "eu estou de férias".</summary>
    private static readonly FrozenDictionary<string, string> TakingPart = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["aula"] = "em aula",
        ["cirurgia"] = "em cirurgia",
        ["férias"] = "de férias",
        ["festa"] = "na festa",
        ["folga"] = "de folga",
        ["greve"] = "em greve",
        ["luto"] = "de luto",
        ["plantão"] = "de plantão",
        ["reunião"] = "em reunião",
        ["viagem"] = "em viagem",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>With a time, somebody has them: "eu tenho reunião amanhã".</summary>
    private static readonly FrozenSet<string> Appointments = Set(
        "aula audiência cirurgia compromisso consulta entrevista exame festa prova reunião");

    private readonly bool _already = words.Any(static word => word is { Role: SignRole.Adverb, Text: "já" });
    private readonly bool _often = words.Any(static word => word is { Role: SignRole.Adverb, Text: "sempre" or "nunca" or "às vezes" });
    private readonly List<string> _said = [];

    private SignWord? _doer;
    private bool _waiting; // the doer has no verb yet
    private string _afterItsVerb = ""; // the doer, when it is said after the verb
    private PortuguesePerson? _who;

    private SignWord? _verb;
    private bool _open; // nothing depends on the verb yet
    private PortugueseTense? _tense = context.First; // of the next verb, when it does not depend on the signs for the time
    private SignWord? _quality; // the last thing said was how somebody is
    private SignWord? _noun; // the last thing said

    private bool _not; // the next verb is denied
    private int _notAt = -1; // where the "não" of the last verb is, or would go
    private bool _denied;
    private bool _onlyYouKnow;

    private bool _asks;

    private string _preposition = "";
    private string _later = ""; // "a você", which is said after the thing

    /// <summary>It is a question even without a question word: "PODER AJUDAR".</summary>
    public bool Asks => _asks || _onlyYouKnow;

    /// <summary>Who the clause is about, for the one after it.</summary>
    public PortuguesePerson? Who => _who ?? _doer?.Person;

    public string Write()
    {
        for (int i = 0; i < words.Count; i++)
        {
            switch (words[i].Role)
            {
                case SignRole.Subject:
                    WriteDoer(i);
                    break;
                case SignRole.Action:
                    WriteVerb(i);
                    break;
                case SignRole.Quality:
                    WriteQuality(i);
                    break;
                case SignRole.Not:
                    WriteNot(i);
                    break;
                case SignRole.BeforeANoun:
                    Say(_preposition);
                    _preposition = words[i].Text;
                    break;
                case SignRole.Thing or SignRole.Person or SignRole.Name or SignRole.Pointer:
                    WriteNoun(i);
                    break;
                default:
                    Say(_preposition);
                    _preposition = "";
                    Say(words[i].Text);
                    break;
            }
        }

        SayNot();
        if (_preposition.Length > 0)
        {
            Say(words.Last(static word => word.Role == SignRole.BeforeANoun).Head); // "apesar", with nothing after it
        }

        Say(_later);
        return string.Join(' ', _said);
    }

    private void WriteNot(int i)
    {
        bool verbNext = SignWordOrder.Acts(words, i)
            || (_waiting && i + 1 < words.Count && words[i + 1].Role is not (SignRole.Subject or SignRole.Not));
        if (verbNext)
        {
            _not = true;
        }
        else if (_notAt >= 0)
        {
            Deny();
        }
        else
        {
            Say("não");
        }
    }

    /// <summary>"EU QUERER NÃO" is "eu não quero".</summary>
    private void Deny()
    {
        if (!_denied)
        {
            _said.Insert(_notAt, "não");
            _denied = true;
            _onlyYouKnow = false;
        }
    }

    private void SayNot()
    {
        if (_not)
        {
            Say("não");
        }

        _not = false;
    }

    private void WriteDoer(int i)
    {
        SignWord doer = words[i];
        bool acts = SignWordOrder.Acts(words, i);
        if (_quality is not null && _preposition.Length == 0 && !acts && AfterQualities.TryGetValue(_quality.Text, out string? link))
        {
            Say(PortugueseVerbLinks.WithPronoun(link, doer)); // "bravo com você"
            return;
        }

        if (_preposition.Length > 0 && !(acts && _verb is null))
        {
            Say(PortugueseVerbLinks.WithPronoun(_preposition, doer));
            _preposition = "";
            return;
        }

        if (_waiting)
        {
            JoinDoers(doer, acts);
            return;
        }

        if (_verb is { } verb)
        {
            if (!acts && PortugueseVerbLinks.IsGivenToSomebody(verb.Text) && !_open)
            {
                Say(doer.Text == "eu" ? "para mim" : PortugueseVerbLinks.WithPronoun("a", doer)); // "você dá água para mim"
                return;
            }

            if (acts && _open && (doer.Text == (_doer ?? AsPronoun(_who))?.Text || (verb.Text == "poder" && _doer is null))
                && PortugueseVerbLinks.BeforeVerb(verb.Text) is not null)
            {
                return; // "EU QUERER 1S_AJUDAR_2S" is "eu quero ajudar você"
            }

            SayLater();
            StartAnother(acts);
        }
        else if (_said.Count > 0 && (_quality is not null || (_noun is not null && !SignWordOrder.IsATime(_noun))))
        {
            Comma(); // "apesar da chuva, eu vou", but "três anos eu trabalho"
        }

        Say(doer.Text);
        Wait(doer);
    }

    /// <summary>"EU VOCÊ IR" is "eu e você vamos", but in "ESTE FASE VOCÊ ESPERAR" only you wait.</summary>
    private void JoinDoers(SignWord doer, bool acts)
    {
        if (_doer!.Text == doer.Text)
        {
            return;
        }

        bool called = _doer.Role != SignRole.Subject && doer.Text is "você" or "vocês" or "nós"; // "Tom, você pode vir?"
        if (!acts || called || !SignWordOrder.IsSomebody(_doer))
        {
            Comma();
            Say(doer.Text);
            if (acts)
            {
                Wait(doer);
            }

            return;
        }

        Say("e");
        Say(doer.Text);
        bool we = _doer.Person == PortuguesePerson.I || doer.Person is PortuguesePerson.I or PortuguesePerson.We;
        _doer = doer with
        {
            Text = $"{_doer.Text} e {doer.Text}",
            Person = we ? PortuguesePerson.We : PortuguesePerson.They,
            Feminine = doer.Feminine && _doer.Feminine,
            Plural = true,
        };
    }

    private void Wait(SignWord doer)
    {
        _doer = doer;
        _waiting = true;
        _verb = null;
        _quality = null;
        _noun = null;
        _open = false;
        _notAt = -1;
        _denied = false;
    }

    /// <summary>What joins this verb and somebody else who does something: "quero que", "acho que" or a comma.</summary>
    private void StartAnother(bool acts)
    {
        bool joined = acts && _open && context.First is not PortugueseTense.Supposed
            && (PortugueseVerbLinks.Wishes(_verb!.Text) || PortugueseVerbLinks.Thinks(_verb.Text));
        if (joined)
        {
            _tense = PortugueseVerbLinks.Wishes(_verb!.Text) ? PortugueseTense.Wished : null;
            Say("que");
        }
        else
        {
            Comma();
        }
    }

    private void WriteVerb(int i)
    {
        SignWord action = words[i];
        if (_preposition.Length > 0)
        {
            Say(_preposition); // "para pagar", "sem pagar"
            _preposition = "";
            SayInfinitive(action, i);
            return;
        }

        if (_waiting || (_verb is null && _quality is null))
        {
            WriteMainVerb(action, i);
            return;
        }

        SayLater();
        string? link = _verb is null || _quality is not null ? AfterQuality(_quality!)
            : _open ? PortugueseVerbLinks.BeforeVerb(_verb.Text)
            : Purpose(_verb.Text, action.Text);
        if (_verb is not null && _open && PortugueseVerbLinks.TakesDoing(_verb.Text))
        {
            SayNot();
            Say(Pronoun(action, i));
            Say(PortugueseVerb.Doing(action.Text));
            Say(action.Rest);
            Follow(action, i);
        }
        else if (link is not null)
        {
            Say(link);
            SayInfinitive(action, i);
        }
        else
        {
            bool then = words[i - 1] is { Role: SignRole.Adverb, Text: "depois" or "antes" or "agora" or "em seguida" };
            Comma(then ? 1 : 0); // "eu tomo banho, depois como"
            WriteMainVerb(action, i);
        }
    }

    /// <summary>"Capaz de fazer", "é difícil entender", but "este remédio é difícil de tomar".</summary>
    private string? AfterQuality(SignWord quality)
    {
        string? link = BetweenQualityAndVerb.GetValueOrDefault(quality.Head.Split(' ')[^1]); // "sem vontade de comer"
        return link == "" && _doer is { } doer && !IsAPerson(doer) ? "de" : link;
    }

    /// <summary>What goes between a verb that already has its object and the next verb. Null when they are only side by side.</summary>
    private string? Purpose(string verb, string next)
    {
        bool wholeNew = AboutMe.Contains(next) || AboutIt.Contains(next) || MaybeAboutIt.Contains(next);
        bool somebody = _noun is { } noun && (noun.Role is SignRole.Person or SignRole.Name || SignWordOrder.IsSomebody(noun));
        return wholeNew ? null
            : somebody && GetsSomebodyTo.Contains(verb) ? PortugueseVerbLinks.BeforeVerb(verb)
            : Moving.Contains(verb) ? ""
            : WithAPurpose.Contains(verb) ? "para"
            : null;
    }

    private void SayInfinitive(SignWord action, int i)
    {
        SayNot();
        Say(Pronoun(action, i));
        Say(action.Text);
        Say(action.Rest);
        Follow(action, i);
    }

    private void WriteMainVerb(SignWord action, int i)
    {
        PortuguesePerson? who = _waiting ? _doer!.Person : Implied(action, i);
        bool told = _who is not null; // "eu sei que você tem" does not ask
        _who = who;
        string pronoun = Pronoun(action, i);
        _notAt = _said.Count;
        _denied = _not;
        SayNot();
        if (who is not { } person)
        {
            Say(action.ToOneself ? action.Text + "-se" : action.Text);
        }
        else if (Tense(action.Text) is PortugueseTense.Future && action.Text != "ir")
        {
            Say(PortugueseVerb.Conjugate("ir", person, PortugueseTense.Present)); // "você vai me ajudar"
            Say(pronoun);
            Say(action.Text);
        }
        else
        {
            Say(pronoun);
            Say(PortugueseVerb.Conjugate(action.Text, person, Tense(action.Text)));
        }

        Say(action.Rest);
        Say(_afterItsVerb);
        _afterItsVerb = "";
        _asks |= action.Text == "poder" && !_denied && !_waiting && _said.Count == 1;
        _onlyYouKnow |= !told && _waiting && _doer!.Text is "você" or "vocês" && OnlyYouKnow.Contains(action.Text) && !_denied
            && context is { Before: null, First: null, Past: false }
            && !(action.Text == "ter" && NextWord(i)?.Text is "razão" or "direito");
        _waiting = false;
        _tense = null;
        Follow(action, i);
    }

    /// <summary>After any verb: who receives it, and what the next words depend on.</summary>
    private void Follow(SignWord action, int i)
    {
        _verb = action;
        _open = true;
        _quality = null;
        _noun = null;
        if (action.Receiver is null)
        {
            return;
        }

        bool thing = ThingNext(i);
        (_, string after) = PortugueseVerbLinks.WithReceiver(action.Text, action.Receiver, thing);
        if (thing && PortugueseVerbLinks.IsGivenToSomebody(action.Text))
        {
            _later = after; // "eu dou água a você"
        }
        else
        {
            Say(after);
        }
    }

    /// <summary>"Me", "nos" or "se", which go before the verb.</summary>
    private string Pronoun(SignWord action, int i)
    {
        if (action.Receiver is not null)
        {
            return PortugueseVerbLinks.WithReceiver(action.Text, action.Receiver, ThingNext(i)).Before;
        }

        if (!IsDoneToOneself(action, i))
        {
            return "";
        }

        return (_waiting ? _doer!.Person : _who) switch
        {
            PortuguesePerson.I => "me",
            PortuguesePerson.We => "nos",
            null => "",
            _ => "se",
        };
    }

    private bool IsDoneToOneself(SignWord action, int i)
    {
        SignWord? next = NextWord(i);
        bool aThing = _doer is { Role: SignRole.Thing } doer && !PortugueseWords.People.Contains(doer.Head);
        return action.ToOneself || AlwaysToOneself.Contains(action.Text)
            || (!aThing && AloneToOneself.Contains(action.Text) && action.Rest.Length == 0
                && !(next is { IsNoun: true } && (!next.IsPlace || next.Determined)))
            || (action.Text == "sentir" && next is { Role: SignRole.Quality, IsHad: false });
    }

    private bool ThingNext(int i) => NextWord(i) is { IsNoun: true };

    private SignWord? NextWord(int i) =>
        words.Skip(i + 1).FirstOrDefault(static word => word.Role is not (SignRole.Adverb or SignRole.HowMuch or SignRole.Not));

    /// <summary>Who does it when nobody was signed. Null keeps the infinitive: "pagar conta".</summary>
    private PortuguesePerson? Implied(SignWord action, int i)
    {
        string verb = action.Text;
        if (action.AboutNobody || AboutIt.Contains(verb))
        {
            return PortuguesePerson.HeOrYou;
        }

        if (verb == "poder" && words.Skip(i + 1).FirstOrDefault() is { Role: SignRole.Subject, Inside: true } next)
        {
            return next.Person; // "PODER 1S_AJUDAR_2S" is "posso ajudar você?"
        }

        if (_who is not null)
        {
            return _who;
        }

        if (context.Asked.Length > 0)
        {
            bool implied = context.Asked is "quem" || AboutMe.Contains(verb) || MaybeAboutIt.Contains(verb) || AlreadyHappened.Contains(verb);
            return implied ? PortuguesePerson.HeOrYou : null;
        }

        return context.Before
            ?? (AboutMe.Contains(verb) || (verb == "poder" && _not) ? PortuguesePerson.I
                : MaybeAboutIt.Contains(verb) || AlreadyHappened.Contains(verb) ? PortuguesePerson.HeOrYou
                : _already ? PortuguesePerson.I
                : null);
    }

    private PortugueseTense Tense(string verb)
    {
        bool lasting = Lasting.Contains(verb);
        bool happened = (AlreadyHappened.Contains(verb) && !_often && !(context.Asked.Length > 0 && StillToHappen.Contains(verb)))
            || (verb == "faltar" && _waiting && SignWordOrder.IsSomebody(_doer!)); // "o médico faltou"
        return _tense is { } tense ? tense
            : context.Future ? (lasting && !context.OnlyInTheVerb ? PortugueseTense.Present : PortugueseTense.Future)
            : context.Past ? (lasting && verb != "ter" ? PortugueseTense.PastState : PortugueseTense.Past)
            : (_already && !lasting && !AboutIt.Contains(verb)) || happened ? PortugueseTense.Past
            : PortugueseTense.Present;
    }

    private void WriteQuality(int i)
    {
        SignWord quality = words[i];
        bool impersonal = _doer is null && _verb is null && _quality is null;
        if (_preposition.Length > 0)
        {
            LinkBeforeAPreposition(i);
            Say(_preposition); // "remédio para dor"
            _preposition = "";
            Say(Much(quality));
        }
        else if (_waiting && ItIsFor(quality, i))
        {
            _said[_said.LastIndexOf(_doer!.Text)] = PortugueseVerbLinks.WithPronoun("para", _doer);
            SayLink("ser", PortuguesePerson.HeOrYou);
            Say(quality.Text); // "para mim é difícil entender"
        }
        else if (_waiting)
        {
            Link(quality, _doer!.Person);
        }
        else if (_verb is not null && _quality is null)
        {
            SayAfterTheVerb(quality);
        }
        else if (_quality is not null)
        {
            Say(Here.Contains(_quality.Text) != Here.Contains(quality.Text) ? "" : "e"); // "cansado e com fome", but "aqui sozinho"
            SayNot();
            Say(_verb is { Text: "ter" } && quality.IsHad ? Much(quality) : SignWordOrder.Describe(quality, _doer ?? quality));
        }
        else if (impersonal && Judges(quality, i))
        {
            SayLink("ser", PortuguesePerson.HeOrYou);
            Say(SignWordOrder.Describe(quality, quality));
            _tense = PortugueseTense.Judged; // "é melhor vocês esperarem"
            _verb = null;
            _who = null;
            return;
        }
        else if (impersonal && IsWeather(quality))
        {
            SayLink("estar", PortuguesePerson.HeOrYou);
            Say(Much(quality)); // "hoje está muito frio"
        }
        else if (impersonal && (_not || context.Asked.Length > 0 || context.Before is not null || _tense is not null))
        {
            Link(quality, context.Before ?? PortuguesePerson.HeOrYou);
        }
        else
        {
            Say(Much(quality));
        }

        _quality = quality;
        _noun = null;
    }

    /// <summary>"Muita dor", "muito cansado": the word by itself.</summary>
    private static string Much(SignWord quality)
    {
        string much = quality.IsHad && quality.Degree is "muito" or "pouco"
            ? PortugueseAgreement.Agree(quality.Degree, PortugueseAgreement.IsFeminine(quality.Text), plural: false)
            : quality.Degree;
        return $"{much} {quality.Text}".TrimStart();
    }

    /// <summary>"EU DIFÍCIL ENTENDER" says that understanding is difficult, and not that I am.</summary>
    private bool ItIsFor(SignWord quality, int i) =>
        quality.Linking == "ser" && BetweenQualityAndVerb.GetValueOrDefault(quality.Text) == "" && IsAPerson(_doer!)
        && i + 1 < words.Count && words[i + 1].Role == SignRole.Action;

    /// <summary>"MELHOR VOCÊ IR" says what is better, and not that you are.</summary>
    private bool Judges(SignWord quality, int i) =>
        BetweenQualityAndVerb.GetValueOrDefault(quality.Text) == "" && i + 1 < words.Count
        && (words[i + 1].Role == SignRole.Subject || words[i + 1].IsNoun) && SignWordOrder.Acts(words, i + 1)
        && words.Skip(i + 2).Any(static word => word.Role == SignRole.Action);

    /// <summary>"Libras" and "Brasil" are names too, but of nobody.</summary>
    private static bool IsAPerson(SignWord word) =>
        SignWordOrder.IsSomebody(word) && word is not { Role: SignRole.Name, Spelled: false };

    /// <summary>"EU SEM DINHEIRO" is "eu estou sem dinheiro", and "EU CONTRA ISSO" is "eu sou contra isso".</summary>
    private void LinkBeforeAPreposition(int i)
    {
        if (_waiting && SignWordOrder.IsSomebody(_doer!) && _preposition is "com" or "sem" or "contra" or "junto com"
            && !words.Skip(i + 1).Any(static word => word.Role is SignRole.Action or SignRole.Quality))
        {
            SayLink(_preposition == "contra" ? "ser" : "estar", _doer!.Person);
        }
    }

    private bool IsWeather(SignWord quality) =>
        quality.Text is "frio" or "calor" or "quente" or "nublado" or "chuvoso" or "ensolarado" && _said.Count > 0
        && words.All(word => word.Role is SignRole.Adverb || word == quality);

    /// <summary>"Eu" and "cansado" make "eu estou cansado".</summary>
    private void Link(SignWord quality, PortuguesePerson who)
    {
        bool placed = _doer is { IsPlace: true } && PortugueseWords.Where.Contains(quality.Text);
        SayLink(placed ? "ficar" : quality.Linking is "ser" or "ter" ? quality.Linking : "estar", who);
        Say(quality.Linking == "ter" ? Much(quality) : SignWordOrder.Describe(quality, _doer ?? quality));
    }

    private void SayLink(string verb, PortuguesePerson who)
    {
        PortugueseTense tense = _tense
            ?? (context.Future ? PortugueseTense.Future
                : context.Past ? PortugueseTense.PastState
                : PortugueseTense.Present);
        _notAt = _said.Count;
        _denied = _not;
        SayNot();
        Say(PortugueseVerb.Conjugate(verb, who, tense));
        Say(_afterItsVerb);
        _afterItsVerb = "";
        _who = who;
        _waiting = false;
        _tense = null;
        _verb = new(SignRole.Action, verb);
        _open = false;
    }

    /// <summary>"Eu fico com fome", "ela se sente cansada", "eu quero grande".</summary>
    private void SayAfterTheVerb(SignWord quality)
    {
        string verb = _verb!.Text;
        SayNot();
        if (States.Contains(verb) || (AgreesWithTheDoer.Contains(verb) && !quality.IsHad))
        {
            Say(SignWordOrder.Describe(quality, _doer ?? quality));
        }
        else if (quality.IsHad || verb == "gostar")
        {
            SignWord thing = SignWord.Noun(SignRole.Thing, quality.Text);
            Say(PortugueseVerbLinks.WithNoun(verb, thing with { Text = Much(quality), Determined = quality.Degree.Length > 0 }));
        }
        else
        {
            Say(Much(quality));
        }

        _open = false;
    }

    private void WriteNoun(int i)
    {
        SignWord noun = words[i];
        if (_preposition.Length > 0)
        {
            LinkBeforeAPreposition(i);
            SayNot();
            Say(PortugueseVerbLinks.WithPreposition(_preposition, noun));
            _preposition = "";
        }
        else if (_waiting)
        {
            WriteNounAfterItsDoer(i);
        }
        else if (_verb is null && _quality is null)
        {
            WriteFirstNoun(i);
        }
        else if (_verb is null || _quality is not null)
        {
            SayNounAfterQuality(noun);
        }
        else if (_open && DoesWhatComesNext(i))
        {
            StartAnother(acts: true); // "eu quero que o médico venha"
            Say(noun.WithArticle);
            Wait(noun);
            return;
        }
        else
        {
            SayObject(noun);
        }

        _noun = noun;
    }

    /// <summary>"Quero que o médico venha", but "quero um intérprete para conversar", where I am the one who talks.</summary>
    private bool DoesWhatComesNext(int i)
    {
        SignWord noun = words[i];
        bool wishes = PortugueseVerbLinks.Wishes(_verb!.Text);
        bool own = noun.Role != SignRole.Person || noun.Determined || NextWord(i) is not { Role: SignRole.Action } next
            || DoneByWhoIsCalled.Contains(next.Text);
        return SignWordOrder.Acts(words, i) && SignWordOrder.IsSomebody(noun) && _verb.Text is not ("falar" or "conversar")
            && ((wishes && own) || (!wishes && PortugueseVerbLinks.Thinks(_verb.Text)));
    }

    private void WriteFirstNoun(int i)
    {
        SignWord noun = words[i];
        SayNot();
        bool takesPart = SignWordOrder.IsSomebody(noun) && i + 2 == words.Count && TakingPart.ContainsKey(words[i + 1].Text);
        if (takesPart || SignWordOrder.Acts(words, i))
        {
            if (_said.Count > 0 && _noun is { Spelled: false })
            {
                Comma();
            }

            Wait(noun);
            if (GoesAfterItsVerb(i))
            {
                _afterItsVerb = noun.WithArticle; // "quando chega o médico"
            }
            else
            {
                Say(noun.WithArticle);
            }
        }
        else
        {
            bool where = (noun.Head == "andar" && _noun is not null) // "banheiro no segundo andar"
                || (noun.IsPlace && Enumerable.Range(i + 1, words.Count - i - 1).Any(
                    other => (words[other].Role == SignRole.Subject || words[other].IsNoun) && SignWordOrder.Acts(words, other)));
            Say(where ? PortugueseVerbLinks.At(noun) : noun.Text); // "no banco, eu preciso de documento"
            if (noun.Determined || noun.Role is SignRole.Pointer or SignRole.Name)
            {
                Wait(noun);
            }
        }
    }

    private bool GoesAfterItsVerb(int i)
    {
        int verb = words.ToList().FindIndex(i, static word => word.Role is SignRole.Action);
        return InvertedQuestions.Contains(context.Asked) && verb > 0 && words[verb] is { Receiver: null, Rest: "" }
            && words.Skip(i + 1).All(static word => word.Role is SignRole.Action or SignRole.Adverb or SignRole.Not)
            && words.Count(static word => word.Role == SignRole.Action) == 1;
    }

    /// <summary>"EU PROFESSOR", "MEU NOME ANA" and "MEU PAI HOSPITAL" have no verb of their own.</summary>
    private void WriteNounAfterItsDoer(int i)
    {
        SignWord noun = words[i];
        SignWord doer = _doer!;
        bool pronoun = doer.Role == SignRole.Subject;
        bool somebody = pronoun || SignWordOrder.IsSomebody(doer);
        bool last = !words.Skip(i + 1).Any(static word => word.Role is SignRole.Action or SignRole.Quality || word.IsNoun);
        if (noun.Role == SignRole.Person && (somebody || doer.Role == SignRole.Pointer) && !(noun.Determined && IsCounted(noun)))
        {
            SayLink("ser", doer.Person);
            Say(noun.Determined ? noun.Text : PortugueseAgreement.Agree(noun.Text, doer.Feminine, doer.Plural));
        }
        else if (somebody && noun.IsPlace && last)
        {
            SayLink("estar", doer.Person);
            Say(PortugueseVerbLinks.At(noun));
        }
        else if (somebody && last && IsCounted(noun))
        {
            SayLink("ter", doer.Person); // "eu tenho dois filhos"
            Say(noun.Text);
        }
        else if (somebody && last && !noun.Determined && Appointments.Contains(noun.Head)
            && (!TakingPart.ContainsKey(noun.Text) || words.Any(static word => word.Role == SignRole.Adverb)))
        {
            _tense ??= context.Past ? null : PortugueseTense.Present; // "amanhã eu tenho reunião"
            SayLink("ter", doer.Person);
            Say(noun.Text);
        }
        else if (somebody && last && !noun.Determined && TakingPart.TryGetValue(noun.Text, out string? there))
        {
            SayLink("estar", doer.Person);
            Say(there);
        }
        else if ((pronoun && noun.Spelled) || doer.Role == SignRole.Pointer || (!pronoun && NamesIt(doer, noun)))
        {
            SayLink("ser", doer.Role == SignRole.Pointer ? noun.Person : doer.Person);
            Say(noun.Text);
        }
        else
        {
            SayNot();
            Say(noun.Text);
            if (!pronoun && SignWordOrder.Acts(words, i))
            {
                Wait(noun);
            }
        }
    }

    /// <summary>"Meu nome é Ana", "minha senha é 1234".</summary>
    private static bool NamesIt(SignWord doer, SignWord noun) =>
        doer.Determined && (noun.Role == SignRole.Name || SignWordReader.IsNumber(noun.Text))
        && doer.Head is "nome" or "sobrenome" or "apelido" or "sinal" or "número" or "idade" or "endereço" or "telefone" or "senha"
            or "cidade" or "país" or "rua" or "CPF" or "RG" or "CEP";

    /// <summary>"Dois filhos", "muitos problemas".</summary>
    private static bool IsCounted(SignWord noun)
    {
        string first = noun.Text.Split(' ')[0];
        return noun.Determined && (SignWordReader.IsNumber(first)
            || first is "dois" or "duas" or "um" or "uma" or "muito" or "muita" or "muitos" or "muitas" or "pouco" or "pouca"
                or "poucos" or "poucas" or "vários" or "várias");
    }

    private void SayNounAfterQuality(SignWord noun)
    {
        SayNot();
        if (_quality is not null && AfterQualities.TryGetValue(_quality.Text, out string? link) && !(noun.IsPlace && link == "com"))
        {
            Say(_quality.Text is "alergia" or "alérgico"
                ? PortugueseVerbLinks.Join(link, noun, article: false) // "alergia a remédio"
                : PortugueseVerbLinks.WithPreposition(link, noun));
        }
        else if (noun.IsPlace)
        {
            Say(PortugueseVerbLinks.At(noun));
        }
        else
        {
            Comma();
            Say(noun.Text);
        }

        _open = false;
    }

    private void SayObject(SignWord noun)
    {
        string verb = _verb!.Text;
        if (noun.Text is "ninguém" or "nada" || noun.Text.StartsWith("nenhum", StringComparison.Ordinal))
        {
            Deny(); // "não conheço ninguém"
        }

        SayNot();
        if (_open)
        {
            bool doesIt = _doer is null && !noun.IsPlace && noun.Role != SignRole.Pointer && SaidBeforeItsDoer.Contains(verb);
            Say(doesIt ? noun.WithArticle : PortugueseVerbLinks.WithNoun(verb, noun));
            SayLater();
        }
        else if (_noun is { Spelled: true } && noun.Spelled)
        {
            Say(noun.Text); // "Ana Silva"
        }
        else if (noun.IsPlace)
        {
            Say(PortugueseVerbLinks.EndsSomewhere(verb) ? PortugueseVerbLinks.WithNoun(verb, noun) : PortugueseVerbLinks.At(noun));
        }
        else
        {
            string another = PortugueseVerbLinks.WithNoun(verb, noun);
            bool sameWay = _noun is null || another == noun.Text || another == noun.WithArticle;
            if (sameWay)
            {
                Comma();
            }

            Say(another);
        }

        _open = false;
    }

    private void SayLater()
    {
        Say(_later);
        _later = "";
    }

    private static SignWord? AsPronoun(PortuguesePerson? who) => who switch
    {
        PortuguesePerson.I => new(SignRole.Subject, "eu"),
        PortuguesePerson.We => new(SignRole.Subject, "nós"),
        _ => null,
    };

    private void Say(string text)
    {
        if (text.Length > 0)
        {
            _said.Add(text);
        }
    }

    /// <param name="before">How many of the last things said already belong to what comes after the comma.</param>
    private void Comma(int before = 0)
    {
        if (_said.Count > before && !_said[^(before + 1)].EndsWith(','))
        {
            _said[^(before + 1)] += ",";
        }
    }

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
