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
}
