using Microsoft.AspNetCore.SignalR;

namespace SignBridge.Api.Atendimento;

public sealed class DeskHub(Sessions sessions) : Hub
{
    public Ticket Open(string key) => sessions.Open(key, Context.ConnectionId);
    public Ticket Join(string code) => sessions.Join(code, Context.ConnectionId);
    public View Resume(string token) => sessions.Resume(token, Context.ConnectionId);
    public View State(string token) => sessions.State(token, Context.ConnectionId);
    public View Confirm(string token, Guid operation, int expected, string item, string version) =>
        sessions.Confirm(token, Context.ConnectionId, operation, expected, item, version);
    public void End(string token) => sessions.End(token);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        sessions.Disconnect(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
