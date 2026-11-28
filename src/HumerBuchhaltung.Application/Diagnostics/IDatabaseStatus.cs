namespace HumerBuchhaltung.Application.Diagnostics;

public enum DatabaseState
{
    /// <summary>No connection string is configured (the application refuses to start like that).</summary>
    NotConfigured = 0,

    Reachable = 1,

    Unreachable = 2,
}

/// <summary>Reports whether the application database can be reached.</summary>
public interface IDatabaseStatus
{
    Task<DatabaseState> CheckAsync(CancellationToken cancellationToken);
}
