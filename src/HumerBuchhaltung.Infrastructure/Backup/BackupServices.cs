using System.Buffers.Text;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Backup;

/// <summary>The connection string as configured. A connection that was already opened no longer hands out its password.</summary>
public sealed record DatabaseConnectionString(string Value);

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

internal sealed class BackupAdministration(AppDbContext context, TimeProvider time) : IBackupAdministration
{
    /// <summary>Recognisable prefix, so that a token found somewhere can be told apart from other secrets.</summary>
    public const string TokenPrefix = "hbk_";

    // How often "last used" is written at most; every request of a backup run would be too much.
    private static readonly TimeSpan UsageResolution = TimeSpan.FromMinutes(5);

    public async Task<BackupStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var key = await context.Set<BackupKey>().AsNoTracking()
            .Where(candidate => candidate.RetiredAt == null)
            .OrderByDescending(candidate => candidate.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var tokens = await context.Set<BackupToken>().AsNoTracking().OrderBy(token => token.CreatedAt).ToListAsync(cancellationToken);
        var runs = await context.Set<BackupRun>().AsNoTracking()
            .OrderByDescending(run => run.CompletedAt)
            .Take(14)
            .ToListAsync(cancellationToken);

        var now = time.GetUtcNow();
        var state = key is null || !tokens.Any(token => token.RevokedAt is null)
            ? BackupState.NotSetUp
            : runs.Count == 0
                ? BackupState.Waiting
                : now - runs[0].CompletedAt > TimeSpan.FromHours(IBackupAdministration.OverdueAfterHours)
                    ? BackupState.Overdue
                    : BackupState.Current;

        return new BackupStatus(
            state,
            key is null ? null : new BackupKeyInfo(key.KeyId, key.CreatedAt),
            [.. tokens.Select(ToInfo)],
            [.. runs.Select(run => new BackupRunInfo(run.CompletedAt, run.SetName, run.DatabaseBytes, run.FileCount, run.FileBytes, run.ClientVersion))],
            IBackupAdministration.OverdueAfterHours);
    }

    public async Task<BackupKeyProblem?> SetKeyAsync(string? publicKeyPem, CancellationToken cancellationToken)
    {
        string keyId;
        string normalized;
        try
        {
            using var key = BackupEncryption.ImportPublicKey(publicKeyPem ?? string.Empty);
            keyId = BackupEncryption.KeyId(key);
            normalized = key.ExportSubjectPublicKeyInfoPem();
        }
        catch (BackupFormatException exception)
        {
            return exception.Message.Contains("bits", StringComparison.Ordinal) ? BackupKeyProblem.TooSmall : BackupKeyProblem.NotAPublicKey;
        }

        var now = time.GetUtcNow();
        var current = await context.Set<BackupKey>().Where(key => key.RetiredAt == null).ToListAsync(cancellationToken);
        if (current.Any(key => key.KeyId == keyId))
        {
            return null;
        }

        current.ForEach(key => key.Retire(now));
        context.Add(BackupKey.Create(Guid.CreateVersion7(), normalized, keyId, now));
        await context.SaveChangesAsync(cancellationToken);
        return null;
    }

    public async Task<(string Token, BackupTokenInfo Info)?> CreateTokenAsync(string? name, CancellationToken cancellationToken)
    {
        var label = name?.Trim();
        if (string.IsNullOrEmpty(label) || label.Length > BackupToken.NameMaxLength)
        {
            return null;
        }

        var token = TokenPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var stored = BackupToken.Create(Guid.CreateVersion7(), label, Hash(token), time.GetUtcNow());
        context.Add(stored);
        await context.SaveChangesAsync(cancellationToken);
        return (token, ToInfo(stored));
    }

    public async Task<bool> RevokeTokenAsync(Guid id, CancellationToken cancellationToken)
    {
        var token = await context.Set<BackupToken>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (token is null)
        {
            return false;
        }

        token.Revoke(time.GetUtcNow());
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Guid?> AuthenticateAsync(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || !token.StartsWith(TokenPrefix, StringComparison.Ordinal) || token.Length > 200)
        {
            return null;
        }

        // The token has 256 random bits; looking up its hash is safe against guessing and timing.
        var hash = Hash(token);
        var stored = await context.Set<BackupToken>().SingleOrDefaultAsync(candidate => candidate.TokenHash == hash, cancellationToken);
        if (stored is null || stored.RevokedAt is not null)
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (stored.LastUsedAt is null || now - stored.LastUsedAt > UsageResolution)
        {
            stored.Used(now);
            await context.SaveChangesAsync(cancellationToken);
        }

        return stored.Id;
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static BackupTokenInfo ToInfo(BackupToken token) =>
        new(token.Id, token.Name, token.CreatedAt, token.LastUsedAt, token.RevokedAt);
}
