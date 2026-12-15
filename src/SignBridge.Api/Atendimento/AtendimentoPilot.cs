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

        builder.Services.AddSingleton(new Sessions(TimeProvider.System, key));
        builder.Services.Configure<HubOptions<DeskHub>>(options => options.MaximumReceiveMessageSize = 2048);
        builder.Services.AddHostedService<Cleanup>();
    }

    internal static void MapAtendimento(this WebApplication app, string[] allowedOrigins)
    {
        Sessions? sessions = app.Services.GetService<Sessions>();
        app.MapGet("/api/atendimento/config", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { enabled = sessions != null });
        });

        if (sessions == null)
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

        app.MapHub<DeskHub>("/hubs/atendimento");
        // A closing page can send a beacon even after the SignalR transport stops.
        app.MapPost("/api/atendimento/encerrar", (CloseRequest request) =>
        {
            if (request.Token is { Length: 64 })
            {
                try
                {
                    sessions.End(request.Token);
                }
                catch (HubException)
                {
                    // A repeated close must not reveal whether a token was valid.
                }
            }

            return Results.NoContent();
        });
    }

    private sealed record CloseRequest(string Token);

    private sealed class Cleanup(Sessions sessions) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                sessions.Sweep();
            }
        }
    }
}
