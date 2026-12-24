using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// Whether a noun is masculine or feminine, one or many, and how the words around it follow: "a mão", "no Brasil",
/// "elas são professoras".
/// </summary>
internal static class PortugueseAgreement
{
    private static readonly string[] FeminineEndings =
        ["a", "ade", "ção", "são", "xão", "gem", "tude", "ite", "ose", "ese", "ise", "ie", "triz"];

    /// <summary>Feminine that does not follow the ending: "ele é ator", "ela é atriz".</summary>
    private static readonly FrozenDictionary<string, string> Women = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ator"] = "atriz",
        ["ateu"] = "ateia",
        ["avô"] = "avó",
        ["bisavô"] = "bisavó",
        ["bom"] = "boa",
        ["cru"] = "crua",
        ["dois"] = "duas",
        ["espanhol"] = "espanhola",
        ["europeu"] = "europeia",
        ["garçom"] = "garçonete",
        ["herói"] = "heroína",
        ["imperador"] = "imperatriz",
        ["judeu"] = "judia",
        ["juiz"] = "juíza",
        ["ladrão"] = "ladra",
        ["mau"] = "má",
        ["monge"] = "monja",
        ["nu"] = "nua",
        ["patrão"] = "patroa",
        ["plebeu"] = "plebeia",
        ["príncipe"] = "princesa",
        ["profeta"] = "profetisa",
        ["rei"] = "rainha",
        ["sacerdote"] = "sacerdotisa",
        ["seu"] = "sua",
        ["meu"] = "minha",
        ["nenhum"] = "nenhuma",
        ["algum"] = "alguma",
        ["um"] = "uma",
        ["esse"] = "essa",
        ["este"] = "esta",
        ["aquele"] = "aquela",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The same for men and women, although the ending would change.</summary>
    private static readonly FrozenSet<string> SameForAll = new[]
    {
        "afro", "anterior", "dentro", "exterior", "gênio", "inferior", "interior", "maior", "melhor", "menor", "piloto",
        "pior", "superior", "sênior", "longe", "perto",

        // Only men.
        "arcebispo", "bispo", "cavalheiro", "cavaleiro", "genro", "marido", "mordomo", "padrasto", "padrinho", "vigário",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The words that never change: "eles estão bem", "eles estão longe".</summary>
    private static readonly FrozenSet<string> SameForMany = new[]
    {
        "aqui", "aí", "ali", "bem", "cada", "dentro", "fora", "lá", "longe", "mal", "offline", "online", "perto", "cor-de-rosa",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string> Many = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["alemão"] = "alemães",
        ["capelão"] = "capelães",
        ["capitão"] = "capitães",
        ["caráter"] = "caracteres",
        ["cão"] = "cães",
        ["escrivão"] = "escrivães",
        ["pão"] = "pães",
        ["qualquer"] = "quaisquer",
        ["tabelião"] = "tabeliães",
        ["cidadão"] = "cidadãos",
        ["cristão"] = "cristãos",
        ["grão"] = "grãos",
        ["irmão"] = "irmãos",
        ["mão"] = "mãos",
        ["contramão"] = "contramãos",
        ["bênção"] = "bênçãos",
        ["abdômen"] = "abdomens",
        ["órfão"] = "órfãos",
        ["órgão"] = "órgãos",
        ["mal"] = "males",
        ["cônsul"] = "cônsules",
        ["gás"] = "gases",
        ["país"] = "países",
        ["juiz"] = "juízes",
        ["raiz"] = "raízes",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>What comes after these says something about the noun, and does not follow it.</summary>
    private static readonly FrozenSet<string> Links = new[]
    {
        "a", "ao", "com", "da", "das", "de", "do", "dos", "e", "em", "na", "no", "para", "pela", "pelo", "por", "sem",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <param name="noun">One or more words. The first one decides: "conta de água" is feminine.</param>
    public static bool IsFeminine(string noun)
    {
        string first = One(noun.Split(' ')[0]);
        if (PortugueseWords.Feminine.Contains(first) || PortugueseWords.Feminine.Contains(noun))
        {
            return true;
        }

        bool eitherOne = PortugueseWords.Masculine.Contains(first) || PortugueseWords.Masculine.Contains(noun)
            || (first.EndsWith("ista", StringComparison.Ordinal) && PortugueseWords.Persons.Contains(first));
        return !eitherOne
            && (FeminineEndings.Any(ending => first.EndsWith(ending, StringComparison.Ordinal))
                || (first.Length > 3 && first.EndsWith("dez", StringComparison.Ordinal))); // "surdez", but not the number
    }

    public static bool IsPlural(string noun)
    {
        string first = noun.Split(' ')[0];
        return first.Length > 2 && first.EndsWith('s') && !first.EndsWith("ês", StringComparison.Ordinal)
            && !PortugueseWords.OneEndingInS.Contains(first);
    }

    /// <summary>"Engenheiro civil" becomes "engenheiras civis".</summary>
    public static string Agree(string words, bool feminine, bool plural)
    {
        string one = EachUntilALink(words, feminine ? Woman : Man);
        return plural ? EachUntilALink(one, InPlural) : one;
    }

    /// <summary>"Conta de água" becomes "contas de água".</summary>
    public static string InPluralOf(string noun) => IsPlural(noun) ? noun : EachUntilALink(noun, InPlural);

    private static string EachUntilALink(string words, Func<string, string> change)
    {
        string[] each = words.Split(' ');
        for (int i = 0; i < each.Length && !Links.Contains(each[i]); i++)
        {
            each[i] = change(each[i]);
        }

        return string.Join(' ', each);
    }

    public static string Article(bool feminine, bool plural) => (feminine ? "a" : "o") + (plural ? "s" : "");

    /// <summary>"Em" and "o" make "no". Either one may be missing.</summary>
    public static string Join(string preposition, string article) => (preposition, article) switch
    {
        (_, "") => preposition,
        ("", _) => article,
        ("de", _) => "d" + article,
        ("em", _) => "n" + article,
        ("por", _) => "pel" + article,
        ("a", "a" or "as") => "à" + article[1..],
        ("a", _) => "a" + article,
        _ => $"{preposition} {article}",
    };

    /// <summary>"Inscrições" is about "inscrição", to know if it is feminine.</summary>
    private static string One(string word) =>
        !IsPlural(word) ? word
        : word.EndsWith("ões", StringComparison.Ordinal) ? word[..^3] + "ão"
        : word.EndsWith("ns", StringComparison.Ordinal) ? word[..^2] + "m"
        : word.EndsWith("zes", StringComparison.Ordinal) || word.EndsWith("res", StringComparison.Ordinal) ? word[..^2]
        : word[..^1];

    /// <summary>"Jurídica" becomes "jurídico", for a masculine noun.</summary>
    private static string Man(string word) => word switch
    {
        _ when !PortugueseWords.InTheFeminine.Contains(word) => word,
        "crua" or "motora" => word[..^1],
        "europeia" => "europeu",
        "portuguesa" => "português",
        _ => word[..^1] + "o",
    };

    private static string Woman(string man)
    {
        if (Women.TryGetValue(man, out string? woman))
        {
            return woman;
        }

        return SameForAll.Contains(man) ? man
            : man.EndsWith("ão", StringComparison.Ordinal) ? man[..^2] + "ã"
            : man.EndsWith('o') ? man[..^1] + "a"
            : man.EndsWith("or", StringComparison.Ordinal) ? man + "a"
            : man.EndsWith("ês", StringComparison.Ordinal) ? man[..^2] + "esa"
            : man;
    }

    private static string InPlural(string one)
    {
        if (SameForMany.Contains(one))
        {
            return one;
        }

        if (Many.TryGetValue(one, out string? many))
        {
            return many;
        }

        if (one.EndsWith('s'))
        {
            return one.EndsWith("ês", StringComparison.Ordinal) ? one[..^2] + "eses" : one;
        }

        string stem = one[..^1];
        bool accented = stem.Any(static letter => "áâéêíóôú".Contains(letter, StringComparison.Ordinal));
        return one[^1] switch
        {
            'm' => stem + "ns",
            'r' when PortugueseWords.PluralWithS.Contains(one) => one + "s",
            'r' or 'z' => one + "es",
            'x' => one,
            'l' when one.EndsWith("al", StringComparison.Ordinal) || one.EndsWith("ul", StringComparison.Ordinal) => stem + "is",
            'l' when one.EndsWith("el", StringComparison.Ordinal) => accented ? stem + "is" : stem[..^1] + "éis",
            'l' when one.EndsWith("ol", StringComparison.Ordinal) => accented ? stem + "is" : stem[..^1] + "óis",
            'l' when one.EndsWith("il", StringComparison.Ordinal) => accented ? stem[..^1] + "eis" : stem + "s",
            'o' when one.EndsWith("ão", StringComparison.Ordinal) => stem[..^1] + "ões",
            _ => one + "s",
        };
    }
}
