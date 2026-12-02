namespace HumerBuchhaltung.Application.Jahresabschluss;

/// <summary>
/// A save would change something of a closed year (<see cref="Jahr"/>). The services refuse such a step first with a
/// sentence; this is the last line, raised by the rule on saving, for what slips past them (a step at the very moment the
/// year is closed). The API answers it like the services' own refusal: 409 „Jahr abgeschlossen“, never an unexpected error.
/// </summary>
public sealed class JahrAbgeschlossenException : InvalidOperationException
{
    public JahrAbgeschlossenException()
    {
    }

    public JahrAbgeschlossenException(string message)
        : base(message)
    {
    }

    public JahrAbgeschlossenException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public JahrAbgeschlossenException(int jahr, string message)
        : base(message)
    {
        Jahr = jahr;
    }

    /// <summary>The closed year the save would have changed.</summary>
    public int Jahr { get; }
}
