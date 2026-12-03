using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Application.Regelwerk;

/// <summary>Which amount of a position was typed from the Beleg.</summary>
public enum Betragsart
{
    /// <summary>With the tax, as receipts mostly print it.</summary>
    Brutto,

    /// <summary>Without the tax, as invoices often print it.</summary>
    Netto,
}

/// <summary>
/// One position as it is being typed: the Steuerschlüssel, the amount as on the Beleg and, once typed,
/// the Umsatzsteuer printed on it, which then counts instead of the calculated one.
/// </summary>
public sealed record BetragsEingabe(string? Steuerschluessel, Betragsart? Betragsart, decimal? Betrag, decimal? Umsatzsteuer, decimal? PrivatanteilProzent);

/// <summary>The positions of a Buchung being typed, for the amounts the form shows.</summary>
public sealed record BetragsAnfrage(IReadOnlyList<BetragsEingabe>? Positionen);

/// <summary>Netto, Umsatzsteuer and Brutto, each rounded to cents.</summary>
public sealed record Betraege(decimal Netto, decimal Umsatzsteuer, decimal Brutto);

/// <summary>
/// The amounts of one position as they would be saved. <see cref="BerechneteUmsatzsteuer"/> is what the
/// rate gives, a proposal and check; when the Umsatzsteuer of the Beleg was typed, that one is in
/// <see cref="Betraege.Umsatzsteuer"/>. With a Privatanteil, the business share of the net amount and of
/// the Vorsteuer (zero for a key without Vorsteuerabzug), each rounded per position, and <see cref="BetrieblichBrutto"/>, the
/// share of the gross amount rounded once: what counts where no Vorsteuer is deducted at all, as in the
/// Arbeitnehmerveranlagung. For an innergemeinschaftlicher Erwerb
/// <see cref="Erwerbsteuer"/> is the tax the Fachkern calculates on the net amount (the Beleg shows none, so Netto equals
/// Brutto); information for the form, it is reported and deducted again in the UVA.
/// </summary>
public sealed record PositionsBetraege(
    decimal Netto,
    decimal Umsatzsteuer,
    decimal Brutto,
    decimal BerechneteUmsatzsteuer,
    decimal? BetrieblichNetto,
    decimal? AbziehbareVorsteuer,
    decimal? Erwerbsteuer = null,
    decimal? BetrieblichBrutto = null);

/// <summary>Per position the amounts, or null while key or amount are missing or the key is not in the rule set; and the total of those known.</summary>
public sealed record BetragsAntwort(IReadOnlyList<PositionsBetraege?> Positionen, Betraege Summe);

/// <summary>
/// The amounts a Buchung form shows while a person types, calculated by the rule set of the year, so that
/// the web app does no tax arithmetic of its own. Everything here is a proposal: the amounts printed on
/// the Beleg count, and the server checks them again when the Buchung is saved.
/// </summary>
public static class Betragsvorschlag
{
    /// <summary>The most positions one question may carry.</summary>
    public const int MaxPositionen = 100;

    /// <summary>The largest amount taken, in euros; anything beyond is not a Beleg of these books.</summary>
    public const decimal MaxBetrag = 1_000_000_000m;

    /// <summary>The amounts by the rule set of <paramref name="jahr"/>; null for a year without one.</summary>
    public static BetragsAntwort? Berechne(int jahr, IReadOnlyList<BetragsEingabe> positionen)
    {
        ArgumentNullException.ThrowIfNull(positionen);
        if (!Regelwerke.Exists(jahr))
        {
            return null;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var ergebnis = positionen.Select(position => Position(regelwerk, position)).ToList();
        var bekannt = ergebnis.OfType<PositionsBetraege>().ToList();
        return new BetragsAntwort(
            ergebnis,
            new Betraege(bekannt.Sum(position => position.Netto), bekannt.Sum(position => position.Umsatzsteuer), bekannt.Sum(position => position.Brutto)));
    }

    private static PositionsBetraege? Position(Jahresregelwerk regelwerk, BetragsEingabe eingabe)
    {
        if (eingabe is not { Steuerschluessel: { } code, Betragsart: { } art, Betrag: { } roh }
            || Math.Abs(roh) > MaxBetrag
            || Math.Abs(eingabe.Umsatzsteuer ?? 0m) > MaxBetrag
            || !regelwerk.TryGetSteuerschluessel(code, out var key))
        {
            return null;
        }

        var betrag = MoneyRounding.ToCents(roh);
        var (netto, berechnet) = art == Betragsart.Brutto
            ? BuchungAusVorlage.BetraegeAusBrutto(betrag, key.RatePercent)
            : (betrag, key.CalculateUmsatzsteuer(betrag));

        // A key without a rate carries no tax, whatever was typed; otherwise the tax of the Beleg counts.
        var ust = key.RatePercent == 0m ? 0m : eingabe.Umsatzsteuer is { } lautBeleg ? MoneyRounding.ToCents(lautBeleg) : berechnet;
        (netto, var brutto) = art == Betragsart.Brutto ? (betrag - ust, betrag) : (netto, netto + ust);

        decimal? erwerbsteuer = key.IsInnergemeinschaftlicherErwerb ? key.CalculateErwerbsteuer(netto) : null;
        decimal? betrieblich = null;
        decimal? vorsteuer = null;
        decimal? betrieblichBrutto = null;
        if (eingabe.PrivatanteilProzent is { } privat and > 0m and <= 100m)
        {
            betrieblich = Privatanteil.BusinessShare(netto, privat);
            vorsteuer = key.AllowsVorsteuerabzug ? Privatanteil.BusinessShare(erwerbsteuer ?? ust, privat) : 0m;
            betrieblichBrutto = Privatanteil.BusinessShare(brutto, privat);
        }

        return new PositionsBetraege(netto, ust, brutto, berechnet, betrieblich, vorsteuer, erwerbsteuer, betrieblichBrutto);
    }
}
