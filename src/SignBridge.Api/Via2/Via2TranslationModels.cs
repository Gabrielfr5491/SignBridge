using SignBridge.Core.Pivot;
using SignBridge.Nlp;

namespace SignBridge.Api.Via2;

/// <summary>
/// HTTP payload accepted by <c>POST /api/translate/text-to-sign</c>.
/// </summary>
public sealed record TextToSignHttpRequest(
    string Text,
    string? SourceLanguage = "pt-BR",
    string? TargetSignLocale = SignLocale.LibrasBr,
    string? DisambiguationChoice = null);

/// <summary>
/// Single playable sign clip, fingerspelling word, or preserved uncovered span returned to the Angular viewer.
/// </summary>
public sealed record TextToSignPlaybackItemDto(
    string ConceptId,
    string Gloss,
    bool IsFingerspelling,
    string? FingerspellingWord,
    string DirectionalVector,
    string? FacialExpressionHint,
    string ValidationStatus,
    bool UsedRegionalFallback,
    string? ClipUrl,
    IReadOnlyList<string> LetterClipUrls,
    string TokenKind = TokenCoverageKinds.Sign,
    string? PreservedSurfaceText = null,
    string? SemanticRole = null);

/// <summary>
/// HTTP response returned by <c>POST /api/translate/text-to-sign</c>.
/// </summary>
public sealed record TextToSignHttpResponse(
    string NormalizedInput,
    string SourceLanguage,
    string TargetSignLocale,
    string Engine,
    bool UsedFallback,
    bool CacheHit,
    string? FallbackReason,
    float CrossFadeSeconds,
    IReadOnlyList<TextToSignPlaybackItemDto> Items,
    string CoverageStatus = PhraseCoverageStatuses.Covered,
    IReadOnlyList<string>? UntranslatedSpans = null,
    AmbiguityPrompt? AmbiguityPrompt = null,
    string? ReviewedVideoUrl = null,
    string? ReviewedCaptionVttUrl = null);
