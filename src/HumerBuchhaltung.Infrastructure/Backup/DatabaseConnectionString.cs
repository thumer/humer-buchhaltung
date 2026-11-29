namespace HumerBuchhaltung.Infrastructure.Backup;

/// <summary>The connection string as configured. A connection that was already opened no longer hands out its password.</summary>
public sealed record DatabaseConnectionString(string Value);
