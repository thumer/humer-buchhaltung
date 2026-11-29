using HumerBuchhaltung.Api.Backup;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Domain.Audit;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>Records the signed-in user as the author of changes; without a session it is the system.</summary>
internal sealed class HttpActorProvider(IHttpContextAccessor accessor) : IActorProvider
{
    public Actor Current
    {
        get
        {
            if (accessor.HttpContext?.User is not { Identity.IsAuthenticated: true } principal)
            {
                return Actor.System;
            }

            // The device that fetches backups is signed in, but it is not a person.
            if (principal.HasClaim(claim => claim.Type == BackupTokenHandler.TokenClaim))
            {
                return Actor.System;
            }

            var user = principal.ToCurrentUser();
            return new Actor(
                AuditActorKind.User,
                user.Id,
                string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email : user.DisplayName);
        }
    }
}
