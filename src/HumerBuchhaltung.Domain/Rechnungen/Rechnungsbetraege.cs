using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Rechnungen;

/// <summary>One position as the totals need it: quantity, price per unit without tax, the tax rate of its key.</summary>
public sealed record RechnungsPositionWerte(decimal Menge, decimal Einzelpreis, decimal SteuersatzProzent);

/// <summary>The amounts of one position: net to the cent, its Umsatzsteuer to the cent, and both together.</summary>
public sealed record RechnungsPositionBetrag(decimal Netto, decimal SteuersatzProzent, decimal Umsatzsteuer, decimal Brutto);

/// <summary>The positions of one tax rate together, as § 11 Abs. 1 Z 3 lit. e and f UStG asks: Entgelt, rate and tax per rate.</summary>
public sealed record RechnungsSteuersatzSumme(decimal SteuersatzProzent, decimal Netto, decimal Umsatzsteuer, decimal Brutto);

/// <summary>
/// The figures of an invoice: every position on its own, the sums per tax rate (highest rate first) and the totals. Each
/// position is rounded to the cent (net = quantity × price, its tax = net × rate, both commercially via
/// <see cref="MoneyRounding"/>); every sum is the sum of the rounded positions, so that the invoice adds up line by line.
/// The PDF and the Buchung take these figures as they are.
/// </summary>
public sealed record Rechnungsbetraege(
    IReadOnlyList<RechnungsPositionBetrag> Positionen,
    IReadOnlyList<RechnungsSteuersatzSumme> JeSteuersatz,
    decimal Netto,
    decimal Umsatzsteuer,
    decimal Brutto)
{
    /// <summary>The most a quantity may be, either way.</summary>
    public const decimal MaxMenge = 1_000_000m;

    public static Rechnungsbetraege Berechnen(IEnumerable<RechnungsPositionWerte> positionen)
    {
        ArgumentNullException.ThrowIfNull(positionen);
        var betraege = new List<RechnungsPositionBetrag>();
        foreach (var position in positionen)
        {
            ArgumentNullException.ThrowIfNull(position, nameof(positionen));
            ArgumentOutOfRangeException.ThrowIfNegative(position.SteuersatzProzent);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(position.SteuersatzProzent, 100m);
            var netto = NettoAus(position.Menge, position.Einzelpreis);
            var umsatzsteuer = MoneyRounding.Umsatzsteuer(netto, position.SteuersatzProzent);
            betraege.Add(new RechnungsPositionBetrag(netto, position.SteuersatzProzent, umsatzsteuer, netto + umsatzsteuer));
        }

        return Aus(betraege);
    }

    /// <summary>The figures from positions whose amounts are fixed already (stored at issuing, or negated for a Stornorechnung).</summary>
    public static Rechnungsbetraege Aus(IReadOnlyList<RechnungsPositionBetrag> positionen)
    {
        ArgumentNullException.ThrowIfNull(positionen);
        var jeSatz = positionen
            .GroupBy(position => position.SteuersatzProzent)
            .OrderByDescending(gruppe => gruppe.Key)
            .Select(gruppe => new RechnungsSteuersatzSumme(gruppe.Key, gruppe.Sum(p => p.Netto), gruppe.Sum(p => p.Umsatzsteuer), gruppe.Sum(p => p.Brutto)))
            .ToList();
        return new Rechnungsbetraege(
            [.. positionen],
            jeSatz,
            positionen.Sum(position => position.Netto),
            positionen.Sum(position => position.Umsatzsteuer),
            positionen.Sum(position => position.Brutto));
    }

    /// <summary>Quantity times price, to the cent.</summary>
    public static decimal NettoAus(decimal menge, decimal einzelpreis) => MoneyRounding.ToCents(menge * einzelpreis);
}
