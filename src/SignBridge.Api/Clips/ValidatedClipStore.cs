using System.Collections.Frozen;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Api.Clips;

/// <summary>
/// Serves strictly glTF 2.0–validated <c>.glb</c> animation clips with strong SHA-256 <c>ETag</c> headers.
/// Libras clips are the real signs of <see cref="LibrasSignLibrary"/>, built on first use and kept in a bounded cache;
/// ASL still uses procedural placeholders.
/// </summary>
public sealed class ValidatedClipStore : IDisposable
{
    public sealed record ClipEntry(GeneratedGlbClip Clip, string ETag);

    private const long MaxCachedBytes = 48 * 1024 * 1024;

    private readonly LibrasSignLibrary _signs;
    private readonly MemoryCache _librasClips = new(new MemoryCacheOptions { SizeLimit = MaxCachedBytes });
    private readonly FrozenDictionary<string, ClipEntry> _aslConcepts;
    private readonly FrozenDictionary<char, ClipEntry> _aslLetters;

    public ValidatedClipStore()
        : this(LibrasSignLibrary.Default)
    {
    }

    public ValidatedClipStore(LibrasSignLibrary signs)
    {
        _signs = signs;
        MvpClipLibrary asl = MvpClipLibraryGenerator.GenerateAllMvpClips();
        _aslConcepts = asl.ConceptClips.ToFrozenDictionary(static kv => kv.Key, static kv => ToEntry(kv.Value), StringComparer.OrdinalIgnoreCase);
        _aslLetters = asl.LetterClips.ToFrozenDictionary(static kv => kv.Key, static kv => ToEntry(kv.Value));

        // Fail at startup, not in the middle of a conversation, if the sign pack lost something the product always needs.
        string[] missing =
        [
            .. MvpSemanticSeedCatalog.Concepts.Where(c => !HasSign(signs.SignForConcept(c.ConceptId))).Select(static c => c.ConceptId),
            .. Enumerable.Range('A', 26).Select(static c => ((char)c).ToString()).Where(letter => !signs.Contains(letter)),
        ];
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"The avatar sign pack has no sign for: {string.Join(", ", missing)}");
        }
    }

    public int ConceptClipCount => MvpSemanticSeedCatalog.Concepts.Count;

    public int LetterClipCount => _aslLetters.Count;

    public int LibrasSignCount => _signs.SignNames.Count();

    public int TotalLocalizedClipCount => LibrasSignCount + _aslConcepts.Count + _aslLetters.Count;

    /// <summary>Sign languages with their own clips; regional Libras uses the national signs.</summary>
    public int SupportedLocalesCount => 2;

    /// <summary>
    /// Looks up the clip of a concept. <paramref name="direction"/> picks the "I to you" / "you to me" form of directional verbs.
    /// </summary>
    public ClipEntry? FindConceptClip(string rawConceptId, string? locale = null, string? direction = null)
    {
        string conceptId = StripGlbSuffix(rawConceptId);
        return IsAsl(locale)
            ? _aslConcepts.GetValueOrDefault(conceptId)
            : FindSignClip(_signs.SignForConcept(conceptId, direction ?? DirectionalVerbCodes.None));
    }

    /// <summary>Looks up a fingerspelling letter clip (<c>A–Z</c>).</summary>
    public ClipEntry? FindLetterClip(string rawLetter, string? locale = null)
    {
        string letter = StripGlbSuffix(rawLetter).ToUpperInvariant();
        if (letter.Length != 1 || letter[0] is < 'A' or > 'Z')
        {
            return null;
        }

        return IsAsl(locale) ? _aslLetters[letter[0]] : FindSignClip(letter);
    }

    /// <summary>Looks up a Libras dictionary sign by its exact name, such as <c>ÁGUA</c> or <c>BOM_DIA</c>.</summary>
    public ClipEntry? FindSignClip(string? rawSignName)
    {
        string signName = StripGlbSuffix(rawSignName ?? string.Empty);
        if (!_signs.Contains(signName))
        {
            return null;
        }

        return _librasClips.GetOrCreate(signName, cacheEntry =>
        {
            ClipEntry entry = ToEntry(_signs.BuildClip(signName)!);
            cacheEntry.Size = entry.Clip.GlbBytes.Length;
            return entry;
        });
    }

    /// <summary>Writes every Libras concept and letter clip to <paramref name="outputDirectory"/>.</summary>
    public IReadOnlyList<string> ExportLibrasTo(string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        List<string> written = [];
        void Write(string fileName, ClipEntry entry)
        {
            string path = Path.Combine(outputDirectory, fileName);
            File.WriteAllBytes(path, entry.Clip.GlbBytes.ToArray());
            written.Add(path);
        }

        foreach (ConceptNode concept in MvpSemanticSeedCatalog.Concepts)
        {
            Write($"concept_{concept.ConceptId.ToLowerInvariant()}.glb", FindConceptClip(concept.ConceptId)!);
        }

        for (char letter = 'a'; letter <= 'z'; letter++)
        {
            Write($"letter_{letter}.glb", FindLetterClip(letter.ToString())!);
        }

        return written;
    }

    public void Dispose() => _librasClips.Dispose();

    private bool HasSign(string? signName) => signName is not null && _signs.Contains(signName);

    private static bool IsAsl(string? rawLocale)
    {
        if (string.IsNullOrWhiteSpace(rawLocale))
        {
            return false;
        }

        try
        {
            return string.Equals(SignLocale.Parse(rawLocale).LanguageCode, SignLocale.Asl, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string StripGlbSuffix(string raw)
    {
        string trimmed = raw.Trim();
        return trimmed.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    // BuildGlb already refuses to return a clip that fails strict validation.
    private static ClipEntry ToEntry(GeneratedGlbClip clip)
    {
        byte[] hash = SHA256.HashData(clip.GlbBytes.Span);
        return new ClipEntry(clip, $"\"{Convert.ToHexStringLower(hash[..16])}\"");
    }
}
