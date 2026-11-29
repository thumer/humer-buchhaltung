using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Backup;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Backup;

internal sealed class BackupAdministrationService(AppDbContext context, TimeProvider time) : IBackupAdministrationService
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
                : now - runs[0].CompletedAt > TimeSpan.FromHours(IBackupAdministrationService.OverdueAfterHours)
                    ? BackupState.Overdue
                    : BackupState.Current;

        return new BackupStatus(
            state,
            key is null ? null : new BackupKeyInfo(key.KeyId, key.CreatedAt),
            [.. tokens.Select(ToInfo)],
            [.. runs.Select(run => new BackupRunInfo(run.CompletedAt, run.SetName, run.DatabaseBytes, run.FileCount, run.FileBytes, run.ClientVersion))],
            IBackupAdministrationService.OverdueAfterHours);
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
