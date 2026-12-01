namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>What one position adds to one figure. The items of a figure add up to it.</summary>
public sealed record UvaPosten(Guid PositionId, decimal Amount);

/// <summary>
/// The figure of one Kennzahl with its derivation: <see cref="Posten"/> add up to <see cref="Amount"/>,
/// <see cref="SteuerPosten"/> to <see cref="Steuer"/> – except for a Bemessungsgrundlage whose total was negative and is
/// reported as zero: then the items add up to <see cref="RechnerischBetrag"/> and <see cref="RechnerischSteuer"/>, the
/// figure as calculated, and the tax went into the correction (090).
/// </summary>
public sealed record UvaKennzahlWert(
    UvaKennzahl Kennzahl,
    decimal Amount,
    decimal? Steuer,
    IReadOnlyList<UvaPosten> Posten,
    IReadOnlyList<UvaPosten> SteuerPosten,
    decimal? RechnerischBetrag = null,
    decimal? RechnerischSteuer = null)
{
    public string Nummer => Kennzahl.Nummer;

    /// <summary>A negative Bemessungsgrundlage reported as zero (<see cref="RechnerischBetrag"/> is what it was).</summary>
    public bool AufNullGesetzt => RechnerischBetrag is not null;
}

/// <summary>
/// The figures of a Umsatzsteuervoranmeldung, all Kennzahlen of the form in its order (also those
/// that stay at zero), and the result as Zahllast or Guthaben.
/// </summary>
public sealed class UvaAuswertung
{
    public UvaAuswertung(int jahr, IReadOnlyList<UvaKennzahlWert> kennzahlen, UvaErgebnis ergebnis)
    {
        ArgumentNullException.ThrowIfNull(kennzahlen);
        ArgumentNullException.ThrowIfNull(ergebnis);
        Jahr = jahr;
        Kennzahlen = [.. kennzahlen];
        Ergebnis = ergebnis;
    }

    /// <summary>The Veranlagungsjahr whose rule set calculated the figures.</summary>
    public int Jahr { get; }

    /// <summary>In the order of the form.</summary>
    public IReadOnlyList<UvaKennzahlWert> Kennzahlen { get; }

    public UvaErgebnis Ergebnis { get; }

    public UvaKennzahlWert Get(string nummer) =>
        Kennzahlen.FirstOrDefault(wert => wert.Nummer == nummer)
            ?? throw new KeyNotFoundException($"The UVA {Jahr} has no Kennzahl {nummer}.");
}
