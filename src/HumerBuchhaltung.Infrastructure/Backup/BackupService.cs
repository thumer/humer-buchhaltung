using System.IO.Pipelines;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Backup;

internal sealed partial class BackupService(
    AppDbContext context,
    DatabaseConnectionString connectionString,
    IDocumentStore documents,
    TimeProvider time,
    ILogger<BackupService> logger) : IBackupService
{
    public async Task<BackupPlan?> GetPlanAsync(string appVersion, CancellationToken cancellationToken)
    {
        var key = await CurrentKeyAsync(cancellationToken);
        if (key is null)
        {
            return null;
        }

        var files = new List<StoredDocument>();
        await foreach (var document in documents.ListAsync(cancellationToken))
        {
            files.Add(document);
        }

        return new BackupPlan(appVersion, time.GetUtcNow(), key.KeyId, files);
    }

    public async Task<bool> HasKeyAsync(CancellationToken cancellationToken) =>
        await CurrentKeyAsync(cancellationToken) is not null;

    public async Task<BackupFileStatus> CheckFileAsync(string name, CancellationToken cancellationToken)
    {
        if (!await HasKeyAsync(cancellationToken))
        {
            return BackupFileStatus.NoKey;
        }

        // The name is checked before it reaches the storage: nothing outside it can be named.
        await using var probe = DocumentNames.IsValid(name) ? await documents.OpenReadAsync(name, cancellationToken) : null;
        return probe is null ? BackupFileStatus.NotFound : BackupFileStatus.Available;
    }

    public async Task<bool> WriteDatabaseAsync(Stream output, CancellationToken cancellationToken)
    {
        var key = await CurrentKeyAsync(cancellationToken);
        if (key is null)
        {
            return false;
        }

        using var publicKey = BackupEncryption.ImportPublicKey(key.PublicKeyPem);

        // Its own connection: the dump runs in a snapshot transaction of its own and must not
        // share one with whatever else this request does.
        await using var connection = new SqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken);

        // The dump is produced and encrypted at the same time; nothing is held in memory or on disk in clear.
        var pipe = new Pipe();
        var dump = Task.Run(
            async () =>
            {
                Exception? failure = null;
                try
                {
                    await using var clear = pipe.Writer.AsStream(leaveOpen: true);
                    var summary = await DatabaseDump.WriteAsync(connection, clear, time.GetUtcNow(), cancellationToken);
                    LogDumped(logger, summary.RowsByTable.Count, summary.TotalRows);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                await pipe.Writer.CompleteAsync(failure);
            },
            cancellationToken);

        await using (var clear = pipe.Reader.AsStream())
        {
            await BackupEncryption.EncryptAsync(clear, output, publicKey, cancellationToken);
        }

        await dump;
        return true;
    }

    public async Task<bool> WriteFileAsync(string name, Stream output, CancellationToken cancellationToken)
    {
        var key = await CurrentKeyAsync(cancellationToken);
        if (key is null)
        {
            return false;
        }

        await using var content = await documents.OpenReadAsync(name, cancellationToken);
        if (content is null)
        {
            return false;
        }

        using var publicKey = BackupEncryption.ImportPublicKey(key.PublicKeyPem);
        await BackupEncryption.EncryptAsync(content, output, publicKey, cancellationToken);
        return true;
    }

    public async Task RecordCompletedAsync(Guid tokenId, BackupReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var key = await CurrentKeyAsync(cancellationToken);
        context.Add(BackupRun.Record(
            Guid.CreateVersion7(),
            tokenId,
            time.GetUtcNow(),
            Shorten(report.SetName, BackupRun.SetNameMaxLength),
            key?.KeyId ?? string.Empty,
            Math.Max(0, report.DatabaseBytes),
            Math.Max(0, report.FileCount),
            Math.Max(0, report.FileBytes),
            Shorten(report.ClientVersion, BackupRun.ClientVersionMaxLength)));
        await context.SaveChangesAsync(cancellationToken);
    }

    private Task<BackupKey?> CurrentKeyAsync(CancellationToken cancellationToken) =>
        context.Set<BackupKey>().AsNoTracking()
            .Where(key => key.RetiredAt == null)
            .OrderByDescending(key => key.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    private static string Shorten(string? value, int maxLength)
    {
        var text = value?.Trim() ?? string.Empty;
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database dumped for a backup: {Tables} tables, {Rows} rows.")]
    private static partial void LogDumped(ILogger logger, int tables, long rows);
}
