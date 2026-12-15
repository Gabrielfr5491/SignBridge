using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.SignalR;

namespace SignBridge.Api.Atendimento;

public record Turn(Guid Operation, string Role, string Item, string Version);
public record View(string Status, string? Code, bool Connected, DateTimeOffset Until, Turn[] Turns);
public record Ticket(string Token, View State);

// One fictional unit, one counter. No draft, media or free text in the protocol.
public sealed class Sessions(TimeProvider clock, string operatorKey)
{
    private sealed class Seat(string connection)
    {
        public readonly string Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        public string? Connection = connection;
        public DateTimeOffset? Disconnected;
    }

    private sealed class Room(string connection, DateTimeOffset now)
    {
        public readonly Seat Staff = new(connection);
        public Seat? Visitor;
        public string? Code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 8);
        public DateTimeOffset Until = now.AddMinutes(5);
        public readonly List<Turn> Turns = [];
    }

    private readonly Lock gate = new();
    private Room? room;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static HubException Invalid() => new("Acesso inválido ou expirado.");
    private static bool Matches(string a, string? b) => b is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private void Expire()
    {
        if (room is not { } r)
        {
            return;
        }

        var cutoff = Now.AddSeconds(-45);
        if (Now >= r.Until || r.Staff.Disconnected <= cutoff || r.Visitor?.Disconnected <= cutoff)
        {
            room = null;
        }
    }

    private Room Current()
    {
        Expire();
        return room ?? throw Invalid();
    }

    private static View Read(Room r) => new(r.Visitor == null ? "open" : "active", r.Code,
        r.Staff.Connection != null && r.Visitor?.Connection != null, r.Until, r.Turns.ToArray());

    private static Seat Authenticate(Room r, string token)
    {
        if (Matches(r.Staff.Token, token))
        {
            return r.Staff;
        }

        if (r.Visitor != null && Matches(r.Visitor.Token, token))
        {
            return r.Visitor;
        }

        throw Invalid();
    }

    private static Seat Bound(Room r, string token, string connection)
    {
        var seat = Authenticate(r, token);
        return seat.Connection == connection ? seat : throw Invalid();
    }

    public Ticket Open(string key, string connection)
    {
        lock (gate)
        {
            if (!Matches(operatorKey, key))
            {
                throw Invalid();
            }

            Expire();
            if (room != null)
            {
                throw new HubException("Balcão ocupado.");
            }

            room = new(connection, Now);
            return new(room.Staff.Token, Read(room));
        }
    }

    public Ticket Join(string code, string connection)
    {
        lock (gate)
        {
            var r = Current();
            if (r.Code == null || !Matches(r.Code, code) || r.Staff.Connection == null ||
                r.Staff.Connection == connection)
            {
                throw Invalid();
            }

            r.Code = null;
            r.Visitor = new Seat(connection);
            r.Until = Now.AddMinutes(15);
            return new(r.Visitor.Token, Read(r));
        }
    }

    public View Resume(string token, string connection)
    {
        lock (gate)
        {
            var r = Current();
            var seat = Authenticate(r, token);
            var other = seat == r.Staff ? r.Visitor : r.Staff;
            if (other?.Connection == connection)
            {
                throw Invalid();
            }

            seat.Connection = connection;
            seat.Disconnected = null;
            return Read(r);
        }
    }

    public View State(string token, string connection)
    {
        lock (gate)
        {
            var r = Current();
            Bound(r, token, connection);
            return Read(r);
        }
    }

    public View Confirm(string token, string connection, Guid operation, int expected, string item, string version)
    {
        lock (gate)
        {
            var r = Current();
            var visitor = Bound(r, token, connection) == r.Visitor;
            var turn = new Turn(operation, visitor ? "visitor" : "staff", item, version);
            if (operation == Guid.Empty || version != "recepcao-1" ||
                item != (visitor ? "retirar-documento" : "balcao-2"))
            {
                throw Invalid();
            }

            if (r.Turns.Any(t => t.Operation == operation))
            {
                return expected >= 0 && expected < r.Turns.Count && r.Turns[expected] == turn
                    ? Read(r) : throw Invalid();
            }

            if (r.Staff.Connection == null || r.Visitor?.Connection == null ||
                expected != r.Turns.Count || visitor != (expected % 2 == 0) || expected >= 100)
            {
                throw new HubException("Turno indisponível.");
            }

            r.Turns.Add(turn);
            return Read(r);
        }
    }

    public void Disconnect(string connection)
    {
        lock (gate)
        {
            if (room == null)
            {
                return;
            }

            var seat = room.Staff.Connection == connection ? room.Staff : room.Visitor;
            if (seat?.Connection != connection)
            {
                return;
            }

            seat.Connection = null;
            seat.Disconnected = Now;
        }
    }

    public void End(string token)
    {
        lock (gate)
        {
            Authenticate(Current(), token);
            room = null;
        }
    }

    public void Sweep()
    {
        lock (gate)
        {
            Expire();
        }
    }
}
