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
