using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Application.Mandanten;

/// <summary>A Mandant as the administration sees it: the master line and who has access.</summary>
public sealed record MandantWithAccess(Guid Id, string Name, MandantType Type, IReadOnlyList<Guid> UserIds);

public sealed record MandantInput(string? Name, MandantType? Type);

public enum MandantAdminError
{
    NotFound,
    InvalidName,
    InvalidType,

    /// <summary>The list of users names someone who does not exist.</summary>
    UnknownUser,
}

public sealed record MandantAdminResult(MandantWithAccess? Mandant, MandantAdminError? Error)
{
    public static MandantAdminResult Failed(MandantAdminError error) => new(null, error);
}

/// <summary>
/// Creating Mandanten and deciding who may work in them. This is the administrator's part;
/// it gives no access to what is recorded inside a Mandant.
/// </summary>
public interface IMandantAdministrationService
{
    Task<IReadOnlyList<MandantWithAccess>> ListAsync(CancellationToken cancellationToken);

    Task<MandantAdminResult> CreateAsync(MandantInput input, CancellationToken cancellationToken);

    Task<MandantAdminResult> UpdateAsync(Guid id, MandantInput input, CancellationToken cancellationToken);

    /// <summary>Replaces the list of users with access: missing ones lose it, new ones get it.</summary>
    Task<MandantAdminResult> SetUsersAsync(Guid id, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}
