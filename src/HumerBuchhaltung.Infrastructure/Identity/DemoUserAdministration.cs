using HumerBuchhaltung.Application.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Demo mode only: fictitious users held in memory, so that the administration page can be shown
/// and browser-tested without a database. Nothing is stored and no e-mail is sent; a restart
/// brings the original list back.
/// </summary>
internal sealed class DemoUserAdministration(TimeProvider time) : IUserAdministration
{
    private readonly Lock _lock = new();
    private readonly List<UserSummary> _users = CreateUsers(time.GetUtcNow());

    public Task<bool> IsActiveAdminAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(userId == DemoUser.Id);

    public Task<IReadOnlyList<UserSummary>> ListAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<UserSummary> sorted = [.. _users.OrderBy(user => user.DisplayName, StringComparer.CurrentCulture)];
            return Task.FromResult(sorted);
        }
    }

    public Task<UserAdminResult> InviteAsync(NewUser user, Uri baseUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        var email = UserRules.NormalizeEmail(user.Email);
        if (email is null)
        {
            return Failed(UserAdminError.InvalidEmail);
        }

        var displayName = UserRules.NormalizeDisplayName(user.DisplayName);
        if (displayName is null)
        {
            return Failed(UserAdminError.InvalidDisplayName);
        }

        lock (_lock)
        {
            if (_users.Any(existing => string.Equals(existing.Email, email, StringComparison.OrdinalIgnoreCase)))
            {
                return Failed(UserAdminError.EmailInUse);
            }

            var created = new UserSummary(
                Guid.CreateVersion7(), email, displayName, user.IsAdmin, UserStatus.Invited, false, null, time.GetUtcNow(), null);
            _users.Add(created);
            return Done(created);
        }
    }

    public Task<UserAdminResult> UpdateAsync(Guid id, UserChange change, Guid actingUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        var displayName = UserRules.NormalizeDisplayName(change.DisplayName);
        return Change(id, user =>
        {
            if (displayName is null)
            {
                return UserAdminError.InvalidDisplayName;
            }

            return id == actingUserId && user.IsAdmin && !change.IsAdmin ? UserAdminError.OwnAccount : null;
        }, user => user with { DisplayName = displayName!, IsAdmin = change.IsAdmin });
    }

    public Task<UserAdminResult> DeactivateAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken) =>
        Change(
            id,
            _ => id == actingUserId ? UserAdminError.OwnAccount : null,
            user => user with { Status = UserStatus.Deactivated, LockedUntil = null });

    public Task<UserAdminResult> ActivateAsync(Guid id, CancellationToken cancellationToken) =>
        Change(
            id,
            _ => null,
            user => user with
            {
                Status = user.Status == UserStatus.Deactivated ? UserStatus.Active : user.Status,
                LockedUntil = null,
            });

    public Task<UserAdminResult> SendPasswordLinkAsync(Guid id, Uri baseUrl, CancellationToken cancellationToken) =>
        Change(id, user => user.Status == UserStatus.Deactivated ? UserAdminError.Deactivated : null, user => user);

    public Task<UserAdminResult> ResetSecondFactorAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken) =>
        Change(
            id,
            _ => id == actingUserId ? UserAdminError.OwnAccount : null,
            user => user with { SecondFactorEnabled = false });

    private Task<UserAdminResult> Change(Guid id, Func<UserSummary, UserAdminError?> check, Func<UserSummary, UserSummary> change)
    {
        lock (_lock)
        {
            var index = _users.FindIndex(user => user.Id == id);
            if (index < 0)
            {
                return Failed(UserAdminError.NotFound);
            }

            if (check(_users[index]) is { } error)
            {
                return Failed(error);
            }

            _users[index] = change(_users[index]);
            return Done(_users[index]);
        }
    }

    private static Task<UserAdminResult> Done(UserSummary user) => Task.FromResult(new UserAdminResult(user, null));

    private static Task<UserAdminResult> Failed(UserAdminError error) => Task.FromResult(UserAdminResult.Failed(error));

    private static List<UserSummary> CreateUsers(DateTimeOffset now) =>
    [
        new(DemoUser.Id, DemoUser.Email, DemoUser.DisplayName, true, UserStatus.Active, true, null, now.AddDays(-40), now.AddMinutes(-5)),
        new(new Guid("00000000-0000-7000-8000-00000000d3a1"), "anna.muster@example.invalid", "Anna Muster", false, UserStatus.Active, true, null, now.AddDays(-38), now.AddDays(-1)),
        new(new Guid("00000000-0000-7000-8000-00000000d3a2"), "bernd.beispiel@example.invalid", "Bernd Beispiel", false, UserStatus.Active, true, now.AddMinutes(12), now.AddDays(-38), now.AddDays(-9)),
        new(new Guid("00000000-0000-7000-8000-00000000d3a3"), "clara.probe@example.invalid", "Clara Probe", false, UserStatus.Invited, false, null, now.AddDays(-2), null),
        new(new Guid("00000000-0000-7000-8000-00000000d3a4"), "dora.vorlage@example.invalid", "Dora Vorlage", false, UserStatus.Deactivated, true, null, now.AddDays(-30), now.AddDays(-20)),
    ];
}

public static class DemoUserAdministrationExtensions
{
    public static IServiceCollection AddDemoUserAdministration(this IServiceCollection services) =>
        services.AddSingleton<IUserAdministration, DemoUserAdministration>();
}
