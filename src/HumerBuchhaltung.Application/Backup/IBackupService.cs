namespace HumerBuchhaltung.Application.Backup;

/// <summary>What a backup will consist of right now.</summary>
public sealed record BackupPlan(string AppVersion, DateTimeOffset ServerTime, string KeyId, IReadOnlyList<StoredDocument> Files);

/// <summary>What the fetching device reports after it stored a complete backup.</summary>
public sealed record BackupReport(string? SetName, long DatabaseBytes, int FileCount, long FileBytes, string? ClientVersion);

/// <summary>
/// Hands out everything a backup needs, always encrypted for the registered public key.
/// Without a registered key nothing is handed out at all.
/// </summary>
public interface IBackupService
{
    /// <summary>Returns null when no key is registered yet.</summary>
    Task<BackupPlan?> GetPlanAsync(string appVersion, CancellationToken cancellationToken);

    /// <summary>Writes the whole database as of one moment, encrypted. Returns false when no key is registered.</summary>
    Task<bool> WriteDatabaseAsync(Stream output, CancellationToken cancellationToken);

    /// <summary>Writes one stored file, encrypted. Returns false when there is no key or no such file.</summary>
    Task<bool> WriteFileAsync(string name, Stream output, CancellationToken cancellationToken);

    Task RecordCompletedAsync(Guid tokenId, BackupReport report, CancellationToken cancellationToken);
}
