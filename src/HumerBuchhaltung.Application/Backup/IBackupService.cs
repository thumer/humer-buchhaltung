using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Application.Backup;

/// <summary>A stored file (a Beleg or another document) as the storage knows it.</summary>
public sealed record StoredDocument(string Name, long Length);

/// <summary>
/// Where files are kept: in Azure the blob storage, on a development machine a folder.
/// Files are written once and never changed, so a name always stands for the same content.
/// </summary>
public interface IDocumentStore
{
    IAsyncEnumerable<StoredDocument> ListAsync(CancellationToken cancellationToken);

    /// <summary>Returns null when there is no file of that name.</summary>
    Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken);

    Task WriteAsync(string name, Stream content, CancellationToken cancellationToken);
}

public static partial class DocumentNames
{
    /// <summary>Letters, digits, dot, hyphen and underscore; no folders, nothing that could leave the storage.</summary>
    public static bool IsValid(string? name) => name is not null && Shape().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,199}$")]
    private static partial Regex Shape();
}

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

public sealed record BackupKeyInfo(string KeyId, DateTimeOffset CreatedAt);

public sealed record BackupTokenInfo(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt);

public sealed record BackupRunInfo(DateTimeOffset CompletedAt, string SetName, long DatabaseBytes, int FileCount, long FileBytes, string ClientVersion);

public enum BackupState
{
    /// <summary>No key or no token yet: backups cannot run.</summary>
    NotSetUp,

    /// <summary>Set up, but no backup has been reported so far.</summary>
    Waiting,

    Current,

    /// <summary>The last reported backup is older than it should be.</summary>
    Overdue,
}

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
public interface IBackupAdministration
{
    /// <summary>A backup runs every night; after this many hours without one something is wrong.</summary>
    public const int OverdueAfterHours = 36;

    Task<BackupStatus> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>Registers the public key future backups are encrypted for. Returns the problem when the key is unusable.</summary>
    Task<BackupKeyProblem?> SetKeyAsync(string? publicKeyPem, CancellationToken cancellationToken);

    /// <summary>Creates a token. The token itself is returned only here and cannot be shown again.</summary>
    Task<(string Token, BackupTokenInfo Info)?> CreateTokenAsync(string? name, CancellationToken cancellationToken);

    Task<bool> RevokeTokenAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Checks a presented token. Returns its ID when it is valid and not revoked.</summary>
    Task<Guid?> AuthenticateAsync(string token, CancellationToken cancellationToken);
}
