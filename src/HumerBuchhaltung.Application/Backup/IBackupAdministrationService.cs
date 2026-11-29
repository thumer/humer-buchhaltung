using HumerBuchhaltung.Domain.Backup;

namespace HumerBuchhaltung.Application.Backup;

public sealed record BackupKeyInfo(string KeyId, DateTimeOffset CreatedAt);

public sealed record BackupTokenInfo(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt);

public sealed record BackupRunInfo(DateTimeOffset CompletedAt, string SetName, long DatabaseBytes, int FileCount, long FileBytes, string ClientVersion);

/// <param name="OverdueAfterHours">Always <see cref="BackupRules.OverdueAfterHours"/>; the page shows it.</param>
public sealed record BackupStatus(
    BackupState State,
    BackupKeyInfo? Key,
    IReadOnlyList<BackupTokenInfo> Tokens,
    IReadOnlyList<BackupRunInfo> RecentRuns,
    int OverdueAfterHours);

public enum BackupKeyProblem
{
    NotAPublicKey,
    TooSmall,
}

/// <summary>Setting up and watching the backup. The administrator's part.</summary>
public interface IBackupAdministrationService
{
    Task<BackupStatus> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>Registers the public key future backups are encrypted for. Returns the problem when the key is unusable.</summary>
    Task<BackupKeyProblem?> SetKeyAsync(string? publicKeyPem, CancellationToken cancellationToken);

    /// <summary>Creates a token. The token itself is returned only here and cannot be shown again.</summary>
    Task<(string Token, BackupTokenInfo Info)?> CreateTokenAsync(string? name, CancellationToken cancellationToken);

    Task<bool> RevokeTokenAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Checks a presented token. Returns its ID when it is valid and not revoked.</summary>
    Task<Guid?> AuthenticateAsync(string token, CancellationToken cancellationToken);
}
