namespace SignBridge.Nlp;

/// <summary>What a sign does inside the sentence.</summary>
internal enum SignRole
{
    /// <summary>Eu, você, eles.</summary>
    Subject,

    /// <summary>Cartão, problema.</summary>
    Thing,

    /// <summary>Professor, mãe: also said of somebody.</summary>
    Person,

    /// <summary>Brasil, Ana.</summary>
    Name,

    /// <summary>Isso, ninguém.</summary>
    Pointer,

    /// <summary>Cansado, fome, alto.</summary>
    Quality,

    /// <summary>Querer, tomar banho.</summary>
    Action,

    /// <summary>Não.</summary>
    Not,

    /// <summary>Onde, quanto.</summary>
    Question,

    /// <summary>Meu, seu.</summary>
    Owner,

    /// <summary>Esse, outro, dois.</summary>
    Which,

    /// <summary>Muito, mais.</summary>
    HowMuch,

    /// <summary>Hoje, sempre, devagar.</summary>
    Adverb,

    /// <summary>Mas, se.</summary>
    BeforeAClause,

    /// <summary>Com, para.</summary>
    BeforeANoun,

    /// <summary>Bom dia, por favor.</summary>
    Courtesy,

    /// <summary>Tanto faz.</summary>
    WholeSentence,
}

/// <summary>
/// One sign as a Portuguese word, or a few that work as one: "minha mãe", "conta de água", "tomar" with "banho".
/// </summary>
internal sealed record SignWord(SignRole Role, string Text)
{
    public PortuguesePerson Person { get; init; } = PortuguesePerson.HeOrYou;

    public bool Feminine { get; init; }

    public bool Plural { get; init; }

    /// <summary>What joins it to somebody: "ser", "estar" or "estar com".</summary>
    public string Linking { get; init; } = "";

    /// <summary>"Muito" in "muito cansado".</summary>
    public string Degree { get; init; } = "";

    /// <summary>What a verb always takes with it: "banho" in "tomar banho".</summary>
    public string Rest { get; init; } = "";

    /// <summary>Who receives the action: "você" in "eu ajudo você".</summary>
    public SignWord? Receiver { get; init; }

    /// <summary>It is done to oneself: "apresentar-se".</summary>
    public bool ToOneself { get; init; }

    /// <summary>It already says which one: "meu cartão", "esse cartão", "dois cartões".</summary>
    public bool Determined { get; init; }

    /// <summary>It came inside the sign of a verb, and not as a sign of its own.</summary>
    public bool Inside { get; init; }

    /// <summary>"Tem" is about nobody: "tem vaga".</summary>
    public bool AboutNobody { get; init; }

    /// <summary>It has no sign and was spelled with the hand.</summary>
    public bool Spelled { get; init; }

    /// <summary>The word that decides how the others agree: "cartão" in "meu cartão de crédito".</summary>
    public string Head { get; init; } = Text;

    public bool IsNoun => Role is SignRole.Thing or SignRole.Person or SignRole.Name or SignRole.Pointer;

    public bool IsPlace => Role == SignRole.Thing && PortugueseWords.Places.Contains(Head);

    /// <summary>"Alto" and "surdo" may come right after a noun: "professor surdo".</summary>
    public bool Describes => Role == SignRole.Quality
        || (Role == SignRole.Person && !Determined && PortugueseWords.Lasting.Contains(Text));

    /// <summary>"O", "a", "os", "as", or nothing for what takes no article.</summary>
    public string Article => Role switch
    {
        SignRole.Thing or SignRole.Person when !Determined => PortugueseAgreement.Article(Feminine, Plural),
        SignRole.Name when !Spelled => PortugueseWords.ArticleOfName(Text),
        _ => "",
    };

    /// <summary>The noun with its article, if it takes one.</summary>
    public string WithArticle => PortugueseAgreement.Join("", Article) is { Length: > 0 } article ? $"{article} {Text}" : Text;

    public static SignWord Noun(SignRole role, string text) => new(role, text)
    {
        Feminine = role == SignRole.Name
            ? PortugueseWords.ArticleOfName(text) is "a" or "as"
                || (PortugueseWords.ArticleOfName(text).Length == 0 && text.EndsWith('a')) // Ana
            : PortugueseAgreement.IsFeminine(text),
        Plural = role != SignRole.Name && PortugueseAgreement.IsPlural(text),
        Person = role != SignRole.Name && PortugueseAgreement.IsPlural(text) ? PortuguesePerson.They : PortuguesePerson.HeOrYou,
        Linking = role == SignRole.Person ? "ser" : "",
    };
}
