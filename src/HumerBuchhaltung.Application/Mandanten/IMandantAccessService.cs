using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Application.Mandanten;

public sealed record MandantSummary(Guid Id, string Name, MandantType Type);

/// <summary>What a user needs to find their way: the Mandanten they may work in.</summary>
public interface IMandantAccessService
{
    Task<IReadOnlyList<MandantSummary>> ListForUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The access check of every request into a Mandant. Returns the Mandant when the user may
    /// work in it, otherwise null, without telling whether it exists.
    /// </summary>
    Task<MandantSummary?> FindForUserAsync(Guid userId, Guid mandantId, CancellationToken cancellationToken);
}
