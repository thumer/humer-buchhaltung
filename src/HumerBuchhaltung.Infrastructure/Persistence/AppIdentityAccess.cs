using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Persistence;

/// <summary>
/// Creates the database user for the application's managed identity and gives it
/// read and write access to data. The application never gets schema or admin rights;
/// schema changes are applied by the deployer through the migrator.
/// </summary>
public static class AppIdentityAccess
{
    // The user is created from the identity's client ID (TYPE = E, external).
    // That avoids a directory lookup, so the SQL server needs no Entra directory permissions.
    private const string GrantSql = """
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @name)
        BEGIN
            DECLARE @sid nvarchar(64) =
                CONVERT(nvarchar(64), CONVERT(varbinary(16), CONVERT(uniqueidentifier, @clientId)), 1);
            DECLARE @create nvarchar(max) =
                N'CREATE USER ' + QUOTENAME(@name) + N' WITH SID = ' + @sid + N', TYPE = E;';
            EXEC sys.sp_executesql @create;
        END;

        DECLARE @grant nvarchar(max) =
            N'ALTER ROLE db_datareader ADD MEMBER ' + QUOTENAME(@name) + N';'
            + N'ALTER ROLE db_datawriter ADD MEMBER ' + QUOTENAME(@name) + N';';
        EXEC sys.sp_executesql @grant;
        """;

    public static async Task GrantAsync(
        AppDbContext context,
        string identityName,
        Guid identityClientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityName);

        await context.Database.ExecuteSqlRawAsync(
            GrantSql,
            [
                new SqlParameter("@name", identityName),
                new SqlParameter("@clientId", identityClientId.ToString()),
            ],
            cancellationToken);
    }
}
