using MessagePack;

namespace SignBridge.Core.Contracts;

/// <summary>
/// Immutable translation payload emitted immediately as a provisional gloss and asynchronously refined by NLP/LLM.
/// </summary>
[MessagePackObject]
public sealed record UnifiedTranslationResult
{
    [Key("sessionId")]
    public required string SessionId { get; init; }

    [Key("timestampMs")]
    public required long TimestampMs { get; init; }

    [Key("conceptId")]
    public required string ConceptId { get; init; }

    [Key("provisionalGloss")]
    public required string ProvisionalGloss { get; init; }

    [Key("refinedSentence")]
    public string? RefinedSentence { get; init; }

    [Key("sourceLanguage")]
    public required string SourceLanguage { get; init; }

    [Key("targetLanguage")]
    public required string TargetLanguage { get; init; }

    [Key("directionalVector")]
    public string? DirectionalVector { get; init; }

    [Key("confidence")]
    public float Confidence { get; init; }

    [Key("isFinal")]
    public bool IsFinal { get; init; }

    [Key("sequenceId")]
    public long SequenceId { get; init; }

    [Key("tokenCount")]
    public int TokenCount { get; init; } = 1;

    [Key("sentenceTokens")]
    public IReadOnlyList<RecognizedSentenceToken>? SentenceTokens { get; init; }

    [Key("isLowConfidence")]
    public bool IsLowConfidence { get; init; }
}

/// <summary>One sign in the cumulative window. Facial cues remain unconfirmed.</summary>
[MessagePackObject]
public sealed record RecognizedSentenceToken(
    [property: Key("conceptId")] string ConceptId,
    [property: Key("gloss")] string Gloss,
    [property: Key("directionalVector")] string DirectionalVector,
    [property: Key("facialExpressionHint")] string? FacialExpressionHint);
