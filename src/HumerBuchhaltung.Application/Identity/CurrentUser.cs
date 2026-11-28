namespace HumerBuchhaltung.Application.Identity;

/// <summary>The signed-in user as the rest of the application sees them.</summary>
public sealed record CurrentUser(Guid Id, string Email, string DisplayName, bool IsAdmin);

/// <summary>Claim types written into the session and read back from it.</summary>
public static class AppClaimTypes
{
    public const string DisplayName = "hb:name";
    public const string IsAdmin = "hb:admin";
}
