using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SignBridge.Nlp;

/// <summary>
/// Splits a Portuguese sentence into words, numbers and punctuation. Money, hours, dates, percentages and written numbers
/// get one form: "R$ 12,50" becomes "12 reais e 50 centavos". So do the short forms people type on a phone, like "vc". Same
/// rules as <c>tools/libras_translation/text_tokens.py</c>, which prepares the sentences <c>LibrasTranslator</c> learns from.
/// </summary>
public static partial class PortugueseTokens
{
    private static readonly Dictionary<string, int> Units = new(StringComparer.Ordinal)
    {
        ["um"] = 1, ["uma"] = 1, ["dois"] = 2, ["duas"] = 2, ["tres"] = 3, ["quatro"] = 4, ["cinco"] = 5, ["seis"] = 6,
        ["sete"] = 7, ["oito"] = 8, ["nove"] = 9,
    };

    private static readonly Dictionary<string, int> Teens = new(StringComparer.Ordinal)
    {
        ["dez"] = 10, ["onze"] = 11, ["doze"] = 12, ["treze"] = 13, ["quatorze"] = 14, ["catorze"] = 14, ["quinze"] = 15,
        ["dezesseis"] = 16, ["dezessete"] = 17, ["dezoito"] = 18, ["dezenove"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new(StringComparer.Ordinal)
    {
        ["vinte"] = 20, ["trinta"] = 30, ["quarenta"] = 40, ["cinquenta"] = 50, ["sessenta"] = 60, ["setenta"] = 70,
        ["oitenta"] = 80, ["noventa"] = 90,
    };

    private static readonly Dictionary<string, int> Hundreds = new(StringComparer.Ordinal)
    {
        ["cem"] = 100, ["cento"] = 100, ["duzentos"] = 200, ["duzentas"] = 200, ["trezentos"] = 300, ["trezentas"] = 300,
        ["quatrocentos"] = 400, ["quatrocentas"] = 400, ["quinhentos"] = 500, ["quinhentas"] = 500, ["seiscentos"] = 600,
        ["seiscentas"] = 600, ["setecentos"] = 700, ["setecentas"] = 700, ["oitocentos"] = 800, ["oitocentas"] = 800,
        ["novecentos"] = 900, ["novecentas"] = 900,
    };

    private static readonly string[] Months =
    [
        "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro",
        "dezembro",
    ];

    private static readonly string[] Ordinals =
        ["primeir", "segund", "terceir", "quart", "quint", "sext", "sétim", "oitav", "non", "décim"];

    private static readonly Dictionary<string, string> ShortForms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["vc"] = "você", ["vcs"] = "vocês", ["cê"] = "você", ["tá"] = "está", ["ta"] = "está", ["tô"] = "estou",
        ["to"] = "estou", ["tava"] = "estava", ["pra"] = "para", ["pro"] = "para", ["pras"] = "para", ["pros"] = "para",
        ["vamo"] = "vamos", ["eh"] = "é", ["obg"] = "obrigado", ["vlw"] = "obrigado", ["blz"] = "beleza",
        ["pfv"] = "por favor", ["pfvr"] = "por favor", ["pq"] = "porque", ["q"] = "que", ["oq"] = "o que",
        ["oque"] = "o que", ["qm"] = "quem", ["qd"] = "quando", ["qdo"] = "quando", ["qnd"] = "quando", ["qto"] = "quanto",
        ["qnto"] = "quanto", ["qtos"] = "quantos", ["qts"] = "quantos", ["hj"] = "hoje", ["dps"] = "depois",
        ["agr"] = "agora", ["fds"] = "fim de semana", ["aq"] = "aqui", ["cmg"] = "comigo", ["ngm"] = "ninguém",
        ["nd"] = "nada", ["td"] = "tudo", ["tds"] = "todos", ["mto"] = "muito", ["mt"] = "muito", ["msm"] = "mesmo",
        ["tb"] = "também", ["tbm"] = "também", ["vdd"] = "verdade", ["msg"] = "mensagem", ["tel"] = "telefone",
        ["cel"] = "celular", ["ñ"] = "não", ["naum"] = "não",
    };

    /// <summary>"Um minuto" is one minute; "um documento" is any document.</summary>
    private static readonly HashSet<string> Counted = new(StringComparer.Ordinal)
    {
        "minuto", "hora", "semana", "mes", "ano", "real", "centavo", "comprimido", "capsula", "dose", "gota",
    };

    /// <summary>What a number already has, so that 40 takes 5 but not 15, and 100 takes 15.</summary>
    private enum Part
    {
        Unit,
        Ten,
        Hundred,
        Thousand,
        None,
    }

    public static IReadOnlyList<string> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = text.Normalize(NormalizationForm.FormC);
        text = Money().Replace(text, WriteMoney);
        text = Date().Replace(text, WriteDate);
        text = ClockWithColon().Replace(text, WriteClock);
        text = ClockWithLetter().Replace(text, WriteClock);
        text = Cpf().Replace(text, OnlyDigits);
        text = Phone().Replace(text, OnlyDigits);
        text = Thousands().Replace(text, OnlyDigits);
        text = Decimals().Replace(text, "$1 vírgula $2");
        text = Ordinal().Replace(text, WriteOrdinal);
        text = Percent().Replace(text, " porcento ");
        text = Minutes().Replace(text, " minutos ");
        text = WithoutNumber().Replace(text, "sem número");
        text = No().Replace(text, "não");
        text = With().Replace(text, "com ");
        text = Without().Replace(text, "sem ");
        text = To().Replace(text, "para ");
        return Simplify(JoinNumbers([.. Token().Matches(text).SelectMany(static match => LongForm(match.Value).Split(' '))]));
    }

    /// <summary>The word without accents, in lower case.</summary>
    public static string Fold(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        StringBuilder plain = new(word.Length);
        foreach (char letter in word.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(char.ToLowerInvariant(letter));
            }
        }

        return plain.ToString();
    }

    private static string WriteMoney(Match match)
    {
        string whole = match.Groups[1].Value.Replace(".", string.Empty, StringComparison.Ordinal);
        int cents = match.Groups[2].Success ? Number(match.Groups[2].Value.PadRight(2, '0')) : 0;
        if (cents > 0 && whole.All(static digit => digit == '0'))
        {
            return $" {cents} centavos ";
        }

        return cents > 0 ? $" {whole} reais e {cents} centavos " : $" {whole} reais ";
    }

    private static string WriteDate(Match match)
    {
        int day = Number(match.Groups[1].Value);
        int month = Number(match.Groups[2].Value);
        if (day is < 1 or > 31 || month is < 1 or > 12)
        {
            return match.Value;
        }

        string year = match.Groups[3].Success ? $" de {match.Groups[3].Value}" : string.Empty;
        return $"{day} de {Months[month - 1]}{year}";
    }

    private static string WriteClock(Match match)
    {
        int hours = Number(match.Groups[1].Value);
        int minutes = match.Groups[2].Success ? Number(match.Groups[2].Value) : 0;
        if (hours > 24 || minutes > 59)
        {
            return match.Value;
        }

        return minutes > 0 ? $" {hours} horas {minutes} minutos " : $" {hours} horas ";
    }

    private static string WriteOrdinal(Match match)
    {
        int number = Number(match.Groups[1].Value);
        if (number < 1 || number > Ordinals.Length)
        {
            return match.Groups[1].Value + " ";
        }

        return Ordinals[number - 1] + (match.Groups[2].Value == "ª" ? "a " : "o ");
    }

    private static string OnlyDigits(Match match) => string.Concat(match.Value.Where(char.IsAsciiDigit));

    /// <summary>TO and MT, in capitals, are states of Brazil.</summary>
    private static string LongForm(string word) =>
        word is "TO" or "MT" || !ShortForms.TryGetValue(word, out string? full) ? word
        : char.IsUpper(word[0]) ? char.ToUpperInvariant(full[0]) + full[1..]
        : full;

    private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>"De 8 em 8 horas" is "a cada 8 horas", and "a gente" is "nós".</summary>
    private static List<string> Simplify(List<string> words)
    {
        List<string> simpler = new(words.Count);
        int at = 0;
        while (at < words.Count)
        {
            bool starts = char.IsUpper(words[at][0]);
            if (at + 3 < words.Count && char.IsAsciiDigit(words[at + 1][0]) && words[at + 1] == words[at + 3]
                && Is(at, "de") && Is(at + 2, "em"))
            {
                simpler.AddRange([starts ? "A" : "a", "cada", words[at + 1]]);
                at += 4;
            }
            else if (at + 1 < words.Count && Is(at, "a") && Is(at + 1, "gente"))
            {
                simpler.Add(starts ? "Nós" : "nós");
                at += 2;
            }
            else
            {
                simpler.Add(words[at]);
                at++;
            }
        }

        return simpler;

        bool Is(int place, string word) => words[place].Equals(word, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Written numbers as digits. A lone "um" or "uma" is a number before a unit, and otherwise an article.</summary>
    private static List<string> JoinNumbers(string[] words)
    {
        string[] plain = [.. words.Select(Fold)];
        List<string> joined = new(words.Length);
        int start = 0;
        while (start < words.Length)
        {
            (int value, int end) = NumberAt(plain, start);
            if (end == start || (end == start + 1 && plain[start] is "um" or "uma" && !IsOne(plain, start)))
            {
                joined.Add(words[start]);
                start++;
            }
            else
            {
                joined.Add(value.ToString(CultureInfo.InvariantCulture));
                start = end;
            }
        }

        return joined;
    }

    private static bool IsOne(string[] plain, int at)
    {
        string next = at + 1 < plain.Length ? plain[at + 1] : string.Empty;
        string afterNext = at + 2 < plain.Length ? plain[at + 2] : string.Empty;
        return Counted.Contains(next) || (next == "vez" && afterNext is "por" or "ao" or "a" or "cada");
    }

    /// <summary>The number and the position after it, which is <paramref name="start"/> when there is no number there.</summary>
    private static (int Value, int End) NumberAt(string[] plain, int start)
    {
        int thousands = 0;
        int value = 0;
        Part last = Part.None;
        int end = start;
        for (int at = start; at < plain.Length; at++)
        {
            if (plain[at] == "e" && last != Part.None && at + 1 < plain.Length && Continues(plain[at + 1], last, thousands))
            {
                at++;
            }

            string word = plain[at];
            if (word == "mil" && thousands == 0 && last != Part.Thousand)
            {
                thousands = Math.Max(value, 1) * 1000;
                value = 0;
                last = Part.Thousand;
            }
            else if (Continues(word, last, thousands))
            {
                (int part, last) = ValueOf(word);
                value += part;
            }
            else
            {
                break;
            }

            end = at + 1;
        }

        return (thousands + value, end);
    }

    private static bool Continues(string word, Part last, int thousands)
    {
        (_, Part mine) = ValueOf(word);
        return mine == Part.None
            ? word == "mil" && thousands == 0 && last is not (Part.None or Part.Thousand)
            : mine < last && !(last == Part.Ten && Teens.ContainsKey(word));
    }

    private static (int Value, Part Size) ValueOf(string word) =>
        Units.TryGetValue(word, out int value) || Teens.TryGetValue(word, out value) ? (value, Part.Unit)
        : Tens.TryGetValue(word, out value) ? (value, Part.Ten)
        : Hundreds.TryGetValue(word, out value) ? (value, Part.Hundred)
        : (0, Part.None);

    [GeneratedRegex(@"R\$\s*([0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+)(?:,([0-9]{1,2}))?(?![0-9])")]
    private static partial Regex Money();

    [GeneratedRegex(@"(?<![0-9/])([0-9]{1,2})/([0-9]{1,2})(?:/([0-9]{4}))?(?![0-9/])")]
    private static partial Regex Date();

    [GeneratedRegex(@"(?<![0-9:])([0-9]{1,2}):([0-9]{2})(?:\s?[hH](?:oras?|rs?|s)?)?(?![\w:])")]
    private static partial Regex ClockWithColon();

    [GeneratedRegex(@"(?<![0-9])([0-9]{1,2})\s?[hH](?:oras?|rs?|s)?(?:\s?([0-9]{2})(?:\s?min(?:utos?)?)?)?(?!\w)")]
    private static partial Regex ClockWithLetter();

    [GeneratedRegex(@"(?<![0-9.,-])[0-9]{3}\.[0-9]{3}\.[0-9]{3}-[0-9]{2}(?![0-9])")]
    private static partial Regex Cpf();

    [GeneratedRegex(@"(?<![0-9])[0-9]{4,5}-[0-9]{4}(?![0-9])")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<![0-9.])[0-9]{1,3}(?:\.[0-9]{3})+(?![0-9.]*[0-9])")]
    private static partial Regex Thousands();

    [GeneratedRegex(@"([0-9]),([0-9]+)(?![0-9])")]
    private static partial Regex Decimals();

    [GeneratedRegex(@"(?<![0-9])([0-9]{1,2})\s?([ºª°])")]
    private static partial Regex Ordinal();

    [GeneratedRegex(@"\s?%")]
    private static partial Regex Percent();

    [GeneratedRegex(@"(?<=[0-9])\s?min(?!\w)")]
    private static partial Regex Minutes();

    [GeneratedRegex(@"(?<!\w)s/n(?!\w)")]
    private static partial Regex WithoutNumber();

    [GeneratedRegex(@"(?<!\w)n(?!\w|\.|\s*[0-9])")]
    private static partial Regex No();

    [GeneratedRegex(@"(?<!\w)c/")]
    private static partial Regex With();

    [GeneratedRegex(@"(?<!\w)s/")]
    private static partial Regex Without();

    [GeneratedRegex(@"(?<!\w)p/")]
    private static partial Regex To();

    [GeneratedRegex(@"[0-9]+|\p{L}+|[?!.,;:]")]
    private static partial Regex Token();
}
