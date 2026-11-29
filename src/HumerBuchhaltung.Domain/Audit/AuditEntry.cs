namespace HumerBuchhaltung.Domain.Audit;

public enum AuditAction
{
    Created,
    Changed,
    Deleted,
}

/// <summary>Who caused a change. Suggestions of the AI and calls through MCP are recorded as such.</summary>
public enum AuditActorKind
{
    User,

    /// <summary>The application itself, for example at startup or for a request without a session.</summary>
    System,

    Ai,
    Mcp,
}

/// <summary>One changed field. Values are text; <c>null</c> means "no value".</summary>
public sealed record AuditChange(string Field, string? Before, string? After);

/// <summary>
/// One line of the change log: who changed what and when. Entries are only ever added;
/// the database refuses to change or delete them.
/// </summary>
public sealed class AuditEntry
{
    public const int NameMaxLength = 200;
    public const int EntityTypeMaxLength = 100;
    public const int EntityIdMaxLength = 100;

    private AuditEntry()
    {
    }

    /// <summary>Assigned by the database in ascending order.</summary>
    public long Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The Mandant the change belongs to; null when it concerns none (for example a user account).</summary>
    public Guid? MandantId { get; private set; }

    /// <summary>
    /// True for changes to Mandanten, access and user accounts. Administrators see these;
    /// everything else of a Mandant is only visible to people with access to it.
    /// </summary>
    public bool IsAdministrative { get; private set; }

    public AuditActorKind ActorKind { get; private set; }

    public Guid? ActorId { get; private set; }

    /// <summary>The actor's name at that time, kept even if the account is renamed later.</summary>
    public string ActorName { get; private set; } = string.Empty;

    public string EntityType { get; private set; } = string.Empty;

    public string EntityId { get; private set; } = string.Empty;

    /// <summary>What a person would call the changed thing at that time, for example a name.</summary>
    public string EntityLabel { get; private set; } = string.Empty;

    public AuditAction Action { get; private set; }

    public IReadOnlyList<AuditChange> Changes { get; private set; } = [];

    public static AuditEntry Record(
        DateTimeOffset occurredAt,
        Guid? mandantId,
        bool isAdministrative,
        AuditActorKind actorKind,
        Guid? actorId,
        string actorName,
        string entityType,
        string entityId,
        string entityLabel,
        AuditAction action,
        IReadOnlyList<AuditChange> changes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityId);
        ArgumentNullException.ThrowIfNull(changes);

        return new AuditEntry
        {
            OccurredAt = occurredAt,
            MandantId = mandantId,
            IsAdministrative = isAdministrative,
            ActorKind = actorKind,
            ActorId = actorId,
            ActorName = Shorten(actorName, NameMaxLength),
            EntityType = entityType,
            EntityId = entityId,
            EntityLabel = Shorten(entityLabel, NameMaxLength),
            Action = action,
            Changes = changes,
        };
    }

    private static string Shorten(string? value, int maxLength) =>
        value is null ? string.Empty : value.Length <= maxLength ? value : value[..maxLength];
}
