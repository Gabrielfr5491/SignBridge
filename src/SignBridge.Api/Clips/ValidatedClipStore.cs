using System.Collections.Frozen;
using SignBridge.Rigging3D.Export;

namespace SignBridge.Api.Clips;

/// <summary>
/// Serves strictly glTF 2.0–validated <c>.glb</c> animation clips for the 40 MVP concepts and 26 alphabet letters.
/// </summary>
public sealed class ValidatedClipStore
{
    private readonly FrozenDictionary<string, GeneratedGlbClip> _conceptClips;
    private readonly FrozenDictionary<char, GeneratedGlbClip> _letterClips;

    public ValidatedClipStore()
    {
        MvpClipLibrary library = MvpClipLibraryGenerator.GenerateAllMvpClips();

        foreach (GeneratedGlbClip clip in library.ConceptClips.Values)
        {
            EnsureValidated(clip);
        }

        foreach (GeneratedGlbClip clip in library.LetterClips.Values)
        {
            EnsureValidated(clip);
        }

        _conceptClips = library.ConceptClips.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _letterClips = library.LetterClips.ToFrozenDictionary();
    }

    public int ConceptClipCount => _conceptClips.Count;

    public int LetterClipCount => _letterClips.Count;

    /// <summary>
    /// Looks up a validated concept clip by <c>conceptId</c> (with or without a <c>.glb</c> suffix).
    /// </summary>
    public bool TryGetConceptClip(string rawConceptId, out GeneratedGlbClip? clip)
    {
        if (string.IsNullOrWhiteSpace(rawConceptId))
        {
            clip = null;
            return false;
        }

        string normalized = StripGlbSuffix(rawConceptId).ToUpperInvariant();
        return _conceptClips.TryGetValue(normalized, out clip);
    }

    /// <summary>
    /// Looks up a validated fingerspelling letter clip (<c>A–Z</c>, with or without a <c>.glb</c> suffix).
    /// </summary>
    public bool TryGetLetterClip(string rawLetter, out GeneratedGlbClip? clip)
    {
        if (string.IsNullOrWhiteSpace(rawLetter))
        {
            clip = null;
            return false;
        }

        string normalized = StripGlbSuffix(rawLetter).ToUpperInvariant();
        if (normalized.Length != 1)
        {
            clip = null;
            return false;
        }

        return _letterClips.TryGetValue(normalized[0], out clip);
    }

    private static string StripGlbSuffix(string raw)
    {
        string trimmed = raw.Trim();
        return trimmed.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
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
