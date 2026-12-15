using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Atendimento;

namespace SignBridge.Tests.Api;

public sealed class AtendimentoTests
{
    private const string Key = "chave-exclusiva-para-testes";
    private const string Request = "retirar-documento";
    private const string Answer = "balcao-2";
    private const string Catalog = "recepcao-1";
    private readonly Clock clock = new();
    private readonly Sessions sessions;

    public AtendimentoTests()
    {
        sessions = new Sessions(clock, Key);
    }

    [Theory]
    [InlineData("true", "curta")]
    [InlineData("false", Key)]
    public async Task Pilot_WithoutConfiguration_DoesNotMapHub(string enabled, string key)
    {
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = host.WithWebHostBuilder(builder => builder
            .UseSetting("Atendimento:Ativo", enabled)
            .UseSetting("Atendimento:Chave", key));
        using HttpClient http = configured.CreateClient();
        using HttpResponseMessage response = await http.PostAsync("/hubs/atendimento/negotiate", null);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Pairing_RequiresKeyAndOneTimeCodeOnDifferentConnections()
    {
        Assert.Throws<HubException>(() => sessions.Open("wrong", "s"));
        Ticket staff = sessions.Open(Key, "s");
        staff.State.Status.Should().Be("open");
        string code = staff.State.Code!;
        Assert.Throws<HubException>(() => sessions.Open(Key, "x"));
        Assert.Throws<HubException>(() => sessions.Join(code, "s"));
        Assert.Throws<HubException>(() => sessions.Join("wrong", "v"));
        Ticket visitor = sessions.Join(code, "v");
        visitor.State.Code.Should().BeNull();
        visitor.State.Status.Should().Be("active");
        Assert.Throws<HubException>(() => sessions.Join(code, "x"));
        Assert.Throws<HubException>(() => sessions.Resume(code, "x"));
        Assert.Throws<HubException>(() => sessions.State(visitor.Token, "x"));
        Assert.Throws<HubException>(() => sessions.Resume(staff.Token, "v"));
        Assert.Throws<HubException>(() => sessions.End(code));
    }

    [Fact]
    public void Confirmation_RejectsWrongRoleCatalogAndFreeText()
    {
        (string staff, string visitor) = Pair();
        Assert.Throws<HubException>(() => Send(staff, "s", 0, Answer));
        Assert.Throws<HubException>(() => Send(visitor, "v", 0, Answer));
        Assert.Throws<HubException>(() => Send(visitor, "v", 0, "texto livre"));
        Assert.Throws<HubException>(() => sessions.Confirm(visitor, "v", Guid.NewGuid(), 0, Request, "invalid"));
        sessions.State(staff, "s").Turns.Should().BeEmpty();
    }

    [Fact]
    public void Resume_AfterLostReceipt_DeduplicatesAndAllowsSecondRound()
    {
        (string staff, string visitor) = Pair();
        Guid op = Guid.NewGuid();
        Parallel.For(0, 10, _ => Send(visitor, "v", 0, Request, op));
        sessions.State(staff, "s").Turns.Should().ContainSingle();
        sessions.Disconnect("v");
        Assert.Throws<HubException>(() => Send(staff, "s", 1, Answer));
        sessions.Resume(visitor, "v2");
        Assert.Throws<HubException>(() => Send(visitor, "v", 0, Request, op));
        Send(visitor, "v2", 0, Request, op).Turns.Should().ContainSingle();
        Assert.Throws<HubException>(() => Send(staff, "s", 1, Answer, op));
        Send(staff, "s", 1, Answer);
        Assert.Throws<HubException>(() => Send(visitor, "v2", 0, Request));
        Send(visitor, "v2", 2, Request);
        Send(staff, "s", 3, Answer).Turns.Select(t => t.Item).Should().Equal(Request, Answer, Request, Answer);
    }

    [Fact]
    public void End_RevokesBothCredentialsAndIsolatesNextConversation()
    {
        (string staff, string visitor) = Pair();
        Send(visitor, "v", 0, Request);
        sessions.End(visitor);
        Assert.Throws<HubException>(() => sessions.Resume(visitor, "v"));
        Assert.Throws<HubException>(() => Send(staff, "s", 1, Answer));
        Ticket next = sessions.Open(Key, "s");
        next.State.Turns.Should().BeEmpty();
        Assert.Throws<HubException>(() => sessions.End(staff));
        Assert.Throws<HubException>(() => sessions.State(staff, "s"));
    }

    [Fact]
    public void Expiry_InvalidatesCodeAndAbandonedOrActiveSession()
    {
        Ticket staff = sessions.Open(Key, "s");
        clock.Advance(300);
        Assert.Throws<HubException>(() => sessions.Join(staff.State.Code!, "v"));
        Assert.Throws<HubException>(() => sessions.Resume(staff.Token, "s"));
        (string token, _) = Pair();
        clock.Advance(900);
        sessions.Sweep();
        Assert.Throws<HubException>(() => sessions.Resume(token, "s"));
        Ticket lost = sessions.Open(Key, "s");
        sessions.Disconnect("s");
        clock.Advance(45);
        Assert.Throws<HubException>(() => sessions.Resume(lost.Token, "s"));
    }

    private (string Staff, string Visitor) Pair()
    {
        Ticket staff = sessions.Open(Key, "s");
        return (staff.Token, sessions.Join(staff.State.Code!, "v").Token);
    }

    private View Send(string token, string connection, int index, string item, Guid? id = null) =>
        sessions.Confirm(token, connection, id ?? Guid.NewGuid(), index, item, Catalog);

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(int seconds) => now = now.AddSeconds(seconds);
    }
}
