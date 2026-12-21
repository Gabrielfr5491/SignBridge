using System.Text.Json.Serialization;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Engine identifiers describing whether gloss-to-sentence synthesis came from Ollama LLM or the deterministic rule fallback.
/// </summary>
public static class GlossToSentenceEngine
{
    public const string OllamaLlm = "OLLAMA_LLM";
    public const string RuleBasedFallback = "RULE_BASED_FALLBACK";
    public const string ReviewRequired = "REVIEW_REQUIRED";
}

/// <summary>
/// Single classified sign gloss token carrying directional and facial non-manual markers.
/// </summary>
public sealed record GlossTokenInput(
    string ConceptId,
    string Gloss,
    string DirectionalVector = DirectionalVerbCodes.None,
    string? FacialExpressionHint = null,
    // Camera heuristics never set this. Only explicitly reviewed linguistic input may use it.
    bool FacialExpressionConfirmed = false);

/// <summary>
/// Input request for translating one or more sign gloss tokens into natural Portuguese or English speech/text.
/// </summary>
public sealed record GlossToSentenceRequest(
    IReadOnlyList<GlossTokenInput> Tokens,
    string SourceSignLocale = SignLocale.LibrasBr,
    string TargetLanguage = "pt-BR");

/// <summary>
/// Deterministic gloss-to-sentence synthesis result including telemetry for engine, fallback, and cache hits.
/// </summary>
public sealed record GlossToSentenceResult(
    string Sentence,
    string TargetLanguage,
    string SourceSignLocale,
    string Engine,
    bool UsedFallback,
    bool CacheHit,
    string? FallbackReason = null,
    bool RequiresReview = false,
    string? ReviewReason = null);

/// <summary>
/// Strict JSON Schema contract enforced on LLM sentence refinement outputs via <c>ChatResponseFormat.ForJsonSchema</c>.
/// </summary>
public sealed record LlmSentenceResponseSchema
{
    [JsonPropertyName("sentence")]
    public string Sentence { get; init; } = string.Empty;
}

/// <summary>
/// Abstraction for synthesizing fluent spoken-language sentences from classified sign glosses and spatial/facial cues.
/// </summary>
public interface IGlossToSentenceService
{
    Task<GlossToSentenceResult> SynthesizeAsync(
        GlossToSentenceRequest request,
        CancellationToken cancellationToken = default);
}

