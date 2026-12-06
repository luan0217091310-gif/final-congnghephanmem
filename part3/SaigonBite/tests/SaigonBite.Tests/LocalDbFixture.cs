using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SaigonBite.Data;

namespace SaigonBite.Tests;

/// <summary>
/// Creates a throw-away SQL Server database on LocalDB for the integration tests, applies the real migrations to it (so the
/// migration itself is tested), and drops it afterwards. Needs SQL Server LocalDB, which ships with Visual Studio / SQL Express.
/// Set SAIGONBITE_TEST_SERVER to use another server, e.g. ".\SQLEXPRESS".
/// </summary>
public sealed class LocalDbFixture : IAsyncLifetime
{
    private readonly string _database = "SaigonBite_Test_" + Guid.NewGuid().ToString("N");
    private readonly string _connection;

    public LocalDbFixture()
    {
        // SAIGONBITE_TEST_CONNECTION: a full connection string without a database, for SQL authentication (Docker, CI),
        // e.g. "Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True".
        var baseConnection = Environment.GetEnvironmentVariable("SAIGONBITE_TEST_CONNECTION");
        if (!string.IsNullOrWhiteSpace(baseConnection))
        {
            _connection = $"{baseConnection.TrimEnd(';')};Database={_database};MultipleActiveResultSets=true";
            return;
        }
        var server = Environment.GetEnvironmentVariable("SAIGONBITE_TEST_SERVER") ?? @"(localdb)\MSSQLLocalDB";
        _connection = $"Server={server};Database={_database};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";
    }

    /// <summary>A context on the test database. Interceptors let a test cause a failure or a rival write at an exact moment (see HookInterceptor).</summary>
    public SaigonBiteDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SaigonBiteDbContext>().UseSqlServer(_connection).AddInterceptors(interceptors).Options);

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public class DatabaseCollection : ICollectionFixture<LocalDbFixture>
{
    public const string Name = "Database";
}
