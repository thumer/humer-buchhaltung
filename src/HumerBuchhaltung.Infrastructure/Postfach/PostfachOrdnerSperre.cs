using System.Data;
using System.Globalization;
using HumerBuchhaltung.Infrastructure.Backup;
using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// One change at a time to which folders of a connection are given away – to one Mandant or as a shared folder –, across
/// every process that shares the database. The two tables cannot share a unique index, so whoever gives a folder away checks
/// both and saves under this lock: of two requests for the same folder at the same moment only one can win.
/// </summary>
/// <remarks>
/// An application lock of SQL Server held by a connection of its own, not pooled, so that closing it ends the session and
/// with it the lock, also when releasing fails. It waits a few seconds for another holder; the changes it guards are short.
/// </remarks>
internal sealed class PostfachOrdnerSperre : IAsyncDisposable
{
    private const int WartenMillisekunden = 15_000;

    private const string Holen = """
        DECLARE @granted int;
        EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = @timeout;
        SELECT @granted;
        """;

    private const string Freigeben = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";

    private readonly SqlConnection _connection;
    private readonly string _resource;

    private PostfachOrdnerSperre(SqlConnection connection, string resource)
    {
        _connection = connection;
        _resource = resource;
    }

    /// <summary>The lock for the folders of the connection, or null when it could not be had in time.</summary>
    public static async Task<PostfachOrdnerSperre?> HolenAsync(DatabaseConnectionString connectionString, Guid verbindungId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        var resource = string.Create(CultureInfo.InvariantCulture, $"postfach-ordner/{verbindungId:N}");
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString.Value) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = Befehl(connection, Holen, resource);
            command.Parameters.Add(new SqlParameter("@timeout", SqlDbType.Int) { Value = WartenMillisekunden });
            command.CommandTimeout = (WartenMillisekunden / 1000) + 15;
            var granted = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            if (granted < 0)
            {
                await connection.DisposeAsync();
                return null;
            }

            return new PostfachOrdnerSperre(connection, resource);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using var command = Befehl(_connection, Freigeben, _resource);
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (SqlException)
        {
            // The session ends right below, and the lock with it.
        }
        catch (InvalidOperationException)
        {
            // The connection broke meanwhile; the lock went with its session.
        }
        finally
        {
            await _connection.DisposeAsync();
        }
    }

    private static SqlCommand Befehl(SqlConnection connection, string text, string resource)
    {
        var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        return command;
    }
}
