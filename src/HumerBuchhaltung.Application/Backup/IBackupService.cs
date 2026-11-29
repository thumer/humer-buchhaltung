namespace HumerBuchhaltung.Application.Backup;

/// <summary>What a backup will consist of right now.</summary>
public sealed record BackupPlan(string AppVersion, DateTimeOffset ServerTime, string KeyId, IReadOnlyList<StoredDocument> Files);

/// <summary>What the fetching device reports after it stored a complete backup.</summary>
public sealed record BackupReport(string? SetName, long DatabaseBytes, int FileCount, long FileBytes, string? ClientVersion);

/// <summary>Whether a stored file can be handed out for a backup right now.</summary>
public enum BackupFileStatus
{
    Available,

    /// <summary>No key is registered; nothing is handed out at all.</summary>
    NoKey,

    /// <summary>Not a valid name, or no such file.</summary>
    NotFound,
}

/// <summary>
/// Hands out everything a backup needs, always encrypted for the registered public key.
/// Without a registered key nothing is handed out at all.
/// </summary>
public interface IBackupService
{
    /// <summary>Returns null when no key is registered yet.</summary>
    Task<BackupPlan?> GetPlanAsync(string appVersion, CancellationToken cancellationToken);

    /// <summary>Whether a key is registered, so that anything can be handed out.</summary>
    Task<bool> HasKeyAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Checks what <see cref="WriteFileAsync"/> would find, the key first, so that a download can
    /// answer with the right status before its first byte.
    /// </summary>
    Task<BackupFileStatus> CheckFileAsync(string name, CancellationToken cancellationToken);

    /// <summary>Writes the whole database as of one moment, encrypted. Returns false when no key is registered.</summary>
    Task<bool> WriteDatabaseAsync(Stream output, CancellationToken cancellationToken);

    /// <summary>Writes one stored file, encrypted. Returns false when there is no key or no such file.</summary>
    Task<bool> WriteFileAsync(string name, Stream output, CancellationToken cancellationToken);

    Task RecordCompletedAsync(Guid tokenId, BackupReport report, CancellationToken cancellationToken);
}
