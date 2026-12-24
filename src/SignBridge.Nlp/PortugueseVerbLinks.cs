using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>The little words between a verb and what comes after it: "preciso de", "moro no", "começo a".</summary>
internal static class PortugueseVerbLinks
{
    /// <summary>What goes between a verb and another one. A verb that is not here does not take another one after it.</summary>
    private static readonly FrozenDictionary<string, string> BeforeVerbs = Dictionary(
        ("", "querer precisar poder dever conseguir saber preferir desejar tentar ir vir sair deixar mandar evitar pretender "
            + "decidir esperar resolver aceitar permitir proibir odiar amar adorar costumar merecer planejar temer parecer adiantar "
            + "fazer ver ouvir valer buscar levar trazer escolher recusar negar dizer"),
        ("de", "gostar parar terminar acabar esquecer lembrar desistir cansar reclamar sofrer participar cuidar"),
        ("a", "começar aprender ajudar ensinar voltar obrigar acostumar forçar"),
        ("em", "pensar sonhar insistir acreditar concordar hesitar"),
        ("para", "pedir convidar ligar servir demorar faltar usar avisar lutar preparar chamar dar"),
        ("que", "ter"));

    /// <summary>"Eu estou esperando".</summary>
    private static readonly FrozenSet<string> WhileDoing = Set("estar ficar continuar andar viver");

    /// <summary>"Quero que você venha".</summary>
    private static readonly FrozenSet<string> Wishing = Set(
        "querer precisar pedir preferir esperar desejar permitir proibir evitar mandar deixar aceitar sugerir torcer exigir");

    /// <summary>"Acho que ele vem".</summary>
    private static readonly FrozenSet<string> Thinking = Set(
        "achar saber dizer falar pensar lembrar esquecer acreditar perceber descobrir entender ver ouvir explicar contar "
        + "responder prometer sonhar imaginar avisar sentir confirmar jurar informar parecer deduzir concluir garantir supor apostar "
        + "notar reparar afirmar declarar comunicar");

    /// <summary>After these, a question word begins another clause: "não sei onde fica o banheiro".</summary>
    private static readonly FrozenSet<string> BeforeAQuestion = Set(
        "saber dizer falar perguntar explicar mostrar entender lembrar esquecer ver descobrir procurar contar escolher");

    private static readonly FrozenDictionary<string, string> BeforeNouns = Dictionary(
        ("de", "precisar gostar desistir participar sofrer necessitar"),
        ("de o", "sair vir descer depender cuidar fugir reclamar lembrar duvidar desconfiar discordar arrepender"),
        ("em o", "entrar chegar morar nascer acreditar confiar pensar votar bater mexer investir interessar cadastrar inscrever "
            + "matricular"),
        ("para o", "ir voltar viajar olhar sorrir torcer"),
        ("com o", "brigar casar concordar sonhar combinar discutir preocupar acostumar divertir falar conversar"),
        ("a o", "obedecer pertencer agradecer"),
        ("o", "esquecer perder quebrar machucar cancelar bloquear desbloquear assinar preencher renovar abrir fechar desligar trancar "
            + "rasgar consertar devolver atualizar confirmar remarcar desmarcar adiar terminar ligar cortar queimar ferir"));

    /// <summary>What is done at a place: "trabalho no banco".</summary>
    private static readonly FrozenSet<string> DoneAtAPlace = Set(
        "trabalhar estudar dormir comer almoçar jantar viver ficar estar continuar parar passar esperar estacionar internar cair beber "
        + "brincar correr nadar andar jogar descansar lanchar sentar aparecer");

    private static readonly FrozenSet<string> DoneWithSomebody = Set("morar trabalhar estudar sair viajar jantar almoçar brincar jogar");

    /// <summary>"Eu dou água a você".</summary>
    private static readonly FrozenSet<string> GivenToSomebody = Set(
        "dar emprestar enviar mostrar pedir perguntar responder contar anunciar devolver entregar explicar dizer oferecer pagar "
        + "vender mandar ensinar agradecer obedecer");

    private static readonly FrozenSet<string> Languages = Set("Libras ASL");

    /// <summary>Null when the first verb does not take the second one.</summary>
    public static string? BeforeVerb(string verb) => BeforeVerbs.GetValueOrDefault(verb);

    public static bool TakesDoing(string verb) => WhileDoing.Contains(verb);

    public static bool Wishes(string verb) => Wishing.Contains(verb);

    public static bool Thinks(string verb) => Thinking.Contains(verb);

    public static bool SaysAQuestion(string verb) => BeforeAQuestion.Contains(verb);

    public static bool IsGivenToSomebody(string verb) => GivenToSomebody.Contains(verb);

    /// <summary>"Você leva documento para o banco", and not at the bank.</summary>
    public static bool EndsSomewhere(string verb) => verb is "levar" or "trazer" or "mandar" or "enviar" or "mudar" or "transferir";

    /// <summary>The noun as it comes after the verb: "de médico", "o cartão", "para o hospital", "água".</summary>
    public static string WithNoun(string verb, SignWord noun)
    {
        bool somebody = noun.Role == SignRole.Person || PortugueseWords.People.Contains(noun.Head)
            || PortugueseWords.Relatives.Contains(noun.Head);
        bool home = noun is { Text: "casa", Determined: false };
        if (PortugueseWords.Vehicles.Contains(noun.Text) && verb is "ir" or "vir" or "voltar" or "viajar" or "chegar" or "sair")
        {
            return $"de {noun.Text}";
        }

        if (noun.IsPlace && EndsSomewhere(verb))
        {
            return Join("para", noun, article: !home); // "a ambulância leva para o hospital"
        }

        if (verb is "falar" or "conversar" && !somebody && noun.Role != SignRole.Name)
        {
            return Join("sobre", noun, article: true);
        }

        if (Languages.Contains(noun.Text) || (verb == "ligar" && somebody))
        {
            return verb == "ligar" ? Join("para", noun, article: true)
                : BeforeNouns.GetValueOrDefault(verb) is "de" or "de o" ? $"de {noun.Text}"
                : verb is "falar" or "conversar" ? $"em {noun.Text}"
                : noun.Text;
        }

        if (somebody && GivenToSomebody.Contains(verb))
        {
            return Join("a", noun, article: true);
        }

        if ((somebody || noun.Spelled) && DoneWithSomebody.Contains(verb) && !(noun.Spelled && verb != "sair"))
        {
            return Join("com", noun, article: true);
        }

        if (BeforeNouns.TryGetValue(verb, out string? link))
        {
            string[] parts = link.Split(' ');
            string preposition = parts[0] == "o" ? "" : parts[0];
            return Join(preposition, noun, article: parts[^1] == "o" && !home);
        }

        return DoneAtAPlace.Contains(verb) && (noun.IsPlace || (noun.Role == SignRole.Name && !(noun.Spelled && verb == "continuar")))
            ? Join("em", noun, article: !home)
            : noun.Role == SignRole.Name && noun.Article.Length > 0 ? noun.WithArticle // "conheço o Brasil"
            : noun.Text;
    }

    /// <summary>"No banco", for a place that comes after the verb has all it needs.</summary>
    public static string At(SignWord place) => Join("em", place, article: place.Text != "casa");

    /// <summary>
    /// How the one who receives the action is written: "me" goes before the verb, and "você", "a você" or "com você"
    /// after it.
    /// </summary>
    /// <param name="thing">The verb is also done to a thing: "você me manda mensagem", but "você manda em mim".</param>
    public static (string Before, string After) WithReceiver(string verb, SignWord receiver, bool thing)
    {
        string preposition = verb switch
        {
            "falar" or "conversar" or "brigar" or "casar" or "concordar" or "sonhar" or "combinar" or "discutir" or "morar"
                or "trabalhar" or "estudar" or "ir" or "vir" or "viajar" or "sair" or "jogar" or "brincar" => "com",
            "precisar" or "gostar" or "lembrar" or "esquecer" or "cuidar" or "depender" or "desistir" or "duvidar"
                or "desconfiar" or "rir" => "de",
            "olhar" or "sorrir" or "torcer" => "para",
            "ligar" when receiver.Text is not ("eu" or "nós") => "para",
            "acreditar" or "confiar" or "pensar" or "votar" or "bater" => "em",
            "mandar" when !thing => "em",
            _ => "",
        };

        return preposition.Length > 0 ? ("", WithPronoun(preposition, receiver)) : receiver.Text switch
        {
            "eu" => ("me", ""),
            "nós" => ("nos", ""),
            _ when GivenToSomebody.Contains(verb) && (thing || verb is not "ensinar") => ("", WithPronoun("a", receiver)),
            _ => ("", receiver.WithArticle),
        };
    }

    /// <summary>"Comigo", "de mim", "dele", "a você", "por causa dele".</summary>
    public static string WithPronoun(string preposition, SignWord somebody)
    {
        int last = preposition.LastIndexOf(' ');
        return somebody.Role != SignRole.Subject ? WithPreposition(preposition, somebody, article: true) // "ao médico"
            : preposition[..(last + 1)] + AfterOneWord(preposition[(last + 1)..], somebody);
    }

    private static string AfterOneWord(string preposition, SignWord somebody) => (preposition, somebody.Text) switch
    {
        ("como" or "que", _) => $"{preposition} {somebody.Text}", // "do que eu"
        ("com", "eu") => "comigo",
        ("com", "nós") => "conosco",
        ("entre" or "até", "eu") => $"{preposition} eu",
        (_, "eu") => $"{preposition} mim",
        ("de", ['e', ..]) => "d" + somebody.Text, // "dele", "dessa pessoa"
        ("em", ['e', ..]) => "n" + somebody.Text,
        _ => $"{preposition} {somebody.Text}",
    };

    /// <summary>After a preposition that was signed: "com o médico", "com cartão", "sem dinheiro", "por causa da chuva".</summary>
    public static string WithPreposition(string preposition, SignWord noun)
    {
        string[] parts = preposition.Split(' ');
        string last = parts[^1];
        string before = string.Join(' ', parts[..^1]);
        bool somebody = noun.Role is SignRole.Person or SignRole.Name || PortugueseWords.People.Contains(noun.Head);
        bool article = noun.Text != "casa" && last switch
        {
            "sem" or "por" or "como" => false,
            "com" => somebody,
            "de" => somebody || noun.IsPlace || before.Length > 0,
            _ => true,
        };
        return WithPreposition(preposition, noun, article);
    }

    private static string WithPreposition(string preposition, SignWord noun, bool article)
    {
        int last = preposition.LastIndexOf(' ');
        string joined = preposition[(last + 1)..];
        return preposition[..(last + 1)] + Join(joined == "pelo" ? "por" : joined, noun, article);
    }

    /// <summary>"De" with "meu trabalho" is "do meu trabalho", and with "esse carro" is "desse carro".</summary>
    public static string Join(string preposition, SignWord noun, bool article)
    {
        string first = noun.Text.Split(' ')[0];
        if (preposition is "de" or "em" && first is "esse" or "essa" or "esses" or "essas" or "este" or "esta" or "estes" or "estas"
            or "aquele" or "aquela" or "aqueles" or "aquelas" or "isso" or "isto" or "aquilo")
        {
            return (preposition == "de" ? "d" : "n") + noun.Text;
        }

        bool owned = first is "meu" or "minha" or "meus" or "minhas" or "seu" or "sua" or "seus" or "suas" or "nosso" or "nossa"
            or "nossos" or "nossas";
        string which = owned
            ? preposition is "de" or "em" ? PortugueseAgreement.Article(noun.Feminine, noun.Plural) : ""
            : article || noun.Role == SignRole.Name ? noun.Article : "";
        string joined = PortugueseAgreement.Join(preposition, which);
        return joined.Length > 0 ? $"{joined} {noun.Text}" : noun.Text;
    }

    private static FrozenDictionary<string, string> Dictionary(params (string Link, string Verbs)[] groups) =>
        groups.SelectMany(static group => group.Verbs.Split(' ').Select(verb => (verb, group.Link)))
            .ToFrozenDictionary(static pair => pair.verb, static pair => pair.Link, StringComparer.Ordinal);

    private static FrozenSet<string> Set(string words) => words.Split(' ').ToFrozenSet(StringComparer.Ordinal);
}
