using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SignBridge.Api.Persistence;

/// <summary>
/// Enables offline <c>dotnet ef migrations</c> generation without requiring a live PostgreSQL instance.
/// </summary>
public sealed class DesignTimeSignBridgeDbContextFactory : IDesignTimeDbContextFactory<SignBridgeDbContext>
{
    private const string DefaultDesignTimeConnection =
        "Host=localhost;Port=5432;Database=signbridge;Username=postgres;Password=postgres";

    public SignBridgeDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("SIGNBRIDGE_DB_CONNECTION")
            ?? DefaultDesignTimeConnection;

        DbContextOptions<SignBridgeDbContext> options = new DbContextOptionsBuilder<SignBridgeDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new SignBridgeDbContext(options);
    }
}
