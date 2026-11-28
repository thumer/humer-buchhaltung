namespace HumerBuchhaltung.Application;

/// <summary>How the application is being run.</summary>
public enum OperatingMode
{
    /// <summary>Real operation with database, sign-in and external services.</summary>
    Normal = 0,

    /// <summary>
    /// Demonstration and browser tests: fictitious Mandanten, automatic sign-in,
    /// no external services (e-mail, AI, mailbox). Never use with real data.
    /// </summary>
    Demo = 1,
}

public sealed class AppOptions
{
    public const string SectionName = "App";

    public OperatingMode Mode { get; set; } = OperatingMode.Normal;

    /// <summary>
    /// Public address of the application, used in links sent by e-mail
    /// (for example <c>https://example.azurewebsites.net</c>). When empty, the address of
    /// the current request is used, which is only acceptable during local development.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>
    /// E-mail address of the first administrator. The account is created at startup if it
    /// does not exist yet; the person then sets a password through "forgot password".
    /// </summary>
    public string? InitialAdminEmail { get; set; }

    /// <summary>
    /// How many sign-in and password requests one network address may send per minute.
    /// Slows down password guessing and flooding a mailbox with reset links.
    /// </summary>
    public int AuthRequestsPerMinute { get; set; } = 20;
}
