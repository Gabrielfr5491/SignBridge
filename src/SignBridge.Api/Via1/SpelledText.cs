using System.Globalization;
using System.Text;
using SignBridge.ML;

namespace SignBridge.Api.Via1;

/// <summary>Words a person spells with the hand, because they have no sign: names, places, brands.</summary>
internal static class SpelledText
{
    public const int Longest = 40;

    /// <summary>"Gabriel da Silva" is written <c>G-A-B-R-I-E-L D-A S-I-L-V-A</c> in the study of Libras.</summary>
    public static Via1SignSuggestion Of(string text) => new()
    {
        Gloss = string.Join(' ', text.ToUpperInvariant().Split(' ').Select(static word => string.Join('-', word.Where(IsMade)))),
        Text = text,
        Spelled = true,
    };

    /// <summary>What the person typed, or null when it is not something that can be spelled.</summary>
    public static Via1SignSuggestion? Read(string typed)
    {
        if (typed.Any(char.IsSurrogate))
        {
            return null;
        }

        string text = string.Join(' ', typed.Normalize().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= Longest && text.Any(IsMade) && text.All(static c => IsMade(c) || c is ' ' or '-' or '\'' or '.')
            ? Of(text)
            : null;
    }

    /// <summary>What the person most likely meant: words of the list and, when they are not one of them, the letters that were read.</summary>
    public static IEnumerable<string> Readings(SpelledWord word) =>
        word.Words.Any(known => Letters(known) == Letters(word.Letters))
            ? word.Words
            : word.Words.Append(LibrasSignReader.Capitalized(word.Letters.ToLowerInvariant()));

    /// <summary>Without accents and spaces, which nobody makes with the hand.</summary>
    private static string Letters(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(static c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && IsMade(c))
        .Select(char.ToUpperInvariant));

    private static bool IsMade(char c) => char.IsAsciiLetterOrDigit(c) || c is >= 'À' and <= 'ÿ' and not '×' and not '÷';
}
