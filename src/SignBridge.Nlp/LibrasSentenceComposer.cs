using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <param name="Gloss">Name in the sign list, such as <c>QUERER</c>.</param>
/// <param name="Text">How it is written inside a Portuguese sentence, such as "querer", "água" or "Brasil".</param>
/// <param name="Spelled">It has no sign and was spelled with the hand, as names are.</param>
public sealed record LibrasWord(string Gloss, string Text, bool Spelled = false)
{
    /// <summary>
    /// The list tells apart signs with the same word by a note at the end: "fechar (porta)". It is not part of the sentence.
    /// </summary>
    public static string WithoutNote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int note = text.EndsWith(')') ? text.LastIndexOf(" (", StringComparison.Ordinal) : -1;
        return note > 0 ? text[..note] : text;
    }
}

/// <summary>
/// Writes the signs of a sentence, in the order they were made, as simple Portuguese: <c>EU QUERER ÁGUA</c> becomes
/// "Eu quero água." Rules only. What they do not cover stays as signed, so the message never says more than the signs.
/// </summary>
public static class LibrasSentenceComposer
{
    private static readonly FrozenSet<string> Greetings = Set("oi olá alô").Union(["bom dia", "boa tarde", "boa noite"])
        .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Said to another person, as in "repita, por favor". Buying or paying are not here: whoever signs them is asking to do it.
    /// </summary>
    private static readonly FrozenSet<string> AskedOfSomebody = Set(
        "abrir acalmar acordar aguardar ajudar anotar apagar arrumar assinar avisar buscar chamar conferir confirmar consertar continuar "
        + "copiar cuidar deixar desligar devolver digitar dizer entrar entregar enviar escrever escutar esperar explicar falar fazer "
        + "fechar guardar ler levantar levar ligar limpar mandar mexer mostrar olhar ouvir parar pegar perguntar preencher procurar "
        + "repetir responder sair segurar sentar seguir tentar tirar trazer verificar vir voltar");

    /// <summary>"Obrigado, entendi" does not thank for understanding.</summary>
    private static readonly FrozenSet<string> NotThankedFor = Set(
        "entender saber conseguir querer ter poder gostar precisar receber ir voltar pagar comprar lembrar esquecer chegar");

    private static readonly FrozenSet<string> ApologizedFor = Set(
        "incomodar atrasar demorar interromper atrapalhar perturbar errar assustar machucar confundir");

    /// <summary>They join two clauses without a comma.</summary>
    private static readonly FrozenSet<string> WithoutComma = Set("porque se enquanto ou caso nem quando");

    public static string Compose(IReadOnlyList<LibrasWord> signs)
    {
        ArgumentNullException.ThrowIfNull(signs);
        List<Part> parts = [];
        PortuguesePerson? who = null;
        List<List<SignWord>> clauses = [.. Split(SignWordReader.Read(signs))];
        for (int i = 0; i < clauses.Count; i++)
        {
            string before = i > 0 ? CourtesyOf(clauses[i - 1]) : "";
            string after = i + 1 < clauses.Count ? CourtesyOf(clauses[i + 1]) : "";
            bool thanks = SaysWhatFor(before, clauses[i]);
            Part written = AsksToDoIt(clauses[i], before == "por favor", after == "por favor")
                ? Write(clauses[i], PortuguesePerson.HeOrYou, PortugueseTense.Wished)
                : Write(clauses[i], thanks ? null : who);
            who = written.Who ?? who;
            parts.Add(thanks ? written with { Link = " " } : written);
        }

        return Join(parts);
    }

    private static string CourtesyOf(List<SignWord> clause) => clause is [{ Role: SignRole.Courtesy } said] ? said.Text : "";

    /// <summary>"OBRIGADO ESPERAR" is "obrigado por esperar", and "OBRIGADO DICA" is "obrigado pela dica".</summary>
    private static bool SaysWhatFor(string courtesy, List<SignWord> words)
    {
        bool thanks = courtesy.EndsWith("obrigado", StringComparison.Ordinal);
        if (!thanks && courtesy != "desculpa")
        {
            return false;
        }

        bool helped = words is [{ Role: SignRole.Subject, Inside: true, Text: "você" }, { Receiver.Text: "eu" or "nós" }, ..];
        bool done = words[0] is { Role: SignRole.Action } action
            && (thanks ? !NotThankedFor.Contains(action.Text) : ApologizedFor.Contains(action.Text));
        bool thing = words.TrueForAll(static word => word.Role is SignRole.Thing or SignRole.Pointer or SignRole.Owner or SignRole.Which
                or SignRole.Adverb || (word.Role == SignRole.Action && word.Receiver is null))
            && words[0].Role is SignRole.Thing or SignRole.Pointer or SignRole.Owner
            && words.Count(static word => word.IsNoun || word.Role == SignRole.Action) == 1
            && !words.Exists(static word => PortugueseWords.People.Contains(word.Head) || PortugueseWords.Relatives.Contains(word.Head));
        if (helped)
        {
            words.RemoveAt(0); // "por me ajudar"
        }
        else if (!done && !thing)
        {
            return false;
        }

        if (done && words.Count == 1)
        {
            words[0] = SignWordOrder.AsThing(words[0]); // "pela ajuda"
        }

        words.Insert(0, new(SignRole.BeforeANoun, words[0].Role == SignRole.Thing ? "pelo" : "por"));
        return true;
    }

    /// <summary>"POR_FAVOR REPETIR" is "por favor, repita", and "DEIXAR EU VER" is "deixe que eu veja".</summary>
    private static bool AsksToDoIt(List<SignWord> words, bool pleaseBefore, bool pleaseAfter)
    {
        if (words.Exists(static word => word.Role == SignRole.Question))
        {
            return false;
        }

        if (pleaseBefore && words is [{ Role: SignRole.Subject, Inside: true, Text: "você" }, { Receiver.Text: "eu" or "nós" }, ..])
        {
            words.RemoveAt(0); // "por favor, me ajude"
            return true;
        }

        if (words is [{ Role: SignRole.Action, Text: "permitir" or "deixar", Receiver: null } allow, var next, ..]
            && (next.Role == SignRole.Action || (next is { Role: SignRole.Subject, Inside: false } && SignWordOrder.Acts(words, 1))))
        {
            if (next.Role == SignRole.Action)
            {
                words[0] = allow with { Receiver = new(SignRole.Subject, "eu") { Person = PortuguesePerson.I } }; // "me deixe ver"
            }

            return true;
        }

        SignWord? first = words.Find(static word => word.Role is not (SignRole.Not or SignRole.Adverb));
        return (pleaseBefore || pleaseAfter) && first is { Role: SignRole.Action } && AskedOfSomebody.Contains(first.Text);
    }

    /// <param name="Text">Without a full stop or question mark.</param>
    /// <param name="Asks">It is a question.</param>
    /// <param name="Link">What goes between this part and the one before it.</param>
    /// <param name="Who">Who it is about.</param>
    private sealed record Part(string Text, bool Asks, string Link, PortuguesePerson? Who);

    /// <summary>One list for each clause or courtesy. A clause that follows another one begins with the word that joins them.</summary>
    private static IEnumerable<List<SignWord>> Split(List<SignWord> words)
    {
        List<SignWord> part = [];
        for (int i = 0; i < words.Count; i++)
        {
            SignWord word = words[i];
            if (word.Role is SignRole.Courtesy or SignRole.WholeSentence)
            {
                if (part.Count > 0)
                {
                    yield return part;
                }

                yield return Courtesy(words, ref i);
                part = [];
                continue;
            }

            if (part.Count == 0 && word.Role == SignRole.Not && IsAnAnswer(words, i))
            {
                yield return [new(SignRole.Courtesy, word.Text)]; // "não, eu quero água"
                continue;
            }

            word = AsLink(words, part, i) ?? word;
            if (part.Count > 0 && (word.Role == SignRole.BeforeAClause || AsksInside(words, part, i)))
            {
                yield return part;
                part = [];
            }

            part.Add(word);
        }

        if (part.Count > 0)
        {
            yield return part;
        }
    }

    /// <summary>
    /// "EU IR NÃO POR_QUE EU DOENTE" gives the reason, and "QUANDO EU CHEGAR 1S_AVISAR_2S" says when. Neither asks.
    /// </summary>
    private static SignWord? AsLink(List<SignWord> words, List<SignWord> part, int i)
    {
        if (words[i].Role != SignRole.Question)
        {
            return null;
        }

        List<SignWord> after = words[(i + 1)..];
        bool because = words[i].Text == "por que" && part.Exists(IsSaid) && after.Exists(IsSaid);
        bool when = words[i].Text == "quando" && part.Count == 0
            && Enumerable.Range(0, after.Count).Count(at => after[at].Role == SignRole.Subject && SignWordOrder.Acts(after, at)) > 1;
        return because ? new(SignRole.BeforeAClause, "porque")
            : when ? new(SignRole.BeforeAClause, "quando")
            : null;
    }

    private static bool IsSaid(SignWord word) => word.Role is SignRole.Action or SignRole.Quality or SignRole.Person;

    /// <summary>"OBRIGADO MUITO" is "muito obrigado", and "TUDO_BEM VOCÊ" is "tudo bem com você".</summary>
    private static List<SignWord> Courtesy(List<SignWord> words, ref int i)
    {
        SignWord courtesy = words[i];
        SignWord? next = i + 1 < words.Count ? words[i + 1] : null;
        if (next is { Role: SignRole.HowMuch, Text: "muito" })
        {
            i++;
            return [courtesy with { Text = $"muito {courtesy.Text}" }];
        }

        if (courtesy.Text == "tudo bem" && next is { Role: SignRole.Subject } && i + 2 == words.Count)
        {
            i++;
            return [courtesy with { Text = $"tudo bem {PortugueseVerbLinks.WithPronoun("com", next)}?" }];
        }

        return [courtesy];
    }

    /// <summary>"NÃO EU QUERER ÁGUA" answers no before it says something else.</summary>
    private static bool IsAnAnswer(List<SignWord> words, int i) =>
        i + 1 < words.Count && words[i + 1] is { Role: SignRole.Subject, Inside: false } && SignWordOrder.Acts(words, i + 1);

    /// <summary>"EU NÃO SABER ONDE BANHEIRO": the question is part of what is said.</summary>
    private static bool AsksInside(List<SignWord> words, List<SignWord> part, int i)
    {
        if (words[i].Role != SignRole.Question || part[^1] is not { Role: SignRole.Action } verb || !PortugueseVerbLinks.SaysAQuestion(verb.Text))
        {
            return false;
        }

        bool more = words.Skip(i + 1).Any(static word => word.Role is not (SignRole.Adverb or SignRole.Not or SignRole.HowMuch));
        bool aboutMe = part.Exists(static word => word is { Role: SignRole.Subject, Text: "eu" }) || part[0].Role == SignRole.Not;
        return more || (aboutMe && verb.Text is not ("falar" or "ver" or "procurar"));
    }

    /// <param name="first">The form of the first verb, when it is not the one the signs for the time tell.</param>
    private static Part Write(List<SignWord> words, PortuguesePerson? before, PortugueseTense? first = null)
    {
        if (words is [{ Role: SignRole.Courtesy or SignRole.WholeSentence } said])
        {
            return new(said.Text, Asks: false, ", ", Who: null);
        }

        string join = "";
        bool inside = words[0].Role == SignRole.Question && before is not null;
        if (words[0].Role == SignRole.BeforeAClause)
        {
            join = words[0].Text;
            words.RemoveAt(0);
        }

        first = join switch
        {
            "se" or "quando" => PortugueseTense.Supposed,
            "caso" or "embora" => PortugueseTense.Wished,
            _ => first,
        };
        (string text, bool asks, PortuguesePerson? who) = Clause(words, before, first);
        string link = inside || WithoutComma.Contains(join) ? " " : ", ";
        return new($"{join} {text}".Trim(), asks && !inside, link, who);
    }

    private static (string Text, bool Asks, PortuguesePerson? Who) Clause(
        List<SignWord> words, PortuguesePerson? before, PortugueseTense? first)
    {
        bool asksLast = words.Count > 0 && words[^1].Role == SignRole.Question;
        string question = LibrasQuestion.Take(words);
        if (question == "que" && words is [{ Role: SignRole.Quality } felt])
        {
            if (!asksLast)
            {
                return ($"que {felt.Text}!", false, null); // "QUE BOM"
            }

            question = "o que"; // "ERRADO QUE"
        }

        (bool past, bool future, bool onlyInTheVerb) = SignWordOrder.Times(words);
        SignWordOrder.Arrange(words, question);
        if (LibrasQuestion.WithoutAVerb(question, words, asksLast) is { } known)
        {
            return (known, true, null);
        }

        var clause = new LibrasClauseWriter(words, new(question, past, future, onlyInTheVerb, before, first));
        string text = clause.Write();
        bool asks = question.Length > 0 || clause.Asks;
        return ($"{LibrasQuestion.WithVerb(question, words)} {text}".Trim(), asks, clause.Who);
    }

    private static string Join(List<Part> parts)
    {
        string text = "";
        for (int i = 0; i < parts.Count; i++)
        {
            bool ended = text.Length > 0 && text[^1] is '?' or '!';
            string link = i == 0 ? "" : ended ? " " : parts[i].Link;
            text += link + (ended ? Capital(parts[i].Text) : parts[i].Text);
        }

        if (text.Length == 0)
        {
            return "";
        }

        bool greeted = parts is [.., { Text: var greeting }, { Text: "tudo bem" }] && Greetings.Contains(greeting);
        bool asked = parts is [.., { Text: var request, Who: PortuguesePerson.HeOrYou }, { Text: "por favor" }]
            && request.StartsWith("você ", StringComparison.Ordinal); // "você me ajuda, por favor?"
        bool asks = greeted || asked || parts.Exists(static part => part.Asks);
        return Capital(text) + (text[^1] is '.' or '!' or '?' ? "" : asks ? "?" : ".");
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
