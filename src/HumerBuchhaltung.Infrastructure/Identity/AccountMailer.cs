using HumerBuchhaltung.Application.Email;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Writes the e-mails that belong to an account: the link for setting a password, the invitation
/// and the notice about a reset second factor. Failures of the e-mail service are thrown; each
/// caller decides whether its answer may reveal them.
/// </summary>
public sealed class AccountMailer(UserManager<AppUser> users, IEmailSender email)
{
    /// <summary>Path of the page in the web app where a password is set; the token travels in the URL fragment.</summary>
    public const string SetPasswordPath = "/passwort-setzen";

    private const string AppName = "Humer Buchhaltung";

    private static int LinkHours => (int)IdentitySetup.PasswordLinkLifetime.TotalHours;

    /// <summary>For "forgot password": someone asked for a link on the sign-in page.</summary>
    public async Task SendPasswordLinkAsync(AppUser user, Uri baseUrl, CancellationToken cancellationToken)
    {
        var link = await CreateLinkAsync(user, baseUrl);
        var body =
            $"""
             Guten Tag,

             für diese Adresse wurde angefordert, ein Passwort für die {AppName} festzulegen.
             Über diesen Link kann das Passwort gesetzt werden:

             {link}

             Der Link gilt {LinkHours} Stunden und nur einmal.
             Wer das nicht angefordert hat, kann diese Nachricht ignorieren; es ändert sich nichts.
             """;

        await email.SendAsync(
            new EmailMessage(user.Email!, $"Passwort für die {AppName} festlegen", body),
            cancellationToken);
    }

    /// <summary>For a new account: an administrator created it, the person sets the first password.</summary>
    public async Task SendInvitationAsync(AppUser user, Uri baseUrl, CancellationToken cancellationToken)
    {
        var link = await CreateLinkAsync(user, baseUrl);
        var body =
            $"""
             Guten Tag {user.DisplayName},

             für diese Adresse wurde ein Zugang zur {AppName} angelegt.
             Über diesen Link wird das Passwort festgelegt:

             {link}

             Der Link gilt {LinkHours} Stunden und nur einmal. Ist er abgelaufen, lässt sich auf der
             Anmeldeseite unter „Passwort vergessen oder noch keines festgelegt?“ jederzeit ein neuer anfordern.

             Bei der ersten Anmeldung wird zusätzlich eine Authenticator-App am Handy eingerichtet.
             """;

        await email.SendAsync(
            new EmailMessage(user.Email!, $"Zugang zur {AppName}", body),
            cancellationToken);
    }

    public Task SendSecondFactorResetNoticeAsync(AppUser user, CancellationToken cancellationToken)
    {
        var body =
            $"""
             Guten Tag {user.DisplayName},

             der zweite Faktor für diesen Zugang zur {AppName} wurde von einem Administrator zurückgesetzt.
             Bei der nächsten Anmeldung wird die Authenticator-App neu eingerichtet; die bisherigen
             Wiederherstellungscodes und Passkeys gelten nicht mehr.

             Wer das nicht veranlasst hat, meldet sich bitte umgehend beim Administrator.
             """;

        return email.SendAsync(
            new EmailMessage(user.Email!, $"Zweiter Faktor für die {AppName} zurückgesetzt", body),
            cancellationToken);
    }

    /// <summary>A new way to sign in was added; the owner of the account should know about it.</summary>
    public Task SendPasskeyAddedNoticeAsync(AppUser user, string passkeyName, CancellationToken cancellationToken)
    {
        var body =
            $"""
             Guten Tag {user.DisplayName},

             für diesen Zugang zur {AppName} wurde ein Passkey hinzugefügt: {passkeyName}
             Damit ist die Anmeldung ohne Passwort und Code möglich.

             Wer das nicht selbst war, entfernt den Passkey bitte unter „Mein Zugang“, legt ein neues
             Passwort fest und meldet sich beim Administrator.
             """;

        return email.SendAsync(
            new EmailMessage(user.Email!, $"Passkey für die {AppName} hinzugefügt", body),
            cancellationToken);
    }

    private async Task<string> CreateLinkAsync(AppUser user, Uri baseUrl)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var root = baseUrl.AbsoluteUri.TrimEnd('/');

        // The token is placed in the fragment so that it never reaches server or proxy logs.
        return $"{root}{SetPasswordPath}#email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}";
    }
}
