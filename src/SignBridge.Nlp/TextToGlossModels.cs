using System.Text.Json.Serialization;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Engine identifiers describing whether a text-to-gloss synthesis came from Ollama LLM, the trained translation or the rules.
/// </summary>
public static class TextToGlossEngine
{
    public const string OllamaLlm = "OLLAMA_LLM";
    public const string RuleBasedFallback = "RULE_BASED_FALLBACK";

    /// <summary>The network trained with sentences that people translated to Libras.</summary>
    public const string TrainedTranslation = "TRAINED_TRANSLATION";
}

/// <summary>
/// Coverage classification for an individual token emitted by text-to-gloss synthesis.
/// </summary>
public static class TokenCoverageKinds
{
    public const string Sign = "SIGN";
    public const string FingerspellingName = "FINGERSPELLING_NAME";
    public const string PreservedNumberTime = "PRESERVED_NUMBER_TIME";
    public const string UncoveredText = "UNCOVERED_TEXT";
}

/// <summary>
/// Aggregate coverage status for a translated phrase.
/// </summary>
public static class PhraseCoverageStatuses
{
    public const string Covered = "COVERED";
    public const string Partial = "PARTIAL";
    public const string Uncovered = "UNCOVERED";
    public const string Ambiguous = "AMBIGUOUS";
}

/// <summary>
/// Disambiguation option presented only when context changes sign meaning.
/// </summary>
public sealed record AmbiguityOption(
    string Id,
    string Label,
    string TargetConceptOrSense,
    bool IsCoveredInLibras);

/// <summary>
/// Contextual clarification prompt for genuinely polysemous terms.
/// </summary>
public sealed record AmbiguityPrompt(
    string Term,
    string Question,
    IReadOnlyList<AmbiguityOption> Options);

/// <summary>
/// Input request for translating Portuguese or English natural text into an ordered sequence of MVP concept/gloss tokens.
/// </summary>
public sealed record TextToGlossRequest(
    string Text,
    string SourceLanguage = "pt-BR",
    string TargetSignLocale = SignLocale.LibrasBr,
    string? DisambiguationChoice = null);

/// <summary>
/// Single output unit in a synthesized sign sequence (either a known MVP concept, fingerspelling, or preserved uncovered span).
/// <paramref name="SignName"/> names the Libras dictionary sign to show when it is more specific than the concept's own sign.
/// </summary>
public sealed record GlossSequenceItem(
    string ConceptId,
    string Gloss,
    bool IsFingerspelling,
    string? FingerspellingWord,
    string DirectionalVector = DirectionalVerbCodes.None,
    string? FacialExpressionHint = null,
    string TokenKind = TokenCoverageKinds.Sign,
    string? PreservedSurfaceText = null,
    string? SemanticRole = null,
    string? SignName = null);

/// <summary>
/// Complete deterministic text-to-gloss synthesis result including cache/fallback telemetry, ambiguity, and coverage metadata.
/// </summary>
public sealed record TextToGlossResult(
    string NormalizedInput,
    string SourceLanguage,
    string TargetSignLocale,
    IReadOnlyList<GlossSequenceItem> Items,
    string Engine,
    bool UsedFallback,
    bool CacheHit,
    string? FallbackReason = null,
    AmbiguityPrompt? Ambiguity = null,
    string CoverageStatus = PhraseCoverageStatuses.Covered,
    IReadOnlyList<string>? UntranslatedSpans = null);

/// <summary>
/// Configuration for deterministic LLM inference (<c>Temperature = 0.1</c>, fixed <c>Seed = 42</c>) and fallback timeout.
/// </summary>
public sealed record DeterministicTextToGlossOptions(
    float Temperature = 0.1f,
    long Seed = 42L,
    int LlmTimeoutMs = 4000,
    string? ModelId = null,
    int MaxCacheEntries = 2048)
{
    public static DeterministicTextToGlossOptions Default { get; } = new();

    public DeterministicTextToGlossOptions Validate()
    {
        if (!float.IsFinite(Temperature) || Temperature < 0f || Temperature > 2f)
        {
            throw new ArgumentOutOfRangeException(nameof(Temperature), Temperature, "Temperature must be finite and in [0, 2].");
        }

        if (LlmTimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(LlmTimeoutMs), LlmTimeoutMs, "LlmTimeoutMs must be strictly positive.");
        }

        if (MaxCacheEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxCacheEntries), MaxCacheEntries, "MaxCacheEntries must be strictly positive.");
        }

        return this;
    }
}

/// <summary>
/// Strict JSON Schema contract enforced on LLM outputs via <c>ChatResponseFormat.ForJsonSchema</c>.
/// </summary>
public sealed record LlmGlossResponseSchema
{
    [JsonPropertyName("items")]
    public IReadOnlyList<LlmGlossTokenSchema> Items { get; init; } = [];
}

/// <summary>
/// Single token entry inside <see cref="LlmGlossResponseSchema"/>.
/// </summary>
public sealed record LlmGlossTokenSchema
{
    [JsonPropertyName("conceptId")]
    public string ConceptId { get; init; } = string.Empty;

    [JsonPropertyName("isFingerspelling")]
    public bool IsFingerspelling { get; init; }

    [JsonPropertyName("fingerspellingWord")]
    public string? FingerspellingWord { get; init; }

    [JsonPropertyName("directionalVector")]
    public string? DirectionalVector { get; init; }

    [JsonPropertyName("facialExpressionHint")]
    public string? FacialExpressionHint { get; init; }
}

/// <summary>
/// Abstraction for synthesizing ordered sign gloss sequences from natural text in PT-BR or EN-US.
/// </summary>
public interface ITextToGlossService
{
    Task<TextToGlossResult> SynthesizeAsync(TextToGlossRequest request, CancellationToken cancellationToken = default);
}
