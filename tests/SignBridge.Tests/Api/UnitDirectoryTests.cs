using Microsoft.AspNetCore.SignalR;
using SignBridge.Api.Atendimento;

namespace SignBridge.Tests.Api;

public sealed class UnitDirectoryTests
{
    private const string Admin = "admin-key-only-for-unit-tests";
    private const string Demo = "demo-key-only-for-tests";
    private static readonly UnitSettings Always = new("Balcão", "Responsável", "UTC", default, default, 127, false, true, true, false);
    private static UnitDirectory Create(string? path = null) => new(TimeProvider.System, Demo, Admin, path, null, true);

    [Fact]
    public void OrganizationAndDeskCredentials_AreIsolated_AndPauseRevokesAccess()
    {
        UnitDirectory directory = Create();
        Dashboard org = directory.Manage(Admin, new("createOrg", Name: "Biblioteca"));
        string key = org.IssuedKey!;
        string id = org.Organizations.Last().Id;
        string unit = directory.Manage(key, new("createUnit", id, Settings: Always)).Units.Single().Id;
        string other = directory.Manage(Admin, new("createOrg", Name: "Clínica")).IssuedKey!;
        directory.Manage(other, new("list")).Units.Should().BeEmpty();
        Assert.Throws<UnauthorizedAccessException>(() => directory.Manage(other, new("addStaff", Unit: unit, Name: "B")));
        Assert.Throws<UnauthorizedAccessException>(() => directory.Manage(key, new("update", Unit: "demo", Settings: Always)));
        directory.Describe(unit)!.Status.Should().Be("unstaffed");
        Dashboard issued = directory.Manage(key, new("addStaff", Unit: unit, Name: "A"));
        string staff = issued.IssuedKey!;
        Assert.Throws<UnauthorizedAccessException>(() => directory.Manage(staff, new("list")));
        Assert.Throws<HubException>(() => directory.Use(unit, s => s.Open(Demo, "x")));
        Ticket ticket = directory.Use(unit, s => s.Open(staff, "a"));
        Assert.Throws<HubException>(() => directory.Use("demo", s => s.Join(ticket.State.Code!, "v")));
        Ticket visitor = directory.Use(unit, s => s.Join(ticket.State.Code!, "v"));
        Assert.Throws<HubException>(() => directory.Use("demo", s => s.Resume(visitor.Token, "x")));
        directory.Manage(key, new("update", Unit: unit, Settings: Always with { Paused = true }));
        Assert.Throws<HubException>(() => directory.Use(unit, s => s.Resume(visitor.Token, "v")));
        directory.Manage(key, new("update", Unit: unit, Settings: Always));
        Assert.Throws<HubException>(() => directory.Use(unit, s => s.Resume(ticket.Token, "a")));
        directory.Manage(key, new("removeStaff", Unit: unit, Operator: issued.Units.Single().Operators.Single().Id));
        Assert.Throws<HubException>(() => directory.Use(unit, s => s.Open(staff, "a")));
    }

    [Fact]
    public void Hours_AllowOvernightShift_RequireReviewOutsideSimulation()
    {
        var clock = new FixedClock();
        var directory = new UnitDirectory(clock, Demo, Admin, null, null, false);
        UnitSettings shift = Always with { Opens = new(22, 0), Closes = new(4, 0), Days = 2 };
        directory.Manage(Admin, new("update", Unit: "demo", Settings: shift));
        directory.Describe("demo")!.Status.Should().Be("open");
        directory.Manage(Admin, new("update", Unit: "demo", Settings: shift with { Days = 4 }));
        directory.Describe("demo")!.Status.Should().Be("closed");
        string real = directory.Manage(Admin, new("createUnit", "demo", Settings: Always with { Simulation = false })).Units.Last().Id;
        directory.Describe(real)!.Status.Should().Be("pending");
        Assert.Throws<HubException>(() => directory.Use(real, s => s.Open(Demo, "x")));
    }

    [Fact]
    public void Persistence_OnlyContainsAggregatesAndHashes()
    {
        string path = Path.GetTempFileName();
        File.Delete(path);
        try
        {
            UnitDirectory directory = Create(path);
            string key = directory.Manage(Admin, new("addStaff", Unit: "demo", Name: "Posto")).IssuedKey!;
            Ticket staff = directory.Use("demo", s => s.Open(key, "s"));
            Ticket visitor = directory.Use("demo", s => s.Join(staff.State.Code!, "v"));
            Assert.Throws<HubException>(() => directory.Use("demo", s => { s.Resolve(visitor.Token, "v"); return true; }));
            directory.Use("demo", s => s.Confirm(visitor.Token, "v", Guid.NewGuid(), 0, "horario", Catalog.Version));
            Assert.Throws<HubException>(() => directory.Use("demo", s => s.Confirm(staff.Token, "s", Guid.NewGuid(), 1, "balcao-2", Catalog.Version)));
            directory.Use("demo", s => s.Confirm(staff.Token, "s", Guid.NewGuid(), 1, "manha", Catalog.Version));
            directory.Use("demo", s => s.Confirm(visitor.Token, "v", Guid.NewGuid(), 2, "repetir", Catalog.Version));
            directory.Use("demo", s => s.Confirm(staff.Token, "s", Guid.NewGuid(), 3, "manha", Catalog.Version));
            directory.Use("demo", s => { s.Resolve(visitor.Token, "v"); return true; });
            directory.Sweep();
            File.ReadAllText(path).Should().NotContain(key).And.NotContain("horario").And.NotContain(staff.Token)
                .And.NotContain(visitor.Token).And.NotContain(staff.State.Code!);
            UnitDirectory restarted = Create(path);
            Totals metrics = restarted.Manage(Admin, new("list")).Units.Single().Totals;
            metrics.Resolved.Should().Be(1);
            metrics.Errors.Should().Be(1);
            restarted.Use("demo", s => s.Open(key, "new")).State.Turns.Should().BeEmpty();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 1, 6, 1, 0, 0, TimeSpan.Zero);
    }
}
