var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "SignBridge.Api" }));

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

