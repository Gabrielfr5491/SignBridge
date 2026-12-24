using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Net.Http.Headers;
using SignBridge.Api.Atendimento;
using SignBridge.Api.Clips;
using SignBridge.Api.Hubs;
using SignBridge.Api.Persistence;
using SignBridge.Api.Room;
using SignBridge.Api.Training;
using SignBridge.Api.Via1;
using SignBridge.Api.Via2;
using SignBridge.Core.Geometry;
using SignBridge.Core.Pivot;
using SignBridge.ML;
using SignBridge.Nlp;
using SignBridge.Rigging3D.Export;

var builder = WebApplication.CreateBuilder(args);

string[] configuredOrigins = (Environment.GetEnvironmentVariable("SIGNBRIDGE_ALLOWED_ORIGINS") ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

string[] allowedOrigins =
[
    "http://localhost:4200",
    "http://127.0.0.1:4200",
    "http://localhost:4173",
    "http://127.0.0.1:4173",
    .. configuredOrigins,
];

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("Retry-After", "ETag")
            .AllowCredentials());
});

int nlpLimitPerMin = ResolvePositiveIntSetting(
    builder.Configuration["RateLimit:NlpPerMin"] ?? Environment.GetEnvironmentVariable("SIGNBRIDGE_RATE_LIMIT_NLP_PER_MIN"),
    120);
int trainingLimitPerMin = ResolvePositiveIntSetting(
    builder.Configuration["RateLimit:TrainingPerMin"] ?? Environment.GetEnvironmentVariable("SIGNBRIDGE_RATE_LIMIT_TRAINING_PER_MIN"),
    60);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            context.HttpContext.Response.Headers.RetryAfter = "60";
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
            new { error = "Rate limit exceeded. Retry after the indicated seconds." },
            cancellationToken).ConfigureAwait(false);
    };

    options.AddPolicy("nlp-translate", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ResolveRateLimitPartitionKey(httpContext, "nlp"),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = nlpLimitPerMin,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy("training-mutation", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ResolveRateLimitPartitionKey(httpContext, "training"),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = trainingLimitPerMin,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

builder.Services
    .AddSignalR(options =>
    {
        options.MaximumReceiveMessageSize = 256 * 1024;
    })
    .AddMessagePackProtocol();

string? connectionString = builder.Configuration.GetConnectionString("SignBridgeDb")
    ?? Environment.GetEnvironmentVariable("SIGNBRIDGE_DB_CONNECTION");

if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddDbContextFactory<SignBridgeDbContext>(options =>
        options.UseNpgsql(connectionString));
    builder.Services.AddSingleton<PostgresSemanticPivotRepository>();
    builder.Services.AddSingleton<ISemanticPivotRepository>(static sp =>
        new CachedSemanticPivotRepository(sp.GetRequiredService<PostgresSemanticPivotRepository>()));
}
else
{
    builder.Services.AddSingleton<InMemorySemanticPivotRepository>();
    builder.Services.AddSingleton<ISemanticPivotRepository>(static sp =>
        new CachedSemanticPivotRepository(sp.GetRequiredService<InMemorySemanticPivotRepository>()));
}

builder.Services.AddSingleton<CrossSignTranslationService>();
builder.Services.AddSingleton<ValidatedClipStore>();
builder.Services.AddSingleton<TrainingStudioService>();
builder.Services.AddSingleton<BiomechanicalTutorService>();
builder.Services.AddSingleton<IceServerConfigurationProvider>();
builder.Services.AddSingleton<MedicalTriageService>();
builder.Services.AddSingleton<BilingualRoomCoordinator>();
builder.Services.AddSingleton<Via1ClassifierRegistry>();
// SIGNBRIDGE_LIBRAS_SEQUENCE=off goes back to the sign-by-sign classifier without a new deploy.
if (!string.Equals(builder.Configuration["SIGNBRIDGE_LIBRAS_SEQUENCE"], "off", StringComparison.OrdinalIgnoreCase)
    && Via1ClassifierRegistry.ResolveModelPath(LibrasSequenceModel.FileName) is string librasSequencePath)
{
    builder.Services.AddSingleton(_ => new LibrasSequenceModel(librasSequencePath));
}

// SIGNBRIDGE_LIBRAS_SIGNS=off stops reading sign by sign what no sentence covers.
if (!string.Equals(builder.Configuration["SIGNBRIDGE_LIBRAS_SIGNS"], "off", StringComparison.OrdinalIgnoreCase)
    && Via1ClassifierRegistry.ResolveModelPath(LibrasSignMatcher.FileName) is string librasSignsPath)
{
    builder.Services.AddSingleton(_ => new LibrasSignMatcher(librasSignsPath));
    if (Via1ClassifierRegistry.ResolveModelPath(LibrasSignSplitter.FileName) is string librasSegmentsPath)
    {
        builder.Services.AddSingleton(_ => new LibrasSignSplitter(librasSegmentsPath));
    }

    if (Via1ClassifierRegistry.ResolveModelPath(LibrasSignContext.FileName) is string librasContextPath)
    {
        builder.Services.AddSingleton(_ => LibrasSignContext.Load(librasContextPath));
    }

    // SIGNBRIDGE_LIBRAS_LETTERS=off stops reading the words that people spell.
    if (!string.Equals(builder.Configuration["SIGNBRIDGE_LIBRAS_LETTERS"], "off", StringComparison.OrdinalIgnoreCase)
        && Via1ClassifierRegistry.ResolveModelPath(LibrasLetterReader.FileName) is string librasLettersPath)
    {
        builder.Services.AddSingleton(_ => new LibrasLetterReader(librasLettersPath));
    }

    builder.Services.AddSingleton(static sp => new LibrasSignReader(
        sp.GetRequiredService<LibrasSignMatcher>(),
        sp.GetService<LibrasSignSplitter>(),
        sp.GetService<LibrasSignContext>(),
        sp.GetService<LibrasLetterReader>()));
    builder.Services.AddHostedService<LibrasSignWarmUp>();
}

builder.Services.AddSingleton(static sp => new Via1SessionCoordinator(
    sp.GetRequiredService<Via1ClassifierRegistry>(),
    librasSequence: sp.GetService<LibrasSequenceModel>(),
    librasSigns: sp.GetService<LibrasSignReader>()));
builder.Services.AddSingleton<Via1RefinementBackgroundService>();
builder.Services.AddHostedService(static sp => sp.GetRequiredService<Via1RefinementBackgroundService>());

var boundedNlpCache = new MemoryCache(new MemoryCacheOptions
{
    SizeLimit = DeterministicTextToGlossOptions.Default.MaxCacheEntries * 2L,
});
builder.Services.AddSingleton(boundedNlpCache);

// SIGNBRIDGE_LIBRAS_TRANSLATION=off goes back to one sign for each word of the Portuguese sentence.
if (!string.Equals(builder.Configuration["SIGNBRIDGE_LIBRAS_TRANSLATION"], "off", StringComparison.OrdinalIgnoreCase)
    && LibrasTranslator.ShippedDirectory is string translationDirectory)
{
    builder.Services.AddSingleton(_ => LibrasTranslator.Load(translationDirectory));
    builder.Services.AddHostedService<LibrasTranslationWarmUp>();
}

builder.Services.AddSingleton<ITextToGlossService>(static sp =>
{
    IChatClient? ollamaClient = OllamaChatClientFactory.TryCreateFromEnvironment();
    return new DeterministicTextToGlossService(
        ollamaClient,
        DeterministicTextToGlossOptions.Default,
        sp.GetRequiredService<MemoryCache>(),
        sp.GetService<LibrasTranslator>());
});
builder.Services.AddSingleton<IGlossToSentenceService>(static sp =>
{
    IChatClient? ollamaClient = OllamaChatClientFactory.TryCreateFromEnvironment();
    return new DeterministicGlossToSentenceService(
        ollamaClient,
        DeterministicTextToGlossOptions.Default,
        sp.GetRequiredService<MemoryCache>());
});

builder.AddAtendimento();
var app = builder.Build();

if (!string.IsNullOrWhiteSpace(connectionString)
    && string.Equals(Environment.GetEnvironmentVariable("SIGNBRIDGE_AUTO_MIGRATE"), "true", StringComparison.OrdinalIgnoreCase))
{
    await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
    IDbContextFactory<SignBridgeDbContext> dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SignBridgeDbContext>>();
    await using SignBridgeDbContext dbContext = await dbFactory.CreateDbContextAsync().ConfigureAwait(false);
    await dbContext.Database.MigrateAsync().ConfigureAwait(false);
}

app.UseCors();
app.UseRateLimiter();
app.MapAtendimento(allowedOrigins);

app.MapGet("/health", async (
    IServiceProvider sp,
    Via1ClassifierRegistry classifierRegistry,
    ValidatedClipStore clipStore,
    TrainingStudioService studio,
    [FromServices] LibrasSequenceModel? librasSequence,
    [FromServices] LibrasSignReader? librasSigns,
    [FromServices] LibrasLetterReader? librasLetters,
    [FromServices] LibrasTranslator? librasTranslator,
    CancellationToken ct) =>
{
    (bool dbHealthy, string dbMode) = await CheckDatabaseHealthAsync(sp, ct).ConfigureAwait(false);
    var payload = new
    {
        status = dbHealthy ? "ok" : "unhealthy",
        service = "SignBridge.Api",
        database = new
        {
            mode = dbMode,
            healthy = dbHealthy,
        },
        onnx = new
        {
            librasLoaded = classifierRegistry.IsLibrasModelLoaded,
            aslLoaded = classifierRegistry.IsAslModelLoaded,
            librasSequence = librasSequence?.Settings.Version,
            librasSigns = librasSigns?.Settings.Version,
            librasLetters = librasLetters?.Settings.Version,
            librasTranslation = librasTranslator?.Version,
            usingFallback = classifierRegistry.IsUsingFallback,
        },
        clips = new
        {
            concepts = clipStore.ConceptClipCount,
            letters = clipStore.LetterClipCount,
            librasSigns = clipStore.LibrasSignCount,
            totalLocalized = clipStore.TotalLocalizedClipCount,
            locales = clipStore.SupportedLocalesCount,
        },
        training = new
        {
            cachedSamples = studio.CachedSampleCount,
        },
    };

    return dbHealthy
        ? Results.Ok(payload)
        : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/readyz", async (IServiceProvider sp, IHostApplicationLifetime lifetime, CancellationToken ct) =>
{
    if (lifetime.ApplicationStopping.IsCancellationRequested)
    {
        return Results.Json(new { status = "stopping" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    (bool dbHealthy, string dbMode) = await CheckDatabaseHealthAsync(sp, ct).ConfigureAwait(false);
    return dbHealthy
        ? Results.Ok(new { status = "ready", databaseMode = dbMode })
        : Results.Json(new { status = "not-ready", databaseMode = dbMode }, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/api/translate/phrases", () => Results.Ok(new
{
    phrases = PhraseValidationCatalog.Entries,
}));

app.MapPost("/api/translate/text-to-sign", async (
    TextToSignHttpRequest request,
    ITextToGlossService textToGloss,
    ISemanticPivotRepository pivotRepository,
    CancellationToken ct) =>
{
    if (request is null || string.IsNullOrWhiteSpace(request.Text))
    {
        return Results.BadRequest(new { error = "Field 'text' must be a non-empty string." });
    }

    string targetLocaleCode = string.IsNullOrWhiteSpace(request.TargetSignLocale)
        ? SignLocale.LibrasBr
        : request.TargetSignLocale.Trim();

    SignLocale targetLocale;
    try
    {
        targetLocale = SignLocale.Parse(targetLocaleCode);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }

    string sourceLang = string.IsNullOrWhiteSpace(request.SourceLanguage)
        ? "pt-BR"
        : request.SourceLanguage.Trim();

    TextToGlossResult glossResult = await textToGloss
        .SynthesizeAsync(
            new TextToGlossRequest(request.Text, sourceLang, targetLocale.Code, request.DisambiguationChoice),
            ct)
        .ConfigureAwait(false);

    string encodedLocale = Uri.EscapeDataString(targetLocale.Code);
    List<TextToSignPlaybackItemDto> playbackItems = new(glossResult.Items.Count);
    foreach (GlossSequenceItem item in glossResult.Items)
    {
        if (item.TokenKind is TokenCoverageKinds.PreservedNumberTime or TokenCoverageKinds.UncoveredText)
        {
            playbackItems.Add(new TextToSignPlaybackItemDto(
                ConceptId: item.ConceptId,
                Gloss: item.Gloss,
                IsFingerspelling: false,
                FingerspellingWord: null,
                DirectionalVector: DirectionalVerbCodes.None,
                FacialExpressionHint: item.FacialExpressionHint,
                ValidationStatus: LinguisticValidationStatus.PendingValidation,
                UsedRegionalFallback: false,
                ClipUrl: null,
                LetterClipUrls: [],
                TokenKind: item.TokenKind,
                PreservedSurfaceText: item.PreservedSurfaceText ?? item.Gloss,
                SemanticRole: item.SemanticRole));
            continue;
        }

        if (item.IsFingerspelling)
        {
            string word = item.FingerspellingWord ?? item.Gloss;
            string[] letterUrls = word
                .Select(ch => $"/api/clips/letters/{char.ToLowerInvariant(ch)}.glb?locale={encodedLocale}")
                .ToArray();

            playbackItems.Add(new TextToSignPlaybackItemDto(
                ConceptId: item.ConceptId,
                Gloss: word,
                IsFingerspelling: true,
                FingerspellingWord: word,
                DirectionalVector: item.DirectionalVector,
                FacialExpressionHint: item.FacialExpressionHint,
                ValidationStatus: LinguisticValidationStatus.PendingValidation,
                UsedRegionalFallback: false,
                ClipUrl: null,
                LetterClipUrls: letterUrls,
                TokenKind: item.TokenKind,
                PreservedSurfaceText: item.PreservedSurfaceText,
                SemanticRole: item.SemanticRole));
            continue;
        }

        if (item.SignName is not null)
        {
            playbackItems.Add(new TextToSignPlaybackItemDto(
                ConceptId: item.ConceptId,
                Gloss: item.Gloss,
                IsFingerspelling: false,
                FingerspellingWord: null,
                DirectionalVector: item.DirectionalVector,
                FacialExpressionHint: item.FacialExpressionHint,
                ValidationStatus: LinguisticValidationStatus.PendingValidation,
                UsedRegionalFallback: targetLocale.Code != SignLocale.LibrasBr,
                ClipUrl: $"/api/clips/signs/{Uri.EscapeDataString(item.SignName)}.glb",
                LetterClipUrls: [],
                TokenKind: item.TokenKind,
                PreservedSurfaceText: item.PreservedSurfaceText,
                SemanticRole: item.SemanticRole));
            continue;
        }

        (SignVariant? variant, bool usedRegionalFallback) = await pivotRepository
            .ResolveVariantAsync(item.ConceptId, targetLocale, ct)
            .ConfigureAwait(false);

        string resolvedGloss = string.IsNullOrWhiteSpace(item.SemanticRole)
            ? (variant?.Gloss ?? item.Gloss)
            : item.Gloss;
        string validationStatus = variant?.ValidationStatus ?? LinguisticValidationStatus.PendingValidation;
        string clipUrl = ConceptClipUrl.For(item.ConceptId, targetLocale, item.DirectionalVector);

        playbackItems.Add(new TextToSignPlaybackItemDto(
            ConceptId: item.ConceptId,
            Gloss: resolvedGloss,
            IsFingerspelling: false,
            FingerspellingWord: null,
            DirectionalVector: item.DirectionalVector,
            FacialExpressionHint: item.FacialExpressionHint,
            ValidationStatus: validationStatus,
            UsedRegionalFallback: usedRegionalFallback,
            ClipUrl: clipUrl,
            LetterClipUrls: [],
            TokenKind: item.TokenKind,
            PreservedSurfaceText: item.PreservedSurfaceText,
            SemanticRole: item.SemanticRole));
    }

    PhraseCatalogEntry? matchedPhrase = PhraseValidationCatalog.FindMatchingEntry(request.Text, targetLocale.Code);

    var response = new TextToSignHttpResponse(
        NormalizedInput: glossResult.NormalizedInput,
        SourceLanguage: glossResult.SourceLanguage,
        TargetSignLocale: glossResult.TargetSignLocale,
        Engine: glossResult.Engine,
        UsedFallback: glossResult.UsedFallback,
        CacheHit: glossResult.CacheHit,
        FallbackReason: glossResult.FallbackReason,
        CrossFadeSeconds: 0.22f,
        Items: playbackItems,
        CoverageStatus: glossResult.CoverageStatus,
        UntranslatedSpans: glossResult.UntranslatedSpans ?? [],
        AmbiguityPrompt: glossResult.Ambiguity,
        ReviewedVideoUrl: matchedPhrase?.LibrasVideoUrl,
        ReviewedCaptionVttUrl: matchedPhrase?.LibrasCaptionVttUrl);

    return Results.Ok(response);
}).RequireRateLimiting("nlp-translate");

app.MapPost("/api/translate/gloss-to-sentence", async (
    GlossToSentenceHttpRequest request,
    IGlossToSentenceService glossToSentence,
    CancellationToken ct) =>
{
    if (request is null || request.Tokens is null || request.Tokens.Count == 0)
    {
        return Results.BadRequest(new { error = "Field 'tokens' must contain at least one classified gloss token." });
    }

    string sourceLocaleCode = string.IsNullOrWhiteSpace(request.SourceSignLocale)
        ? SignLocale.LibrasBr
        : request.SourceSignLocale.Trim();

    SignLocale sourceLocale;
    try
    {
        sourceLocale = SignLocale.Parse(sourceLocaleCode);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }

    List<GlossTokenInput> tokens = new(request.Tokens.Count);
    foreach (GlossToSentenceTokenDto dto in request.Tokens)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.ConceptId))
        {
            return Results.BadRequest(new { error = "Every token must specify a non-empty 'conceptId'." });
        }

        string conceptId = dto.ConceptId.Trim().ToUpperInvariant();
        string gloss = string.IsNullOrWhiteSpace(dto.Gloss)
            ? RuleBasedTextToGlossSynthesizer.ResolveTargetGloss(conceptId, sourceLocale)
            : dto.Gloss.Trim().ToUpperInvariant();
        string directional = string.IsNullOrWhiteSpace(dto.DirectionalVector)
            ? DirectionalVerbCodes.None
            : dto.DirectionalVector.Trim().ToUpperInvariant();

        tokens.Add(new GlossTokenInput(conceptId, gloss, directional, dto.FacialExpressionHint, dto.FacialExpressionConfirmed));
    }

    string targetLang = string.IsNullOrWhiteSpace(request.TargetLanguage)
        ? "pt-BR"
        : request.TargetLanguage.Trim();

    GlossToSentenceResult result = await glossToSentence
        .SynthesizeAsync(new GlossToSentenceRequest(tokens, sourceLocale.Code, targetLang), ct)
        .ConfigureAwait(false);

    return Results.Ok(new GlossToSentenceHttpResponse(
        Sentence: result.Sentence,
        TargetLanguage: result.TargetLanguage,
        SourceSignLocale: result.SourceSignLocale,
        Engine: result.Engine,
        UsedFallback: result.UsedFallback,
        CacheHit: result.CacheHit,
        FallbackReason: result.FallbackReason,
        RequiresReview: result.RequiresReview,
        ReviewReason: result.ReviewReason));
}).RequireRateLimiting("nlp-translate");

app.MapGet("/api/clips/concepts/{conceptId}", (string conceptId, string? locale, string? direction, HttpContext http, ValidatedClipStore clips) =>
    ServeLibraryClip(http, clips.FindConceptClip(conceptId, locale, direction), "Concept clip", conceptId));

app.MapGet("/api/clips/{locale}/concepts/{conceptId}", (string locale, string conceptId, string? direction, HttpContext http, ValidatedClipStore clips) =>
    ServeLibraryClip(http, clips.FindConceptClip(conceptId, locale, direction), "Concept clip", conceptId));

app.MapGet("/api/clips/letters/{letter}", (string letter, string? locale, HttpContext http, ValidatedClipStore clips) =>
    ServeLibraryClip(http, clips.FindLetterClip(letter, locale), "Fingerspelling clip", letter));

app.MapGet("/api/clips/{locale}/letters/{letter}", (string locale, string letter, HttpContext http, ValidatedClipStore clips) =>
    ServeLibraryClip(http, clips.FindLetterClip(letter, locale), "Fingerspelling clip", letter));

app.MapGet("/api/clips/signs/{name}", (string name, HttpContext http, ValidatedClipStore clips) =>
    ServeLibraryClip(http, clips.FindSignClip(name), "Libras sign", name));

app.MapGet("/api/training/catalog", () => Results.Ok(TrainingStudioService.GetCatalog()));

app.MapPost("/api/training/samples", async (
    TrainingSampleUploadRequest request,
    HttpRequest httpRequest,
    TrainingStudioService studio,
    CancellationToken ct) =>
{
    if (request is null)
    {
        return Results.BadRequest(new { error = "Request payload is required." });
    }

    try
    {
        ParticipantAccessStatus access = studio.AuthorizeParticipantOperation(
            request.ParticipantId,
            GetHeader(httpRequest, "X-SignBridge-Participant-Token"),
            GetHeader(httpRequest, "X-Api-Key"),
            bindOwnerIfPresent: true);

        if (access == ParticipantAccessStatus.Unauthorized)
        {
            return Results.Unauthorized();
        }

        if (access == ParticipantAccessStatus.Forbidden)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        TrainingSampleResponse saved = await studio.SaveDualPurposeSampleAsync(request, ct).ConfigureAwait(false);
        return Results.Created(saved.ClipUrl, saved);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireRateLimiting("training-mutation");

app.MapGet("/api/training/samples", (
    string? participantId,
    HttpRequest httpRequest,
    TrainingStudioService studio) =>
{
    try
    {
        string? apiKey = GetHeader(httpRequest, "X-Api-Key");
        if (string.IsNullOrWhiteSpace(participantId))
        {
            if (!TrainingStudioService.IsValidAdminApiKey(apiKey))
            {
                return Results.Unauthorized();
            }

            return Results.Ok(studio.ListSamples(null));
        }

        ParticipantAccessStatus access = studio.AuthorizeParticipantOperation(
            participantId,
            GetHeader(httpRequest, "X-SignBridge-Participant-Token"),
            apiKey,
            bindOwnerIfPresent: false);

        if (access == ParticipantAccessStatus.Unauthorized)
        {
            return Results.Unauthorized();
        }

        if (access == ParticipantAccessStatus.Forbidden)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return Results.Ok(studio.ListSamples(participantId));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/training/clips/{sampleId}", async (
    string sampleId,
    HttpContext httpContext,
    TrainingStudioService studio,
    CancellationToken ct) =>
{
    (byte[]? glbBytes, string? etag) = await studio.TryGetClipBytesAsync(sampleId, ct).ConfigureAwait(false);
    if (glbBytes is null || string.IsNullOrWhiteSpace(etag))
    {
        return Results.NotFound(new { error = $"Training clip '{sampleId}' not found." });
    }

    return ServeImmutableGlbWithETag(httpContext, glbBytes, etag, "private, no-cache");
});

app.MapDelete("/api/training/participants/{participantId}", (
    string participantId,
    HttpRequest httpRequest,
    TrainingStudioService studio) =>
{
    try
    {
        ParticipantAccessStatus access = studio.AuthorizeParticipantOperation(
            participantId,
            GetHeader(httpRequest, "X-SignBridge-Participant-Token"),
            GetHeader(httpRequest, "X-Api-Key"),
            bindOwnerIfPresent: false);

        if (access == ParticipantAccessStatus.Unauthorized)
        {
            return Results.Unauthorized();
        }

        if (access == ParticipantAccessStatus.Forbidden)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        DeleteParticipantDataResponse deleted = studio.DeleteParticipantData(participantId);
        return Results.Ok(deleted);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
}).RequireRateLimiting("training-mutation");

app.MapGet("/api/tutor/reference/{conceptId}", (string conceptId, bool leftHanded = false, string? locale = null) =>
{
    try
    {
        float[] landmarks = TutorReferencePoseCatalog.GetReferenceHandMediaPipe(conceptId, leftHanded, locale);
        (string variantStatus, string provenanceNote, _) = TutorReferencePoseCatalog.DescribeLocaleProvenance(conceptId, locale);
        string resolvedLocale = string.IsNullOrWhiteSpace(locale) ? SignLocale.LibrasBr : locale.Trim().ToUpperInvariant();
        return Results.Ok(new TutorReferenceResponse(
            conceptId.Trim().ToUpperInvariant(),
            leftHanded,
            landmarks,
            resolvedLocale,
            variantStatus,
            provenanceNote));
    }
    catch (ArgumentException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
});

app.MapPost("/api/tutor/evaluate", (TutorEvaluateRequest request, BiomechanicalTutorService tutor) =>
{
    try
    {
        TutorEvaluateResponse evaluated = tutor.Evaluate(request);
        return Results.Ok(evaluated);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/api/room/ice-config", (HttpContext httpContext) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";
    return Results.Ok(IceServerConfigurationProvider.GetIceConfig());
});

app.MapPost("/api/triage/evaluate", (MedicalTriageHttpRequest request, MedicalTriageService triage) =>
{
    try
    {
        MedicalTriageHttpResponse result = triage.Evaluate(request);
        return Results.Ok(result);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapHub<SignHub>("/hubs/sign");
app.MapHub<BilingualSignRoomHub>("/hubs/room");

if (args.Length >= 2 && string.Equals(args[0], "--export-clips", StringComparison.Ordinal))
{
    IReadOnlyList<string> exported = app.Services.GetRequiredService<ValidatedClipStore>().ExportLibrasTo(args[1]);
    Console.WriteLine($"Exported {exported.Count} validated GLB clips to {Path.GetFullPath(args[1])}");
    return;
}

app.Run();

static IResult ServeLibraryClip(HttpContext httpContext, ValidatedClipStore.ClipEntry? entry, string kind, string requested)
{
    return entry is null
        ? Results.NotFound(new { error = $"{kind} '{requested}' not found." })
        : ServeImmutableGlbWithETag(httpContext, entry.Clip.GlbBytes, entry.ETag, "public, max-age=31536000, immutable");
}

static IResult ServeImmutableGlbWithETag(
    HttpContext httpContext,
    ReadOnlyMemory<byte> glbBytes,
    string etag,
    string cacheControl)
{
    httpContext.Response.Headers.CacheControl = cacheControl;
    httpContext.Response.Headers.ETag = etag;
    httpContext.Response.Headers.Vary = "Accept-Encoding";

    if (IfNoneMatchMatches(httpContext.Request.Headers[HeaderNames.IfNoneMatch], etag))
    {
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }

    return Results.Bytes(glbBytes, "model/gltf-binary");
}

static bool IfNoneMatchMatches(Microsoft.Extensions.Primitives.StringValues headerValues, string etag)
{
    foreach (string? raw in headerValues)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            continue;
        }

        foreach (string token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(token, "*", StringComparison.Ordinal)
                || string.Equals(token, etag, StringComparison.Ordinal))
            {
                return true;
            }
        }
    }

    return false;
}

static string? GetHeader(HttpRequest request, string headerName)
{
    return request.Headers.TryGetValue(headerName, out Microsoft.Extensions.Primitives.StringValues values)
        ? values.FirstOrDefault()
        : null;
}

static int ResolvePositiveIntSetting(string? rawValue, int defaultValue)
{
    if (int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0)
    {
        return parsed;
    }

    return defaultValue;
}

static string ResolveRateLimitPartitionKey(HttpContext httpContext, string policyName)
{
    string ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "local-test";
    return $"{policyName}:{ip}";
}

static async Task<(bool Healthy, string Mode)> CheckDatabaseHealthAsync(IServiceProvider sp, CancellationToken ct)
{
    IDbContextFactory<SignBridgeDbContext>? dbFactory = sp.GetService<IDbContextFactory<SignBridgeDbContext>>();
    if (dbFactory is null)
    {
        return (true, "in-memory");
    }

    try
    {
        await using SignBridgeDbContext dbContext = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        bool canConnect = await dbContext.Database.CanConnectAsync(ct).ConfigureAwait(false);
        return (canConnect, "postgresql");
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        return (false, "postgresql");
    }
}

/// <summary>
/// Entry point partial class exposed for integration testing.
/// </summary>
public partial class Program
{
    protected Program()
    {
    }
}
