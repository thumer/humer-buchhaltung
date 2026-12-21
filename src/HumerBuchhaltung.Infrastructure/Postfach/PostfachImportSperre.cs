using System.Data;
using System.Globalization;
using HumerBuchhaltung.Infrastructure.Backup;
using Microsoft.Data.SqlClient;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// One fetch per Mandant at a time, across every process that shares the database: an application lock of SQL Server held
/// by a connection of its own for as long as the fetch runs. That connection is not pooled, so that closing it ends the
/// session and with it the lock, also when releasing fails. A fetch that finds the lock taken does not wait.
/// </summary>
internal sealed class PostfachImportSperre : IAsyncDisposable
{
    private const string Holen = """
        DECLARE @granted int;
        EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;
        SELECT @granted;
        """;

    private const string Freigeben = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";

    private readonly SqlConnection _connection;
    private readonly string _resource;

    private PostfachImportSperre(SqlConnection connection, string resource)
    {
        _connection = connection;
        _resource = resource;
    }

    /// <summary>The lock for the Mandant, or null when a fetch for it runs right now.</summary>
    public static Task<PostfachImportSperre?> TryAsync(DatabaseConnectionString connectionString, Guid mandantId, CancellationToken cancellationToken) =>
        TryAsync(connectionString, string.Create(CultureInfo.InvariantCulture, $"postfach/{mandantId:N}"), cancellationToken);

    /// <summary>
    /// The lock for a folder several Mandanten share, or null when one of them reads it right now: the fetch of each of its
    /// Mandanten reads it, one at a time.
    /// </summary>
    public static Task<PostfachImportSperre?> FuerSammelordnerAsync(DatabaseConnectionString connectionString, Guid sammelordnerId, CancellationToken cancellationToken) =>
        TryAsync(connectionString, string.Create(CultureInfo.InvariantCulture, $"postfach-sammelordner/{sammelordnerId:N}"), cancellationToken);

    /// <summary>
    /// The lock for one attachment that waits for a person, or null when someone decides about it right now: assigned or
    /// discarded once, by one person.
    /// </summary>
    public static Task<PostfachImportSperre?> FuerZuordnungAsync(DatabaseConnectionString connectionString, Guid zuordnungId, CancellationToken cancellationToken) =>
        TryAsync(connectionString, string.Create(CultureInfo.InvariantCulture, $"postfach-zuordnung/{zuordnungId:N}"), cancellationToken);

    private static async Task<PostfachImportSperre?> TryAsync(DatabaseConnectionString connectionString, string resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString.Value) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = Befehl(connection, Holen, resource);
            var granted = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            if (granted < 0)
            {
                await connection.DisposeAsync();
                return null;
            }

            return new PostfachImportSperre(connection, resource);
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
