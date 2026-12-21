namespace SignBridge.Api.Via1;

/// <summary>
/// Single sign token received by <c>POST /api/translate/gloss-to-sentence</c>.
/// </summary>
public sealed record GlossToSentenceTokenDto(
    string ConceptId,
    string? Gloss,
    string? DirectionalVector,
    string? FacialExpressionHint,
    bool FacialExpressionConfirmed = false);

/// <summary>
/// HTTP request contract for synchronous or asynchronous gloss-to-sentence synthesis.
/// </summary>
public sealed record GlossToSentenceHttpRequest(
    IReadOnlyList<GlossToSentenceTokenDto> Tokens,
    string? SourceSignLocale = null,
    string? TargetLanguage = null);

/// <summary>
/// HTTP response payload produced by <c>POST /api/translate/gloss-to-sentence</c>.
/// </summary>
public sealed record GlossToSentenceHttpResponse(
    string Sentence,
    string TargetLanguage,
    string SourceSignLocale,
    string Engine,
    bool UsedFallback,
    bool CacheHit,
    string? FallbackReason,
    bool RequiresReview = false,
    string? ReviewReason = null);

