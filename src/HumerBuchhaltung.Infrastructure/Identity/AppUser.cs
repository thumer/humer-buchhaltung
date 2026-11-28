using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// A person who can sign in. Which Mandanten a user may work in is stored separately;
/// <see cref="IsAdmin"/> only allows managing Mandanten and users, it grants no access to data.
/// A user is deactivated by locking the account permanently (lockout end far in the future).
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public const int DisplayNameMaxLength = 100;

    public string DisplayName { get; set; } = string.Empty;

    public bool IsAdmin { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastSignInAt { get; set; }
}
