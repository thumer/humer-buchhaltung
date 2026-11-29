namespace HumerBuchhaltung.Domain.Backup;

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

/// <summary>Whether backups are running as they should.</summary>
public static class BackupRules
{
    /// <summary>A backup runs every night; after this many hours without one something is wrong.</summary>
    public const int OverdueAfterHours = 36;

    /// <param name="hasKey">A public key is registered.</param>
    /// <param name="hasActiveToken">At least one token for the fetching device is not revoked.</param>
    /// <param name="lastCompletedAt">When the last backup was reported; null when none ever was.</param>
    /// <param name="now">The current time.</param>
    public static BackupState StateOf(bool hasKey, bool hasActiveToken, DateTimeOffset? lastCompletedAt, DateTimeOffset now) =>
        !hasKey || !hasActiveToken
            ? BackupState.NotSetUp
            : lastCompletedAt is not { } last
                ? BackupState.Waiting
                : now - last > TimeSpan.FromHours(OverdueAfterHours)
                    ? BackupState.Overdue
                    : BackupState.Current;
}
