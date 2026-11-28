namespace HumerBuchhaltung.Domain.Geldwerte;

/// <summary>
/// Einheitliche Rundung für alle Geldbeträge. Gerundet wird je Position auf Cent,
/// kaufmännisch (ab 5 von null weg). Summen werden aus bereits gerundeten Positionen gebildet.
/// </summary>
public static class Rundung
{
    public const int Nachkommastellen = 2;

    public static decimal AufCent(decimal betrag) =>
        Math.Round(betrag, Nachkommastellen, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Rechnerische Umsatzsteuer aus Nettobetrag und Steuersatz in Prozent.
    /// Dient als Vorschlag und zur Plausibilitätsprüfung; maßgeblich ist der Betrag laut Beleg.
    /// </summary>
    public static decimal Umsatzsteuer(decimal netto, decimal steuersatzProzent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(steuersatzProzent);
        return AufCent(netto * steuersatzProzent / 100m);
    }
}
