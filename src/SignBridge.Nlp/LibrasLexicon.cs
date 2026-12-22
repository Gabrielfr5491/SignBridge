using System.Collections.Frozen;
using System.Text;
using SignBridge.Core.Data;

namespace SignBridge.Nlp;

/// <summary>
/// Portuguese words and expressions with a sign in the avatar's Libras dictionary (<c>models/avatar-signs/words.tsv</c>).
/// </summary>
internal sealed class LibrasLexicon
{
    private const int LongestExpression = 4;

    private static readonly Lazy<LibrasLexicon> LazyDefault = new(static () => Load(ModelFiles.Find("avatar-signs/words.tsv")));

    private readonly FrozenDictionary<string, string> _signs;

    private LibrasLexicon(FrozenDictionary<string, string> signs) => _signs = signs;

    /// <summary>Lexicon shipped with the application, loaded once.</summary>
    public static LibrasLexicon Default => LazyDefault.Value;

    public static LibrasLexicon Load(string path)
    {
        Dictionary<string, string> signs = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(path))
        {
            string[] columns = line.Split('\t');
            if (columns.Length != 2)
            {
                throw new InvalidDataException($"Malformed line in '{path}': '{line}'.");
            }

            signs[columns[0]] = columns[1];
        }

        return new LibrasLexicon(signs.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>
    /// Sign of a word. The accented spelling wins (<c>AVÓ</c> is not <c>AVÔ</c>); without accents the most frequent word is assumed.
    /// </summary>
    public string? FindWord(string surface, string asciiUpper) =>
        FindExactWord(surface) ?? _signs.GetValueOrDefault(asciiUpper);

    public string? FindExactWord(string surface) =>
        _signs.GetValueOrDefault(surface.Normalize(NormalizationForm.FormC).ToUpperInvariant());

    /// <summary>Longest expression starting at <paramref name="start"/> that has a sign of its own, such as <c>BOM DIA</c>.</summary>
    public (string Sign, int Length)? FindExpression(string[] asciiTokens, int start)
    {
        for (int length = Math.Min(LongestExpression, asciiTokens.Length - start); length >= 2; length--)
        {
            if (_signs.TryGetValue(string.Join(' ', asciiTokens, start, length), out string? sign))
            {
                return (sign, length);
            }
        }

        return null;
    }
}
