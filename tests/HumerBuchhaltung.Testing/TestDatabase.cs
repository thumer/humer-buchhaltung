using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Testing;

/// <summary>
/// SQL Server used by tests: LocalDB on the development machine, a container in GitHub Actions
/// (environment variable <c>HB_TEST_SQL</c> holds the server part of the connection string).
/// </summary>
public static class TestDatabase
{
    private const string LocalDefault =
        @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";

    private static readonly Lazy<string> Server = new(() =>
        LocalDbConnection.Resolve(Environment.GetEnvironmentVariable("HB_TEST_SQL") ?? LocalDefault));

    /// <summary>Connection string to a database with a unique, throwaway name. The database does not exist yet.</summary>
    public static string NewConnectionString() =>
        $"{Server.Value};Database=HumerBuchhaltung_Test_{Guid.NewGuid():N}";

    /// <summary>Creates the database and brings it to the current schema.</summary>
    public static async Task MigrateAsync(string connectionString)
    {
        await using var context = StandaloneAppDbContext.Create(connectionString);
        await context.Database.MigrateAsync();
    }

    public static async Task DropAsync(string connectionString)
    {
        await using var context = StandaloneAppDbContext.Create(connectionString);
        await context.Database.EnsureDeletedAsync();
    }
}
