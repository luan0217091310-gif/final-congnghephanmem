using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SaigonBite.Data;

/// <summary>
/// Used only by `dotnet ef` (migrations). Connection string: environment variable SAIGONBITE_CONNECTION, else SQL Server LocalDB.
/// No secret is stored in the repository.
/// </summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<SaigonBiteDbContext>
{
    public const string DefaultConnection =
        @"Server=(localdb)\MSSQLLocalDB;Database=SaigonBite_Dev;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

    public SaigonBiteDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("SAIGONBITE_CONNECTION") ?? DefaultConnection;
        var options = new DbContextOptionsBuilder<SaigonBiteDbContext>().UseSqlServer(cs).Options;
        return new SaigonBiteDbContext(options);
    }
}
