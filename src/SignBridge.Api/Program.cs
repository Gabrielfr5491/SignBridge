using Microsoft.EntityFrameworkCore;
using SignBridge.Api.Clips;
using SignBridge.Api.Hubs;
using SignBridge.Api.Persistence;
using SignBridge.Core.Pivot;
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

var app = builder.Build();

app.UseCors();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "SignBridge.Api" }));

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
