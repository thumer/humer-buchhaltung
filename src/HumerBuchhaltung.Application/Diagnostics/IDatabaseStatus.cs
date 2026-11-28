namespace HumerBuchhaltung.Application.Diagnostics;

public enum DatabaseState
{
    /// <summary>No connection string is configured (for example in tests or a bare demo start).</summary>
    NotConfigured = 0,

    Reachable = 1,

    Unreachable = 2,
}

/// <summary>Reports whether the application database can be reached.</summary>
public interface IDatabaseStatus
{
    Task<DatabaseState> CheckAsync(CancellationToken cancellationToken);
}
