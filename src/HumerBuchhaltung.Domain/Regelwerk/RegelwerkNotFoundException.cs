namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// There is no rule set for the Veranlagungsjahr. Nothing falls back to another year: rates and
/// Kennzahlen of a year without its rule set would be guesses.
/// </summary>
public sealed class RegelwerkNotFoundException : Exception
{
    public RegelwerkNotFoundException()
        : base("There is no Regelwerk for this Veranlagungsjahr.")
    {
    }

    public RegelwerkNotFoundException(string message)
        : base(message)
    {
    }

    public RegelwerkNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public RegelwerkNotFoundException(int jahr, IEnumerable<int> availableJahre)
        : base($"There is no Regelwerk for the Veranlagungsjahr {jahr}. Available: {string.Join(", ", availableJahre)}.")
    {
        Jahr = jahr;
    }

    /// <summary>The year asked for, when known.</summary>
    public int? Jahr { get; }
}
