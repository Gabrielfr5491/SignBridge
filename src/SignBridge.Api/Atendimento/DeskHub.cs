using Microsoft.AspNetCore.SignalR;

namespace SignBridge.Api.Atendimento;

public sealed class DeskHub(UnitDirectory directory) : Hub
{
    private string Unit => Context.GetHttpContext()?.Request.Query["unit"].FirstOrDefault() ?? "demo";

    private void CheckAttempts()
    {
        int attempts = Context.Items.TryGetValue("attempts", out object? count) ? (int)count! : 0;
        if (attempts >= 8)
        {
            throw new HubException("Limite de tentativas. Reabra a entrada.");
        }

        Context.Items["attempts"] = attempts + 1;
    }

    public Ticket Open(string key)
    {
        CheckAttempts();
        return directory.Use(Unit, s => s.Open(key, Context.ConnectionId));
    }

    public Ticket Join(string code)
    {
        CheckAttempts();
        return directory.Use(Unit, s => s.Join(code, Context.ConnectionId));
    }

    public View Resume(string token) => directory.Use(Unit, s => s.Resume(token, Context.ConnectionId));
    public View State(string token) => directory.Use(Unit, s => s.State(token, Context.ConnectionId));
    public View Confirm(string token, Guid operation, int expected, string item, string version) =>
        directory.Use(Unit, s => s.Confirm(token, Context.ConnectionId, operation, expected, item, version));

    public bool Resolve(string token) => directory.Use(Unit, s =>
    {
        s.Resolve(token, Context.ConnectionId);
        return true;
    });

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        directory.Disconnect(Unit, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
