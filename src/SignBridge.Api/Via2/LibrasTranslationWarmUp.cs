using SignBridge.Nlp;

namespace SignBridge.Api.Via2;

/// <summary>
/// Has the translation ready before the first message. The files take a few seconds to load on a small server, so this does not
/// hold the start of the application.
/// </summary>
public sealed class LibrasTranslationWarmUp(IServiceProvider services) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => services.GetRequiredService<LibrasTranslator>().Translate("Bom dia, como posso ajudar?"), stoppingToken);
}
