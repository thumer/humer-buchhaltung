using HumerBuchhaltung.Domain.Audit;

namespace HumerBuchhaltung.Application.Audit;

/// <summary>Who is causing changes right now; recorded with every entry of the change log.</summary>
public sealed record Actor(AuditActorKind Kind, Guid? Id, string Name)
{
    public static Actor System { get; } = new(AuditActorKind.System, null, "System");
}

public interface IActorProvider
{
    Actor Current { get; }
}

public sealed record AuditEntryView(
    long Id,
    DateTimeOffset OccurredAt,
    AuditActorKind ActorKind,
    string ActorName,
    string EntityType,
    string EntityLabel,
    AuditAction Action,
    IReadOnlyList<AuditChange> Changes);

/// <summary>One page of the change log, newest first. <see cref="Next"/> continues it, null at the end.</summary>
public sealed record AuditPage(IReadOnlyList<AuditEntryView> Entries, long? Next);

/// <summary>Reading the change log. Writing happens automatically whenever data is saved.</summary>
public interface IAuditLog
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    /// <summary>Entries of the Mandant that is open in the current request.</summary>
    Task<AuditPage> ListForCurrentMandantAsync(long? before, int take, CancellationToken cancellationToken);

    /// <summary>Changes to Mandanten, access and user accounts, for administrators.</summary>
    Task<AuditPage> ListAdministrativeAsync(long? before, int take, CancellationToken cancellationToken);
}
