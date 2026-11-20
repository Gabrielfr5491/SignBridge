using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using SignBridge.Api.Clips;
using SignBridge.Api.Hubs;
using SignBridge.Api.Persistence;
using SignBridge.Api.Via2;
using SignBridge.Core.Pivot;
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
            .AllowCredentials());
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
builder.Services.AddSingleton<ITextToGlossService>(_ =>
{
    IChatClient? ollamaClient = OllamaChatClientFactory.TryCreateFromEnvironment();
    return new DeterministicTextToGlossService(ollamaClient, DeterministicTextToGlossOptions.Default);
});

var app = builder.Build();

app.UseCors();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "SignBridge.Api" }));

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
        .SynthesizeAsync(new TextToGlossRequest(request.Text, sourceLang, targetLocale.Code), ct)
        .ConfigureAwait(false);

    List<TextToSignPlaybackItemDto> playbackItems = new(glossResult.Items.Count);
    foreach (GlossSequenceItem item in glossResult.Items)
    {
        if (item.IsFingerspelling)
        {
            string word = item.FingerspellingWord ?? item.Gloss;
            string[] letterUrls = word
                .Select(static ch => $"/api/clips/letters/{char.ToLowerInvariant(ch)}.glb")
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
                LetterClipUrls: letterUrls));
            continue;
        }

        (SignVariant? variant, bool usedRegionalFallback) = await pivotRepository
            .ResolveVariantAsync(item.ConceptId, targetLocale, ct)
            .ConfigureAwait(false);

        string resolvedGloss = variant?.Gloss ?? item.Gloss;
        string validationStatus = variant?.ValidationStatus ?? LinguisticValidationStatus.PendingValidation;
        string clipUrl = $"/api/clips/concepts/{item.ConceptId.ToLowerInvariant()}.glb";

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
            LetterClipUrls: []));
    }

    var response = new TextToSignHttpResponse(
        NormalizedInput: glossResult.NormalizedInput,
        SourceLanguage: glossResult.SourceLanguage,
        TargetSignLocale: glossResult.TargetSignLocale,
        Engine: glossResult.Engine,
        UsedFallback: glossResult.UsedFallback,
        CacheHit: glossResult.CacheHit,
        FallbackReason: glossResult.FallbackReason,
        CrossFadeSeconds: 0.22f,
        Items: playbackItems);

    return Results.Ok(response);
});

app.MapGet("/api/clips/concepts/{conceptId}", (string conceptId, ValidatedClipStore clipStore) =>
{
    if (!clipStore.TryGetConceptClip(conceptId, out GeneratedGlbClip? clip) || clip is null)
    {
        return Results.NotFound(new { error = $"Concept clip '{conceptId}' not found." });
    }

    return Results.Bytes(clip.GlbBytes, "model/gltf-binary");
});

app.MapGet("/api/clips/letters/{letter}", (string letter, ValidatedClipStore clipStore) =>
{
    if (!clipStore.TryGetLetterClip(letter, out GeneratedGlbClip? clip) || clip is null)
    {
        return Results.NotFound(new { error = $"Fingerspelling clip '{letter}' not found." });
    }

    return Results.Bytes(clip.GlbBytes, "model/gltf-binary");
});

app.MapHub<SignHub>("/hubs/sign");

if (args.Length >= 2 && string.Equals(args[0], "--export-clips", StringComparison.Ordinal))
{
    IReadOnlyList<string> exported = MvpClipLibraryGenerator.ExportAllToDirectory(args[1]);
    Console.WriteLine($"Exported {exported.Count} validated GLB clips to {Path.GetFullPath(args[1])}");
    return;
}

app.Run();

/// <summary>
/// Entry point partial class exposed for integration testing.
/// </summary>
public partial class Program
{
    protected Program()
    {
    }
}
