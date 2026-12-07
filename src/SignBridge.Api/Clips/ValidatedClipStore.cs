using System.Collections.Frozen;
using System.Security.Cryptography;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Api.Clips;

/// <summary>
/// Serves strictly glTF 2.0–validated <c>.glb</c> animation clips indexed by <c>(Locale, ConceptId/Letter)</c>
/// with hierarchical locale fallback and precomputed strong SHA-256 <c>ETag</c> headers.
/// </summary>
public sealed class ValidatedClipStore
{
    public sealed record ClipEntry(GeneratedGlbClip Clip, string ETag);

    private readonly FrozenDictionary<(string Locale, string ConceptId), ClipEntry> _conceptClips;
    private readonly FrozenDictionary<(string Locale, char Letter), ClipEntry> _letterClips;

    public ValidatedClipStore()
    {
        MvpLocalizedClipLibrary library = MvpClipLibraryGenerator.GenerateLocalizedMvpClips();

        var concepts = new Dictionary<(string Locale, string ConceptId), ClipEntry>(library.ConceptClips.Count);
        foreach (((string locale, string conceptId), GeneratedGlbClip clip) in library.ConceptClips)
        {
            EnsureValidated(clip);
            concepts[(locale.ToUpperInvariant(), conceptId.ToUpperInvariant())] =
                new ClipEntry(clip, ComputeStrongETag(clip.GlbBytes.Span));
        }

        var letters = new Dictionary<(string Locale, char Letter), ClipEntry>(library.LetterClips.Count);
        foreach (((string locale, char letter), GeneratedGlbClip clip) in library.LetterClips)
        {
            EnsureValidated(clip);
            letters[(locale.ToUpperInvariant(), char.ToUpperInvariant(letter))] =
                new ClipEntry(clip, ComputeStrongETag(clip.GlbBytes.Span));
        }

        _conceptClips = concepts.ToFrozenDictionary();
        _letterClips = letters.ToFrozenDictionary();
        SupportedLocalesCount = concepts.Keys.Select(static k => k.Locale).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }

    public int ConceptClipCount => _conceptClips.Keys
        .Where(static k => string.Equals(k.Locale, SignLocale.LibrasBr, StringComparison.Ordinal))
        .Count();

    public int LetterClipCount => _letterClips.Keys
        .Where(static k => string.Equals(k.Locale, SignLocale.LibrasBr, StringComparison.Ordinal))
        .Count();

    public int TotalLocalizedClipCount => _conceptClips.Count + _letterClips.Count;

    public int SupportedLocalesCount { get; }

    /// <summary>
    /// Looks up a validated concept clip using the default neutral locale (<c>LIBRAS-BR</c>).
    /// </summary>
    public bool TryGetConceptClip(string rawConceptId, out GeneratedGlbClip? clip)
    {
        return TryGetConceptClip(rawConceptId, locale: null, out clip, out _);
    }

    /// <summary>
    /// Looks up a validated concept clip by <c>conceptId</c> and <c>locale</c> with hierarchical fallback
    /// (<c>exact locale</c> → <c>language base</c> → <c>LIBRAS-BR</c>).
    /// </summary>
    public bool TryGetConceptClip(
        string rawConceptId,
        string? locale,
        out GeneratedGlbClip? clip,
        out string etag)
    {
        clip = null;
        etag = string.Empty;
        if (string.IsNullOrWhiteSpace(rawConceptId))
        {
            return false;
        }

        string normalizedConcept = StripGlbSuffix(rawConceptId).ToUpperInvariant();
        foreach (string candidateLocale in EnumerateFallbackLocales(locale))
        {
            if (_conceptClips.TryGetValue((candidateLocale, normalizedConcept), out ClipEntry? entry))
            {
                clip = entry.Clip;
                etag = entry.ETag;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Looks up a validated fingerspelling letter clip (<c>A–Z</c>) using the default neutral locale (<c>LIBRAS-BR</c>).
    /// </summary>
    public bool TryGetLetterClip(string rawLetter, out GeneratedGlbClip? clip)
    {
        return TryGetLetterClip(rawLetter, locale: null, out clip, out _);
    }

    /// <summary>
    /// Looks up a validated fingerspelling letter clip (<c>A–Z</c>) by <paramref name="locale"/> with hierarchical fallback.
    /// </summary>
    public bool TryGetLetterClip(
        string rawLetter,
        string? locale,
        out GeneratedGlbClip? clip,
        out string etag)
    {
        clip = null;
        etag = string.Empty;
        if (string.IsNullOrWhiteSpace(rawLetter))
        {
            return false;
        }

        string normalized = StripGlbSuffix(rawLetter).ToUpperInvariant();
        if (normalized.Length != 1)
        {
            return false;
        }

        char ch = normalized[0];
        foreach (string candidateLocale in EnumerateFallbackLocales(locale))
        {
            if (_letterClips.TryGetValue((candidateLocale, ch), out ClipEntry? entry))
            {
                clip = entry.Clip;
                etag = entry.ETag;
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumerateFallbackLocales(string? rawLocale)
    {
        if (!string.IsNullOrWhiteSpace(rawLocale))
        {
            SignLocale? parsed = TryParseLocale(rawLocale);
            if (parsed.HasValue)
            {
                yield return parsed.Value.Code;

                string langBase = string.Equals(parsed.Value.LanguageCode, SignLocale.Asl, StringComparison.Ordinal)
                    ? SignLocale.AslUs
                    : SignLocale.LibrasBr;

                if (!string.Equals(parsed.Value.Code, langBase, StringComparison.Ordinal))
                {
                    yield return langBase;
                }
            }
        }

        yield return SignLocale.LibrasBr;
    }

    private static SignLocale? TryParseLocale(string rawLocale)
    {
        try
        {
            return SignLocale.Parse(rawLocale);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string StripGlbSuffix(string raw)
    {
        string trimmed = raw.Trim();
        return trimmed.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    private static string ComputeStrongETag(ReadOnlySpan<byte> bytes)
    {
        byte[] hash = SHA256.HashData(bytes);
        return $"\"{Convert.ToHexStringLower(hash[..16])}\"";
    }

    private static void EnsureValidated(GeneratedGlbClip clip)
    {
        GlbValidationResult verification = AvatarAnimationBuilder.ValidateGlb(clip.GlbBytes);
        if (!verification.IsValid)
        {
            throw new InvalidOperationException(
                $"Refusing to register unvalidated GLB clip '{clip.ClipId}': {string.Join("; ", verification.Errors)}");
        }
    }
}
