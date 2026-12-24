using System.Collections.Frozen;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using OllamaSharp;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;

namespace SignBridge.Nlp;

/// <summary>
/// Deterministic PT-BR / EN-US → sign gloss service. Portuguese → Libras uses the trained <see cref="LibrasTranslator"/>.
/// The rest uses <see cref="IChatClient"/> (Ollama via OllamaSharp) configured with <c>Temperature = 0.1</c>, fixed
/// <c>Seed = 42</c>, strict JSON Schema response format, per-phrase in-memory cache and automatic fallback to
/// <see cref="RuleBasedTextToGlossSynthesizer"/>.
/// </summary>
public sealed class DeterministicTextToGlossService : ITextToGlossService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly ChatResponseFormatJson StrictGlossSchemaFormat =
        ChatResponseFormat.ForJsonSchema<LlmGlossResponseSchema>(
            schemaName: "signbridge_text_to_gloss",
            schemaDescription: "Ordered SignBridge MVP concept and OOV fingerspelling sequence.");

    private static readonly FrozenSet<string> ValidConceptIds = MvpSemanticSeedCatalog.Concepts
        .Select(static c => c.ConceptId)
        .ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> ValidDirectionalCodes = new[]
    {
        DirectionalVerbCodes.None,
        DirectionalVerbCodes.FirstToSecond,
        DirectionalVerbCodes.SecondToFirst,
        DirectionalVerbCodes.LeftToRight,
        DirectionalVerbCodes.RightToLeft,
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string SystemPrompt = BuildSystemPrompt();

    private readonly IChatClient? _chatClient;
    private readonly DeterministicTextToGlossOptions _options;
    private readonly BoundedPhraseCache<TextToGlossResult> _phraseCache;
    private readonly LibrasTranslator? _translator;

    public DeterministicTextToGlossService(
        IChatClient? chatClient = null,
        DeterministicTextToGlossOptions? options = null,
        IMemoryCache? memoryCache = null,
        LibrasTranslator? translator = null)
    {
        _chatClient = chatClient;
        _translator = translator;
        _options = (options ?? DeterministicTextToGlossOptions.Default).Validate();
        _phraseCache = new BoundedPhraseCache<TextToGlossResult>(memoryCache, "t2g:", _options.MaxCacheEntries);
    }

    internal int CachedEntryCount => _phraseCache.LocalCount;

    /// <inheritdoc />
    public async Task<TextToGlossResult> SynthesizeAsync(
        TextToGlossRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Text);

        SignLocale targetLocale = SignLocale.Parse(request.TargetSignLocale);
        string sourceLang = RuleBasedTextToGlossSynthesizer.NormalizeSourceLanguage(request.SourceLanguage);
        string collapsedText = RuleBasedTextToGlossSynthesizer.CollapseWhitespace(request.Text);
        string choiceKey = string.IsNullOrWhiteSpace(request.DisambiguationChoice)
            ? "NONE"
            : request.DisambiguationChoice.Trim().ToUpperInvariant();
        // "A Rosa" is a person and "a rosa" is a flower, so the case is part of the key, except in the first letter.
        string cacheKey = $"{sourceLang}|{targetLocale.Code}|{choiceKey}|{char.ToLowerInvariant(collapsedText[0])}{collapsedText[1..]}";

        if (_phraseCache.TryGetValue(cacheKey, out TextToGlossResult? cached) && cached is not null)
        {
            return cached with { CacheHit = true };
        }

        TextToGlossResult ruleBaseline = RuleBasedTextToGlossSynthesizer.Synthesize(
            request,
            fallbackReason: "Ollama chat client not configured.");

        bool isAmbiguous = string.Equals(ruleBaseline.CoverageStatus, PhraseCoverageStatuses.Ambiguous, StringComparison.Ordinal);
        if (_translator is not null && !isAmbiguous
            && string.Equals(sourceLang, "pt-BR", StringComparison.Ordinal)
            && string.Equals(targetLocale.LanguageCode, SignLocale.Libras, StringComparison.Ordinal)
            && TrainedTextToGlossSynthesizer.Synthesize(_translator, request, ruleBaseline) is { } translated)
        {
            _phraseCache.Set(cacheKey, translated);
            return translated;
        }

        // The LLM only knows the closed concept schema: it cannot recover a missing interrogative
        // and would flatten the dictionary signs back to 40 concepts. Other unknown words may
        // still be mapped by it.
        if (isAmbiguous
            || ruleBaseline.Items.Any(static item => item.SignName is not null)
            || RuleBasedTextToGlossSynthesizer.HasUncoveredQuestionWord(ruleBaseline))
        {
            _phraseCache.Set(cacheKey, ruleBaseline);
            return ruleBaseline;
        }

        TextToGlossResult computed = _chatClient is not null
            ? await SynthesizeWithLlmOrFallbackAsync(request, collapsedText, sourceLang, targetLocale, cancellationToken).ConfigureAwait(false)
            : ruleBaseline;

        _phraseCache.Set(cacheKey, computed);
        return computed;
    }

    private async Task<TextToGlossResult> SynthesizeWithLlmOrFallbackAsync(
        TextToGlossRequest request,
        string collapsedText,
        string sourceLang,
        SignLocale targetLocale,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.LlmTimeoutMs);

        ChatMessage[] messages =
        [
            new ChatMessage(ChatRole.System, SystemPrompt),
            new ChatMessage(
                ChatRole.User,
                $"SourceLanguage={sourceLang}; TargetSignLocale={targetLocale.Code}; Text={collapsedText}"),
        ];

        ChatOptions chatOptions = new()
        {
            Temperature = _options.Temperature,
            Seed = _options.Seed,
            ModelId = _options.ModelId,
            ResponseFormat = StrictGlossSchemaFormat,
        };

        try
        {
            ChatResponse response = await _chatClient!
                .GetResponseAsync(messages, chatOptions, timeoutCts.Token)
                .ConfigureAwait(false);

            string rawJson = response.Text ?? string.Empty;
            if (TryMapLlmResponse(rawJson, collapsedText, sourceLang, targetLocale, out TextToGlossResult? mapped))
            {
                return mapped!;
            }

            return RuleBasedTextToGlossSynthesizer.Synthesize(
                request,
                fallbackReason: "LLM output did not match strict SignBridge concept schema.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(
                request,
                fallbackReason: $"Ollama request exceeded timeout of {_options.LlmTimeoutMs} ms.");
        }
        catch (HttpRequestException ex)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (TimeoutException ex)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (JsonException ex)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return RuleBasedTextToGlossSynthesizer.Synthesize(request, fallbackReason: ex.Message);
        }
    }

    private static bool TryMapLlmResponse(
        string rawJson,
        string collapsedText,
        string sourceLang,
        SignLocale targetLocale,
        out TextToGlossResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return false;
        }

        LlmGlossResponseSchema? parsed = JsonSerializer.Deserialize<LlmGlossResponseSchema>(rawJson, JsonOptions);
        if (parsed?.Items is null || parsed.Items.Count == 0)
        {
            return false;
        }

        bool isQuestion = collapsedText.Contains('?', StringComparison.Ordinal);
        List<GlossSequenceItem> items = new(parsed.Items.Count);

        foreach (LlmGlossTokenSchema token in parsed.Items)
        {
            string directional = NormalizeDirectionalCode(token.DirectionalVector);
            string normalizedConceptId = (token.ConceptId ?? string.Empty).Trim().ToUpperInvariant();

            if (token.IsFingerspelling
                || string.Equals(normalizedConceptId, CrossSignTranslationService.FingerspellingConceptId, StringComparison.Ordinal))
            {
                string word = RuleBasedTextToGlossSynthesizer.NormalizeToAsciiLettersUpper(
                    token.FingerspellingWord ?? string.Empty);
                if (word.Length == 0)
                {
                    return false;
                }

                items.Add(new GlossSequenceItem(
                    ConceptId: CrossSignTranslationService.FingerspellingConceptId,
                    Gloss: word,
                    IsFingerspelling: true,
                    FingerspellingWord: word,
                    DirectionalVector: directional,
                    FacialExpressionHint: string.IsNullOrWhiteSpace(token.FacialExpressionHint)
                        ? (isQuestion ? "QUESTION_RAISED_BROWS" : "NEUTRAL")
                        : token.FacialExpressionHint.Trim().ToUpperInvariant()));
                continue;
            }

            if (!ValidConceptIds.Contains(normalizedConceptId))
            {
                return false;
            }

            items.Add(new GlossSequenceItem(
                ConceptId: normalizedConceptId,
                Gloss: RuleBasedTextToGlossSynthesizer.ResolveTargetGloss(normalizedConceptId, targetLocale),
                IsFingerspelling: false,
                FingerspellingWord: null,
                DirectionalVector: directional,
                FacialExpressionHint: string.IsNullOrWhiteSpace(token.FacialExpressionHint)
                    ? RuleBasedTextToGlossSynthesizer.InferFacialHint(normalizedConceptId, isQuestion)
                    : token.FacialExpressionHint.Trim().ToUpperInvariant()));
        }

        result = new TextToGlossResult(
            NormalizedInput: collapsedText,
            SourceLanguage: sourceLang,
            TargetSignLocale: targetLocale.Code,
            Items: items,
            Engine: TextToGlossEngine.OllamaLlm,
            UsedFallback: false,
            CacheHit: false,
            FallbackReason: null);
        return true;
    }

    private static string NormalizeDirectionalCode(string? directionalVector)
    {
        if (string.IsNullOrWhiteSpace(directionalVector))
        {
            return DirectionalVerbCodes.None;
        }

        string upper = directionalVector.Trim().ToUpperInvariant();
        return ValidDirectionalCodes.Contains(upper) ? upper : DirectionalVerbCodes.None;
    }

    private static string BuildSystemPrompt()
    {
        string allowedIds = string.Join(", ", MvpSemanticSeedCatalog.Concepts.Select(static c => c.ConceptId));
        return $"You convert Portuguese (pt-BR) or English (en-US) text into an ordered SignBridge concept sequence. "
            + $"Return ONLY strict JSON matching the schema. Allowed conceptId values: [{allowedIds}]. "
            + "For proper nouns or words outside the allowed list, emit conceptId=\"FINGERSPELLING\", isFingerspelling=true and fingerspellingWord in uppercase ASCII letters. "
            + "For directional verbs (VERB_HELP, VERB_GIVE, VERB_ASK, VERB_TELL), set directionalVector to 1S_TO_2S, 2S_TO_1S, LEFT_TO_RIGHT, RIGHT_TO_LEFT, or NONE.";
    }
}

/// <summary>
/// Factory creating an <see cref="IChatClient"/> backed by <see cref="OllamaApiClient"/> when explicitly configured.
/// </summary>
public static class OllamaChatClientFactory
{
    public const string EndpointEnvVar = "SIGNBRIDGE_OLLAMA_URL";
    public const string ModelEnvVar = "SIGNBRIDGE_OLLAMA_MODEL";
    public const string DefaultModelId = "qwen2.5:7b-instruct";

    /// <summary>
    /// Creates an <see cref="OllamaApiClient"/> implementing <see cref="IChatClient"/>.
    /// </summary>
    public static IChatClient Create(Uri endpoint, string modelId)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new OllamaApiClient(endpoint, modelId.Trim());
    }

    /// <summary>
    /// Returns an <see cref="IChatClient"/> only when <c>SIGNBRIDGE_OLLAMA_URL</c> is set to a valid HTTP(S) URI;
    /// otherwise returns <see langword="null"/> so the rule-based fallback executes deterministically without network timeouts.
    /// </summary>
    public static IChatClient? TryCreateFromEnvironment()
    {
        string? rawUrl = Environment.GetEnvironmentVariable(EndpointEnvVar);
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        string modelId = ResolveConfiguredModelId();
        return Create(uri, modelId);
    }

    public static string ResolveConfiguredModelId()
    {
        string? configured = Environment.GetEnvironmentVariable(ModelEnvVar)?.Trim();
        return string.IsNullOrWhiteSpace(configured) ? DefaultModelId : configured;
    }
}

