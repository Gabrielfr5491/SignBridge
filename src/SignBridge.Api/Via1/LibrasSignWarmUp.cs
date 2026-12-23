namespace SignBridge.Api.Via1;

/// <summary>Has the sign reader ready before the first person signs.</summary>
public sealed class LibrasSignWarmUp(LibrasSignReader reader) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(reader.WarmUp, stoppingToken);
}
