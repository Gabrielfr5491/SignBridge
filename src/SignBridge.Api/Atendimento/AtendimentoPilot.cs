using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace SignBridge.Api.Atendimento;

internal static class AtendimentoPilot
{
    internal static void AddAtendimento(this WebApplicationBuilder builder)
    {
        string? key = builder.Configuration["Atendimento:Chave"];
        if (!builder.Configuration.GetValue<bool>("Atendimento:Ativo") ||
            string.IsNullOrWhiteSpace(key) || key.Length is < 16 or > 128)
        {
            return;
        }

        string? admin = builder.Configuration["Atendimento:Admin"];
        string? path = builder.Configuration["Atendimento:Arquivo"] ??
            (admin == null ? null : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "units.json"));
        builder.Services.AddSingleton(new UnitDirectory(TimeProvider.System, key, admin, path,
            builder.Configuration["Atendimento:Midia"], builder.Configuration.GetValue<bool>("Atendimento:Camera")));
        builder.Services.AddRateLimiter(options => options.AddPolicy("desk-admin", context =>
            RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) })));
        builder.Services.Configure<HubOptions<DeskHub>>(options => options.MaximumReceiveMessageSize = 2048);
        builder.Services.AddHostedService<Cleanup>();
    }

    internal static void MapAtendimento(this WebApplication app, string[] allowedOrigins)
    {
        UnitDirectory? directory = app.Services.GetService<UnitDirectory>();
        app.MapGet("/api/atendimento/config", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { enabled = directory != null });
        });

        if (directory == null)
        {
            return;
        }

        // CORS alone does not protect the WebSocket upgrade.
        app.Use(async (context, next) =>
        {
            HttpRequest request = context.Request;
            if (request.Path.StartsWithSegments("/hubs/atendimento") &&
                request.Headers.Origin is { Count: > 0 } origin &&
                origin != $"{request.Scheme}://{request.Host}" &&
                !allowedOrigins.Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context).ConfigureAwait(false);
        });

        app.MapGet("/api/atendimento/unidades/{id}", (string id, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            PublicUnit? unit = directory.Describe(id);
            return unit == null ? Results.NotFound() : Results.Ok(unit);
        });

        app.MapPost("/api/atendimento/admin", (AdminCommand command, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                return Results.Ok(directory.Manage(context.Request.Headers["X-Desk-Admin"].ToString(), command));
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Unauthorized();
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireRateLimiting("desk-admin");

        app.MapHub<DeskHub>("/hubs/atendimento");
        // A closing page can send a beacon even after the SignalR transport stops.
        app.MapPost("/api/atendimento/encerrar", (CloseRequest request) =>
        {
            if (request.Token is { Length: 64 })
            {
                try
                {
                    directory.Use(request.Unit ?? "demo", s =>
                    {
                        s.End(request.Token);
                        return true;
                    });
                }
                catch (HubException)
                {
                    // A repeated close must not reveal whether a token was valid.
                }
            }

            return Results.NoContent();
        });
    }

    private sealed record CloseRequest(string Token, string? Unit);

    private sealed class Cleanup(UnitDirectory directory, ILogger<Cleanup> logger) : BackgroundService
    {
        private static readonly Action<ILogger, Exception?> LogStorageFailure =
            LoggerMessage.Define(LogLevel.Error, new EventId(2101), "Could not persist aggregate unit metrics.");

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    directory.Sweep();
                }
                catch (IOException)
                {
                    LogStorageFailure(logger, null);
                }
            }
        }
    }
}
