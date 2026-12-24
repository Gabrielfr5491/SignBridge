using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// Portuguese says some signs with more than one word, and only the signs around them tell which one fits: "hora" is
/// "tempo" in "não tenho tempo", and "telefone" is "ligar" in "eu ligo para o médico".
/// </summary>
internal static class SignWordSenses
{
    private static readonly FrozenSet<string> NeedsTime = Set("ter precisar querer perder gastar");

    private static readonly FrozenSet<string> PlayedOrWatched = Set("ganhar perder assistir ver");

    /// <summary>"Eu nado bem", but "eu acho bom".</summary>
    private static readonly FrozenSet<string> DoneWell = Set(
        "nadar cantar falar dirigir cozinhar dançar jogar escrever ler dormir trabalhar desenhar tocar correr estudar ouvir explicar "
        + "enxergar atender sinalizar funcionar");

    /// <summary>"Eu fico bem" says how I am, and not how I do it.</summary>
    private static readonly FrozenSet<string> HowOneIs = Set("ser estar ficar sentir parecer continuar passar");

    /// <summary>What they take next is an action, so after them "ouvinte" is "ouvir".</summary>
    private static readonly FrozenSet<string> OnlyBeforeActions = Set("poder conseguir parar começar tentar dever");

    private static readonly FrozenSet<string> AlreadyCompared = Set("melhor pior maior menor diferente superior inferior");

    /// <summary>With nothing after them, what is missing is what is asked: "eu sei o que ele quer".</summary>
    private static readonly FrozenSet<string> NeedsAThing = Set(
        "fazer dizer falar querer comer beber comprar precisar procurar perder tomar pensar acontecer pedir significar trazer usar "
        + "vender achar");

    /// <summary>"QUERER CASA SOZINHO" is living alone, and "IR CASA SOZINHO" is going home alone.</summary>
    private static readonly FrozenSet<string> BeforeLiving = Set(
        "querer gostar preferir desejar precisar poder conseguir odiar amar adorar acostumar aprender começar parar");

    /// <summary>Changes the words of a whole message in place.</summary>
    public static void Choose(List<SignWord> words)
    {
        for (int i = 0; i < words.Count; i++)
        {
            int joined = JoinWithTheOneBefore(words, i);
            i -= joined;
            if (joined == 0)
            {
                words[i] = Choose(words, i);
            }
        }
    }

    private static SignWord Choose(List<SignWord> words, int i)
    {
        SignWord word = words[i];
        SignWord? before = i > 0 ? words[i - 1] : null;
        SignWord? next = i + 1 < words.Count ? words[i + 1] : null;
        string done = before is { Role: SignRole.Action } ? before.Text : "";
        SignWord? further = before is { Role: SignRole.HowMuch } && i > 1 ? words[i - 2] : before;
        string doneSo = further is { Role: SignRole.Action } ? further.Text : ""; // "ELE FALAR MUITO BOM"
        return word switch
        {
            { Role: SignRole.Thing, Text: "hora" } when NeedsTime.Contains(done) && next?.Role != SignRole.Which =>
                SignWord.Noun(SignRole.Thing, "tempo"),
            { Role: SignRole.Quality, Text: "certo" } when done == "ter" => SignWord.Noun(SignRole.Thing, "certeza"),
            { Role: SignRole.Action, Text: "brincar" } when PlayedOrWatched.Contains(done) => SignWord.Noun(SignRole.Thing, "jogo"),
            { Role: SignRole.Quality, Text: "bem" or "mal" } when doneSo.Length > 0 && !HowOneIs.Contains(doneSo) =>
                new(SignRole.Adverb, $"{word.Degree} {word.Text}".TrimStart()),
            { Role: SignRole.Quality, Text: "bom" } when DoneWell.Contains(doneSo) && next is not { IsNoun: true } =>
                new(SignRole.Adverb, $"{word.Degree} bem".TrimStart()),
            { Role: SignRole.Person, Text: "ouvinte" } when OnlyBeforeActions.Contains(done)
                || next is { Role: SignRole.Thing or SignRole.Pointer } => new(SignRole.Action, "ouvir"),
            { Role: SignRole.Thing, Text: "telefone" } when CallsSomebody(words, i) => new(SignRole.Action, "ligar"),
            { Role: SignRole.Thing, Text: "quantidade" } when next?.Role != SignRole.Quality && done.Length == 0
                && before is not { Role: SignRole.Owner or SignRole.Which or SignRole.HowMuch } =>
                new(SignRole.Question, "quanto") { Head = word.Text },
            { Role: SignRole.Which, Head: "todo" } when EverybodyActs(words, i) =>
                new(SignRole.Subject, "todos") { Person = PortuguesePerson.They, Plural = true },
            { Role: SignRole.Thing, Text: "casa" } when LivesWithSomebody(words, i) => new(SignRole.Action, "morar"),
            { Role: SignRole.Quality, Text: "junto" } => Together(words, i),
            { Role: SignRole.Quality, Text: "igual" } when before is { Role: SignRole.Action or SignRole.Quality }
                && next is { Role: SignRole.Subject } or { IsNoun: true } => new(SignRole.BeforeANoun, "como"),
            { Role: SignRole.Question, Text: "que" } when IsMoreOrLess(before) || (i > 1 && IsMoreOrLess(words[i - 2])) =>
                new(SignRole.BeforeANoun, "do que"), // "MAIS VELHO QUE EU"
            { Role: SignRole.Quality, Degree: "" } when next is not null && next.Text.StartsWith("do que", StringComparison.Ordinal)
                && before?.Role != SignRole.HowMuch && !AlreadyCompared.Contains(word.Text) => word with { Degree = "mais" },
            _ => word,
        };
    }

    private static bool IsMoreOrLess(SignWord? word) => word is { Role: SignRole.HowMuch, Text: "mais" or "menos" };

    /// <summary>Two signs that are said as one: "NÓS TODO" is "nós todos", and "IR EMBORA" is only one going away.</summary>
    /// <returns>How many words went away.</returns>
    private static int JoinWithTheOneBefore(List<SignWord> words, int i)
    {
        if (i == 0)
        {
            return 0;
        }

        SignWord word = words[i];
        SignWord before = words[i - 1];
        switch (word)
        {
            case { Role: SignRole.Action, Text: "ir", Rest: "embora" } when before is { Role: SignRole.Action, Text: "ir", Rest: "" }:
                words.RemoveAt(i - 1);
                return 1;
            case { Role: SignRole.Which, Head: "todo" } when before is { Role: SignRole.Subject, Plural: true }:
                words[i - 1] = before with { Text = $"{before.Text} {(before.Feminine ? "todas" : "todos")}" };
                words.RemoveAt(i);
                return 1;
            case { Role: SignRole.Courtesy, Text: "obrigado" } when before is { Role: SignRole.HowMuch, Text: "muito" }:
                words[i - 1] = word with { Text = "muito obrigado" };
                words.RemoveAt(i);
                return 1;
            case { Role: SignRole.Thing, Text: "hora" } when before is { Role: SignRole.Question, Head: "quantidade" }:
                words[i - 1] = new(SignRole.Question, "quanto tempo");
                words.RemoveAt(i);
                return 1;
            case { Role: SignRole.Question, Text: "como" } when before is { Role: SignRole.BeforeANoun, Text: "sobre" }
                && i + 1 < words.Count && words[i + 1].Role == SignRole.Action:
                words[i - 1] = new(SignRole.BeforeANoun, "sobre como"); // "INFORMAÇÃO ASSUNTO COMO PAGAR" does not ask
                words.RemoveAt(i);
                return 1;
            case { Role: SignRole.Question, Text: "que" } when JoinsTwoClauses(words, i):
                words.RemoveAt(i); // whoever writes the clause puts it back
                return 1;
            case { Role: SignRole.Action, Text: "continuar" } when before is { Role: SignRole.Action, Receiver: null }
                && PortugueseVerbLinks.BeforeVerb(before.Text) is null && !(i + 1 < words.Count && words[i + 1].Role == SignRole.Action):
                (words[i - 1], words[i]) = (word, before); // "DORMIR CONTINUAR"
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>"EU QUERER QUE VOCÊ VIR" does not ask, and "EU SABER QUE ELE QUERER" does: "sei o que ele quer".</summary>
    private static bool JoinsTwoClauses(List<SignWord> words, int i)
    {
        if (words[i - 1] is not { Role: SignRole.Action } verb || i + 1 >= words.Count
            || !(words[i + 1].Role == SignRole.Subject || words[i + 1].IsNoun) || !SignWordOrder.Acts(words, i + 1))
        {
            return false;
        }

        SignWord last = words.Skip(i + 1).TakeWhile(static word => word.Role is not (SignRole.BeforeAClause or SignRole.Courtesy))
            .Last(static word => word.Role is not (SignRole.Adverb or SignRole.Not or SignRole.HowMuch));
        bool asksWhat = PortugueseVerbLinks.SaysAQuestion(verb.Text) && last.Role == SignRole.Action && NeedsAThing.Contains(last.Text);
        return PortugueseVerbLinks.Wishes(verb.Text) || (PortugueseVerbLinks.Thinks(verb.Text) && !asksWhat);
    }

    /// <summary>"EU TELEFONE MÉDICO" and "EU TELEFONE AMANHÃ", but not "EU TELEFONE QUEBRAR".</summary>
    private static bool CallsSomebody(List<SignWord> words, int i)
    {
        SignWord? before = i > 0 ? words[i - 1] : null;
        SignWord? next = i + 1 < words.Count ? words[i + 1] : null;
        bool somebodyBefore = before?.Role == SignRole.Subject;
        if (next is null || !(somebodyBefore || before is { Role: SignRole.Action, Text: "querer" or "precisar" }))
        {
            return false;
        }

        return (SignWordOrder.IsSomebody(next) || (next.Role == SignRole.Adverb && somebodyBefore))
            && !words.Skip(i + 1)
                .TakeWhile(static word => word.Role is not (SignRole.BeforeAClause or SignRole.Courtesy))
                .Any(static word => word.Role is SignRole.Action or SignRole.Quality);
    }

    /// <summary>"TODO SABER" is "todos sabem", but "TODO TRABALHO TERMINAR" is about the work.</summary>
    private static bool EverybodyActs(List<SignWord> words, int i) =>
        i + 1 < words.Count && words[i + 1].Role == SignRole.Action && !(i + 2 < words.Count && words[i + 2].Role == SignRole.Action)
        && (i == 0 || words[i - 1].Role is SignRole.BeforeAClause or SignRole.Courtesy or SignRole.Adverb);

    /// <summary>The house is also the sign for living: "EU CASA SOZINHO", "VOCÊ CASA COM QUEM".</summary>
    private static bool LivesWithSomebody(List<SignWord> words, int i)
    {
        bool withWhom = i + 1 < words.Count
            && words[i + 1] is { Text: "sozinho" or "junto" or "com" or "comigo" or "contigo" or "conosco" }
                or { Role: SignRole.Question, Text: "quem" };
        SignWord? before = words[..i].FindLast(static word => word.Role is not (SignRole.Not or SignRole.Adverb));
        return withWhom && (before is null ? words[i + 1].Role != SignRole.Question // "CASA QUEM" asks whose it is
            : before.Role is SignRole.Subject or SignRole.Person or SignRole.Name
                || (before.Role == SignRole.Action && BeforeLiving.Contains(before.Text)));
    }

    /// <summary>"Eu trabalho junto com você", "nós vamos juntos".</summary>
    private static SignWord Together(List<SignWord> words, int i)
    {
        if (i + 1 < words.Count && words[i + 1] is { Role: SignRole.BeforeANoun, Text: "com" })
        {
            words.RemoveAt(i + 1);
            return new(SignRole.BeforeANoun, "junto com");
        }

        if (i + 1 < words.Count && SignWordOrder.IsSomebody(words[i + 1]) && !SignWordOrder.Acts(words, i + 1))
        {
            return new(SignRole.BeforeANoun, "junto com");
        }

        int verb = words.FindIndex(0, i, static word => word.Role == SignRole.Action);
        SignWord[] doers = [.. words.Take(Math.Max(verb, 0)).Where(SignWordOrder.IsSomebody)];
        return verb < 0 ? words[i]
            : new(SignRole.Adverb, doers.Length == 0 ? "junto" : PortugueseAgreement.Agree(
                "junto", Array.TrueForAll(doers, static who => who.Feminine), doers.Length > 1 || doers[0].Plural));
    }

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
