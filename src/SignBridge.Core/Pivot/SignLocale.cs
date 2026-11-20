namespace SignBridge.Core.Pivot;

/// <summary>
/// Normalized language and regional dialect identifier (e.g., <c>LIBRAS-BR</c>, <c>LIBRAS-BA</c>, <c>LIBRAS-SP</c>, <c>ASL-US</c>).
/// </summary>
public readonly record struct SignLocale(string LanguageCode, string RegionCode)
{
    public const string Libras = "LIBRAS";
    public const string Asl = "ASL";

    public const string RegionBrazil = "BR";
    public const string RegionBahia = "BA";
    public const string RegionSaoPaulo = "SP";
    public const string RegionUnitedStates = "US";

    public const string LibrasBr = "LIBRAS-BR";
    public const string LibrasBa = "LIBRAS-BA";
    public const string LibrasSp = "LIBRAS-SP";
    public const string AslUs = "ASL-US";

    /// <summary>
    /// Default Brazilian Portuguese Sign Language locale (<c>LIBRAS-BR</c>).
    /// </summary>
    public static SignLocale DefaultLibras { get; } = new(Libras, RegionBrazil);

    /// <summary>
    /// Default American Sign Language locale (<c>ASL-US</c>).
    /// </summary>
    public static SignLocale DefaultAsl { get; } = new(Asl, RegionUnitedStates);

    /// <summary>
    /// Canonical hyphenated locale string (<c>{LanguageCode}-{RegionCode}</c>).
    /// </summary>
    public string Code => $"{LanguageCode}-{RegionCode}";

    /// <summary>
    /// Returns the default national region fallback for a supported sign language code.
    /// </summary>
    public static string DefaultRegionFor(string languageCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(languageCode);

        return languageCode.ToUpperInvariant() switch
        {
            Libras => RegionBrazil,
            Asl => RegionUnitedStates,
            _ => throw new ArgumentException($"Unsupported sign language code '{languageCode}'.", nameof(languageCode)),
        };
    }

    /// <summary>
    /// Parses a locale code such as <c>LIBRAS-BA</c>, <c>LIBRAS</c>, <c>ASL-US</c>, or <c>ASL</c>.
    /// </summary>
    public static SignLocale Parse(string localeCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localeCode);

        string[] parts = localeCode.Trim().Split('-', StringSplitOptions.None);
        if (parts.Length is < 1 or > 2)
        {
            throw new ArgumentException($"Invalid locale format '{localeCode}'. Expected '<LANG>' or '<LANG>-<REGION>'.", nameof(localeCode));
        }

        string language = parts[0].Trim().ToUpperInvariant();
        string defaultRegion = DefaultRegionFor(language);

        if (parts.Length == 1)
        {
            return new SignLocale(language, defaultRegion);
        }

        string region = parts[1].Trim().ToUpperInvariant();
        if (region.Length is < 2 or > 4 || !IsAsciiLettersOrDigits(region))
        {
            throw new ArgumentException($"Invalid region code '{parts[1]}' in locale '{localeCode}'.", nameof(localeCode));
        }

        return new SignLocale(language, region);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return Code;
    }

    private static bool IsAsciiLettersOrDigits(string value)
    {
        foreach (char ch in value)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
