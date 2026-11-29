namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// A kind of cost that is not entered in the books at all, for example the own work of the partners.
/// A Buchung with it is refused, and whoever looks for it reads <see cref="Hint"/> why. The rule set
/// brings the general ones; a Mandant can add its own in the Stammdaten.
/// </summary>
public sealed record NichtAnsetzbareKostenart
{
    public NichtAnsetzbareKostenart(string code, string label, string hint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(hint);
        Code = code;
        Label = label;
        Hint = hint;
    }

    /// <summary>Stable code: EigeneArbeitsleistung, Grundstueckskosten …</summary>
    public string Code { get; }

    /// <summary>German name as a person would look for it.</summary>
    public string Label { get; }

    /// <summary>One or two German sentences why it is not entered and what to do instead.</summary>
    public string Hint { get; }
}
