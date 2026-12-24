using System.Collections.Frozen;

namespace SignBridge.Nlp;

/// <summary>
/// The words of the sign list by how they behave inside a sentence, as written by hand in <c>portuguese-words.txt</c>.
/// </summary>
internal static class PortugueseWords
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Sections = Read();

    /// <summary>"Eu" and "cansado" make "eu estou cansado".</summary>
    public static FrozenSet<string> Passing { get; } = Sections["estar"];

    /// <summary>"Eu" and "fome" make "eu estou com fome".</summary>
    public static FrozenSet<string> Felt { get; } = Sections["estar com"];

    /// <summary>"Eu" and "diabetes" make "eu tenho diabetes".</summary>
    public static FrozenSet<string> Had { get; } = Sections["ter"];

    /// <summary>"Eu" and "alto" make "eu sou alto".</summary>
    public static FrozenSet<string> Lasting { get; } = Sections["ser"];

    /// <summary>"Eu" and "professor" make "eu sou professor".</summary>
    public static FrozenSet<string> Persons { get; } = Sections["person"];

    /// <summary>"A família", "a pessoa": people, but never what somebody is.</summary>
    public static FrozenSet<string> People { get; } = Sections["people"];

    /// <summary>"Aqui", "longe".</summary>
    public static FrozenSet<string> Where { get; } = Sections["where"];

    /// <summary>Only people are "cansado" or "feliz".</summary>
    public static FrozenSet<string> Feelings { get; } = Sections["feeling"];

    public static FrozenSet<string> Feminine { get; } = Sections["feminine"];

    public static FrozenSet<string> Masculine { get; } = Sections["masculine"];

    /// <summary>The list writes them for a woman or a feminine noun: "jurídica".</summary>
    public static FrozenSet<string> InTheFeminine { get; } = Sections["written in the feminine"];

    /// <summary>English words that only take an s: "banners".</summary>
    public static FrozenSet<string> PluralWithS { get; } = Sections["plural with s"];

    /// <summary>One thing, although it ends in s: "ônibus".</summary>
    public static FrozenSet<string> OneEndingInS { get; } = Sections["ending in s"];

    public static FrozenSet<string> Uncountable { get; } = Sections["uncountable"];

    public static FrozenSet<string> Places { get; } = Sections["place"];

    public static FrozenSet<string> Vehicles { get; } = Sections["vehicle"];

    public static FrozenSet<string> Relatives { get; } = Sections["relative"];

    public static FrozenSet<string> Prices { get; } = Sections["price"];

    /// <summary>Said before or after the sentence, separated by a comma.</summary>
    public static FrozenSet<string> Courtesies { get; } = Sections["courtesy"];

    public static FrozenSet<string> WholeSentences { get; } = Sections["whole sentence"];

    /// <summary>Words about when, how often or how. They do not take part in who does what.</summary>
    public static FrozenSet<string> Adverbs { get; } = Sections["adverb"];

    public static FrozenSet<string> BeforeAClause { get; } = Sections["before a clause"];

    public static FrozenSet<string> BeforeANoun { get; } = Sections["before a noun"];

    public static FrozenSet<string> Pointers { get; } = Sections["points at"];

    public static FrozenSet<string> NotActions { get; } = Sections["not a verb"];

    public static FrozenSet<string> ThingsInCapitals { get; } = Sections["written in capitals"];

    public static FrozenSet<string> Months { get; } = Sections["month"];

    /// <summary>"Brasil" is "o Brasil", "Bahia" is "a Bahia", and "Salvador" has no article.</summary>
    public static string ArticleOfName(string name)
    {
        string first = name.Split(' ')[0];
        foreach (string article in (string[])["o", "a", "os", "as"])
        {
            FrozenSet<string> names = Sections[$"names with {article}"];
            if (names.Contains(name))
            {
                return article;
            }
        }

        return first.Length > 2 && first.StartsWith("UF", StringComparison.Ordinal) ? "a"
            : first.Length > 2 && first.StartsWith("IF", StringComparison.Ordinal) ? "o"
            : Sections["names with os"].Contains(first) ? "os"
            : Sections["names with o"].Contains(first) ? "o"
            : Sections["names with a"].Contains(first) ? "a"
            : "";
    }

    private static FrozenDictionary<string, FrozenSet<string>> Read()
    {
        const string file = "portuguese-words.txt";
        using Stream words = typeof(PortugueseWords).Assembly.GetManifestResourceStream(file)
            ?? throw new InvalidOperationException($"{file} is not inside the assembly.");
        using var reader = new StreamReader(words);
        var sections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string> section = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('['))
            {
                sections[line.Trim('[', ']')] = section = [];
            }
            else if (!line.StartsWith('#'))
            {
                section.AddRange(line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
        }

        return sections.ToFrozenDictionary(
            static named => named.Key, static named => named.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);
    }
}
