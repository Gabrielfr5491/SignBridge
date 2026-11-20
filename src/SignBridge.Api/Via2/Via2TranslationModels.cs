using SignBridge.Core.Pivot;

namespace SignBridge.Api.Via2;

/// <summary>
/// HTTP payload accepted by <c>POST /api/translate/text-to-sign</c>.
/// </summary>
public sealed record TextToSignHttpRequest(
    string Text,
    string? SourceLanguage = "pt-BR",
    string? TargetSignLocale = SignLocale.LibrasBr);

/// <summary>
/// Single playable sign clip or fingerspelling word item returned to the Angular 3D avatar viewer.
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
    IReadOnlyList<string> LetterClipUrls);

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
    IReadOnlyList<TextToSignPlaybackItemDto> Items);
