using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

/// <summary>
/// Writes the e-mails that belong to an account: the link for setting a password, the invitation
/// and the notice about a reset second factor. Failures of the e-mail service are thrown; each
/// caller decides whether its answer may reveal them.
/// </summary>
internal sealed class AccountMailer(UserManager<AppUser> users, IEmailSender email)
{
    /// <summary>Path of the page in the web app where a password is set; the token travels in the URL fragment.</summary>
    public const string SetPasswordPath = "/passwort-setzen";

    /// <summary>
    /// Part of the link of an invitation. It only tells the page that there is nothing to reset yet,
    /// so that it does not offer to; the server decides by the account, never by this mark.
    /// </summary>
    public const string FirstPasswordMark = "&neu=1";

    private const string AppName = "Humer Buchhaltung";

    private static int LinkHours => (int)IdentitySetup.PasswordLinkLifetime.TotalHours;

    /// <summary>
    /// For "forgot password": someone asked for a link on the sign-in page. It goes to the address
    /// of the account, or to its second address when <paramref name="sendTo"/> names that one.
    /// </summary>
    public async Task SendPasswordLinkAsync(AppUser user, Uri baseUrl, CancellationToken cancellationToken, string? sendTo = null)
    {
        var link = await CreateLinkAsync(user, baseUrl, firstPassword: false);
        var body =
            $"""
             Guten Tag,

             für diese Adresse wurde angefordert, ein Passwort für die {AppName} festzulegen.
             Über diesen Link kann das Passwort gesetzt werden:

             {link}

             Der Link gilt {LinkHours} Stunden und nur einmal.
             Ist das Handy mit der Authenticator-App verloren, lässt sich dort auch der zweite Faktor zurücksetzen.
             Wer das nicht angefordert hat, kann diese Nachricht ignorieren; es ändert sich nichts.
             """;

        await email.SendAsync(
            new EmailMessage(sendTo ?? user.Email!, $"Passwort für die {AppName} festlegen", body),
            cancellationToken);
    }

    /// <summary>For a new account: an administrator created it, the person sets the first password.</summary>
    public async Task SendInvitationAsync(AppUser user, Uri baseUrl, CancellationToken cancellationToken)
    {
        var link = await CreateLinkAsync(user, baseUrl, firstPassword: true);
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

    /// <summary>
    /// The second factor was reset, either by an administrator or by the person through the
    /// password link. The owner of the account should know in both cases.
    /// </summary>
    public Task SendSecondFactorResetNoticeAsync(AppUser user, bool byAdministrator, CancellationToken cancellationToken)
    {
        var how = byAdministrator
            ? "von einem Administrator"
            : "zusammen mit dem Passwort über den Link aus der E-Mail";
        var body =
            $"""
             Guten Tag {user.DisplayName},

             der zweite Faktor für diesen Zugang zur {AppName} wurde {how} zurückgesetzt.
             Bei der nächsten Anmeldung wird die Authenticator-App neu eingerichtet; die bisherigen
             Wiederherstellungscodes und Passkeys gelten nicht mehr.

             Wer das nicht veranlasst hat, meldet sich bitte umgehend beim Administrator.
             """;

        return email.SendAsync(
            new EmailMessage(user.Email!, $"Zweiter Faktor für die {AppName} zurückgesetzt", body),
            cancellationToken);
    }

    /// <summary>
    /// The second address was set, changed or removed. Whoever reads that mailbox can get into the
    /// account, so the first address is told every time. The new address appears shortened.
    /// </summary>
    public Task SendSecondEmailChangedNoticeAsync(AppUser user, CancellationToken cancellationToken)
    {
        var what = user.SecondEmail is null
            ? "Die zweite E-Mail-Adresse wurde entfernt."
            : $"Als zweite E-Mail-Adresse ist jetzt {UserRules.MaskEmail(user.SecondEmail)} hinterlegt. Auch an sie kann der Link zum Festlegen des Passworts gehen.";
        var body =
            $"""
             Guten Tag {user.DisplayName},

             für diesen Zugang zur {AppName} hat sich etwas geändert:
             {what}

             Wer das nicht selbst war, legt bitte sofort ein neues Passwort fest, prüft die Adresse
             unter „Mein Zugang“ und meldet sich beim Administrator.
             """;

        return email.SendAsync(
            new EmailMessage(user.Email!, $"Zweite E-Mail-Adresse für die {AppName} geändert", body),
            cancellationToken);
    }

    /// <summary>The person changed the password while signed in; the owner of the account should know.</summary>
    public Task SendPasswordChangedNoticeAsync(AppUser user, CancellationToken cancellationToken)
    {
        var body =
            $"""
             Guten Tag {user.DisplayName},

             das Passwort für diesen Zugang zur {AppName} wurde soeben geändert.
             Andere Anmeldungen mit diesem Zugang enden innerhalb weniger Minuten.

             Wer das nicht selbst war, legt bitte sofort über „Passwort vergessen“ auf der Anmeldeseite
             ein neues Passwort fest und meldet sich beim Administrator.
             """;

        return email.SendAsync(
            new EmailMessage(user.Email!, $"Passwort für die {AppName} geändert", body),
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

    private async Task<string> CreateLinkAsync(AppUser user, Uri baseUrl, bool firstPassword)
    {
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var root = baseUrl.AbsoluteUri.TrimEnd('/');

        // The token is placed in the fragment so that it never reaches server or proxy logs.
        return $"{root}{SetPasswordPath}#email={Uri.EscapeDataString(user.Email!)}{(firstPassword ? FirstPasswordMark : string.Empty)}&token={Uri.EscapeDataString(token)}";
    }
}
