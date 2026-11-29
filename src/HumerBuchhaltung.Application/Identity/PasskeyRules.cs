namespace HumerBuchhaltung.Application.Identity;

/// <summary>How many passkeys a user may have and what they are called.</summary>
public static class PasskeyRules
{
    public const int MaxPasskeysPerUser = 10;
    public const int NameMaxLength = 60;

    /// <summary>The name of a passkey nobody gave a name to.</summary>
    public const string DefaultName = "Passkey";

    /// <summary>The trimmed name, cut to <see cref="NameMaxLength"/>; <see cref="DefaultName"/> when empty.</summary>
    public static string NormalizeName(string? value)
    {
        var name = value?.Trim();
        return string.IsNullOrEmpty(name) ? DefaultName : name[..Math.Min(name.Length, NameMaxLength)];
    }
}
