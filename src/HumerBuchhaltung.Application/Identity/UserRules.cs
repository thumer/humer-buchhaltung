using System.Net.Mail;

namespace HumerBuchhaltung.Application.Identity;

/// <summary>What a user's e-mail address and display name must look like.</summary>
public static class UserRules
{
    public const int DisplayNameMaxLength = 100;
    public const int EmailMaxLength = 256;

    /// <summary>Returns the trimmed address, or null when it is not a plain e-mail address.</summary>
    public static string? NormalizeEmail(string? value)
    {
        var email = value?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > EmailMaxLength)
        {
            return null;
        }

        // "Name <address>" and similar forms parse as well; only the bare address is accepted.
        return MailAddress.TryCreate(email, out var parsed)
            && parsed.Address == email
            && parsed.Host.Contains('.', StringComparison.Ordinal)
            ? email
            : null;
    }

    /// <summary>Whether two addresses are the same mailbox as far as the application can tell.</summary>
    public static bool SameEmail(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && string.Equals(first.Trim(), second?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// An address shortened so that its owner recognises it and nobody else learns it:
    /// the first character, five asterisks whatever the length, and the domain.
    /// </summary>
    public static string MaskEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        var trimmed = email.Trim();
        var at = trimmed.LastIndexOf('@');
        return at <= 0 ? "*****" : string.Concat(trimmed.AsSpan(0, 1), "*****", trimmed.AsSpan(at));
    }

    /// <summary>Returns the trimmed name, or null when it is empty or too long.</summary>
    public static string? NormalizeDisplayName(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrEmpty(name) || name.Length > DisplayNameMaxLength ? null : name;
    }

    /// <summary>
    /// Where a password link asked for on the sign-in page goes. It only ever goes to an address
    /// stored with the account: nothing typed means the account's address, otherwise what was typed
    /// chooses between the two stored ones. Anything else gives null, and nothing is sent.
    /// </summary>
    public static string? PasswordLinkRecipient(string? sendTo, string accountEmail, string? secondEmail) =>
        string.IsNullOrWhiteSpace(sendTo) || SameEmail(sendTo, accountEmail)
            ? accountEmail
            : SameEmail(sendTo, secondEmail) ? secondEmail : null;
}

/// <summary>The one fictitious person who is signed in automatically in demo mode.</summary>
public static class DemoUser
{
    public static readonly Guid Id = new("00000000-0000-7000-8000-00000000d3a0");
    public const string Email = "demo@example.invalid";
    public const string DisplayName = "Demo-Benutzerin";

    /// <summary>
    /// Asked for when confirming an action in demo mode (for example adding a passkey).
    /// Not a secret: the demo database holds fictitious data only and never runs in production.
    /// </summary>
    public const string Password = "demo-passwort-2026";
}
