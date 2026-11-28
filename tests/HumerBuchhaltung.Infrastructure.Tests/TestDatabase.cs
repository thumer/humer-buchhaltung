using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Infrastructure.Tests;

/// <summary>
/// SQL Server used by tests: LocalDB on the development machine, a container in GitHub Actions
/// (environment variable <c>HB_TEST_SQL</c> holds the server part of the connection string).
/// </summary>
internal static class TestDatabase
{
    private const string LocalDefault =
        @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";

    private static readonly Lazy<string> Server = new(() =>
        LocalDbConnection.Resolve(Environment.GetEnvironmentVariable("HB_TEST_SQL") ?? LocalDefault));

    /// <summary>Connection string to a database with a unique, throwaway name.</summary>
    public static string NewConnectionString() =>
        $"{Server.Value};Database=HumerBuchhaltung_Test_{Guid.NewGuid():N}";
}
