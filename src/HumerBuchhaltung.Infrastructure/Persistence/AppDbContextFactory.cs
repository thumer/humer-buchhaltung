using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core command line tools (<c>dotnet ef migrations add ...</c>).
/// The connection comes from <c>HB_DESIGN_SQL</c> or defaults to a local development database.
/// </summary>
internal sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string LocalDefault =
        @"Server=(localdb)\MSSQLLocalDB;Database=HumerBuchhaltung_Dev;Integrated Security=true;TrustServerCertificate=true";

    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("HB_DESIGN_SQL") ?? LocalDefault;
        var options = new DbContextOptionsBuilder<AppDbContext>();
        options.UseAppSqlServer(connectionString);
        return new AppDbContext((DbContextOptions<AppDbContext>)options.Options);
    }
}
