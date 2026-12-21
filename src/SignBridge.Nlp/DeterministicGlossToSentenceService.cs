using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Deterministic gloss-to-sentence service using <see cref="IChatClient"/> (Ollama via OllamaSharp)
/// configured with <c>Temperature = 0.1</c>, fixed <c>Seed = 42</c>, strict JSON Schema response format,
/// in-memory phrase cache, and automatic fallback to <see cref="RuleBasedGlossToSentenceSynthesizer"/>.
/// </summary>
public sealed class DeterministicGlossToSentenceService : IGlossToSentenceService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly ChatResponseFormatJson StrictSentenceSchemaFormat =
        ChatResponseFormat.ForJsonSchema<LlmSentenceResponseSchema>(
            schemaName: "signbridge_gloss_to_sentence",
            schemaDescription: "Natural spoken Portuguese (pt-BR) or English (en-US) sentence synthesized from sign glosses.");

    private const string SystemPrompt =
        "You convert SignBridge sign gloss sequences (with conceptId, directionalVector, and facialExpressionHint) "
        + "into a natural, concise spoken sentence in the requested targetLanguage (pt-BR or en-US). "
        + "Respect directional verb agreement strictly: 1S_TO_2S means 'I -> you', 2S_TO_1S means 'you -> me'. "
        + "End with '?' when facialExpressionHint indicates QUESTION_RAISED_BROWS. Return ONLY JSON matching the schema.";

    private readonly IChatClient? _chatClient;
    private readonly DeterministicTextToGlossOptions _options;
    private readonly BoundedPhraseCache<GlossToSentenceResult> _cache;

    public DeterministicGlossToSentenceService(
        IChatClient? chatClient = null,
        DeterministicTextToGlossOptions? options = null,
        IMemoryCache? memoryCache = null)
    {
        _chatClient = chatClient;
        _options = (options ?? DeterministicTextToGlossOptions.Default).Validate();
        _cache = new BoundedPhraseCache<GlossToSentenceResult>(memoryCache, "g2s:", _options.MaxCacheEntries);
    }

    /// <inheritdoc />
    public async Task<GlossToSentenceResult> SynthesizeAsync(
        GlossToSentenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Tokens is null || request.Tokens.Count == 0)
        {
            throw new ArgumentException("At least one gloss token is required.", nameof(request));
        }

        SignLocale sourceLocale = SignLocale.Parse(request.SourceSignLocale);
        string targetLanguage = RuleBasedGlossToSentenceSynthesizer.NormalizeTargetLanguage(request.TargetLanguage);
        string cacheKey = BuildCacheKey(request.Tokens, sourceLocale.Code, targetLanguage);

        if (_cache.TryGetValue(cacheKey, out GlossToSentenceResult? cached) && cached is not null)
        {
            return cached with { CacheHit = true };
        }

        GlossToSentenceResult computed = GlossGrammaticalReview.NeedsControlledPath(request)
            ? RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: "Controlled grammatical cue review.")
            : _chatClient is not null
            ? await SynthesizeWithLlmOrFallbackAsync(request, sourceLocale, targetLanguage, cancellationToken)
                .ConfigureAwait(false)
            : RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: "Ollama chat client not configured.");

        _cache.Set(cacheKey, computed);
        return computed;
    }

    private async Task<GlossToSentenceResult> SynthesizeWithLlmOrFallbackAsync(
        GlossToSentenceRequest request,
        SignLocale sourceLocale,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.LlmTimeoutMs);

        string formattedTokens = FormatTokensPrompt(request.Tokens);
        ChatMessage[] messages =
        [
            new ChatMessage(ChatRole.System, SystemPrompt),
            new ChatMessage(
                ChatRole.User,
                $"SourceSignLocale={sourceLocale.Code}; TargetLanguage={targetLanguage}; Tokens=[{formattedTokens}]"),
        ];

        ChatOptions chatOptions = new()
        {
            Temperature = _options.Temperature,
            Seed = _options.Seed,
            ModelId = _options.ModelId,
            ResponseFormat = StrictSentenceSchemaFormat,
        };

        try
        {
            ChatResponse response = await _chatClient!
                .GetResponseAsync(messages, chatOptions, timeoutCts.Token)
                .ConfigureAwait(false);

            string rawJson = response.Text ?? string.Empty;
            if (TryMapResponse(rawJson, targetLanguage, sourceLocale.Code, out GlossToSentenceResult? mapped))
            {
                return mapped!;
            }

            return RuleBasedGlossToSentenceSynthesizer.Synthesize(
                request,
                fallbackReason: "LLM output did not contain a valid sentence matching schema.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(
                request,
                fallbackReason: $"Ollama request exceeded timeout of {_options.LlmTimeoutMs} ms.");
        }
        catch (HttpRequestException ex)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (TimeoutException ex)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (JsonException ex)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return RuleBasedGlossToSentenceSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
    }

    private static bool TryMapResponse(
        string rawJson,
        string targetLanguage,
        string sourceLocaleCode,
        out GlossToSentenceResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return false;
        }

        LlmSentenceResponseSchema? parsed = JsonSerializer.Deserialize<LlmSentenceResponseSchema>(rawJson, JsonOptions);
        string? sentence = parsed?.Sentence?.Trim();
        if (string.IsNullOrWhiteSpace(sentence))
        {
            return false;
        }

        result = new GlossToSentenceResult(
            Sentence: sentence,
            TargetLanguage: targetLanguage,
            SourceSignLocale: sourceLocaleCode,
            Engine: GlossToSentenceEngine.OllamaLlm,
            UsedFallback: false,
            CacheHit: false,
            FallbackReason: null);
        return true;
    }

    private static string BuildCacheKey(
        IReadOnlyList<GlossTokenInput> tokens,
        string sourceLocale,
        string targetLanguage)
    {
        StringBuilder sb = new();
        sb.Append(sourceLocale).Append('|').Append(targetLanguage);
        foreach (GlossTokenInput token in tokens)
        {
            sb.Append('|')
              .Append((token.ConceptId ?? string.Empty).Trim().ToUpperInvariant())
              .Append(':')
              .Append((token.DirectionalVector ?? DirectionalVerbCodes.None).Trim().ToUpperInvariant())
              .Append(':')
              .Append((token.FacialExpressionHint ?? string.Empty).Trim().ToUpperInvariant())
              .Append(':').Append(token.FacialExpressionConfirmed ? '1' : '0')
              .Append(':').Append((token.Gloss ?? string.Empty).Length).Append(':')
              .Append(token.Gloss ?? string.Empty);
        }

        return sb.ToString();
    }

    private static string FormatTokensPrompt(IReadOnlyList<GlossTokenInput> tokens)
    {
        StringBuilder sb = new();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            GlossTokenInput t = tokens[i];
            sb.Append('{')
              .Append("conceptId=").Append(t.ConceptId)
              .Append(", gloss=").Append(t.Gloss)
              .Append(", directionalVector=").Append(t.DirectionalVector)
              .Append(", facialExpressionHint=").Append(t.FacialExpressionHint ?? "NEUTRAL")
              .Append('}');
        }

        return sb.ToString();
    }
}

