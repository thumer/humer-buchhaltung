using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// A Buchung prepared from a Vorlage, for the form to start with. Nothing is stored: a person checks it
/// against the Beleg, adds the Belegnummer and saves it like any other Buchung.
/// </summary>
/// <param name="Buchung">The input with partner, Kategorie, Steuerschlüssel, amounts and dates filled in.</param>
/// <param name="Jahr">The year whose rule set the amounts were split by: the year of the Leistungsdatum, else of the Belegdatum.</param>
/// <param name="SteuerschluesselBekannt">
/// False when the rule set of that year has no such key (a key that ended, like the 0 % rate in 2026) or
/// there is no rule set for the year. Then only the gross amount is filled in, and the person picks a key.
/// </param>
public sealed record VorlageVorschlag(BuchungData Buchung, int Jahr, bool SteuerschluesselBekannt);

public static class BuchungAusVorlage
{
    /// <summary>
    /// The Buchung the Vorlage stands for, dated <paramref name="belegdatum"/> (usually today). For a missing
    /// period, <paramref name="leistungsdatum"/> is its last day and puts the Buchung into it. The gross amount
    /// is the expected one unless <paramref name="brutto"/> says otherwise; net amount and Umsatzsteuer are split
    /// from it by the rate of the Steuerschlüssel in the rule set of the year (<see cref="BetraegeAusBrutto"/>).
    /// </summary>
    public static VorlageVorschlag Erstellen(Vorlage vorlage, DateOnly belegdatum, DateOnly? leistungsdatum, decimal? brutto = null)
    {
        ArgumentNullException.ThrowIfNull(vorlage);
        var betrag = MoneyRounding.ToCents(brutto ?? vorlage.ErwartetBrutto);
        var jahr = VorlagenAbgleich.Stichtag(belegdatum, leistungsdatum).Year;
        Steuerschluessel? key = null;
        var bekannt = Regelwerke.Exists(jahr) && Regelwerke.ForJahr(jahr).TryGetSteuerschluessel(vorlage.Steuerschluessel, out key);

        decimal? netto = null;
        decimal? umsatzsteuer = null;
        if (bekannt)
        {
            (netto, umsatzsteuer) = BetraegeAusBrutto(betrag, key!.RatePercent);
        }

        var position = new BuchungPositionData(
            vorlage.Bezeichnung,
            vorlage.KategorieId,
            vorlage.Steuerschluessel,
            netto,
            umsatzsteuer,
            betrag,
            vorlage.PrivatanteilProzent);
        var buchung = new BuchungData(
            vorlage.Art,
            vorlage.GeschaeftspartnerId,
            Belegnummer: null,
            belegdatum,
            leistungsdatum,
            Zahlungsdatum: null,
            vorlage.Zahlungsweg,
            vorlage.TechnischeAnlageId,
            Begruendung: null,
            [position]);
        return new VorlageVorschlag(buchung, jahr, bekannt);
    }

    /// <summary>
    /// Net amount and Umsatzsteuer of a gross amount at <paramref name="ratePercent"/>, for Belege that print
    /// only the total: the net amount is rounded to cents, the Umsatzsteuer is the rest, so that both add up
    /// to the gross amount exactly. A proposal; the amounts printed on the Beleg count.
    /// </summary>
    public static (decimal Netto, decimal Umsatzsteuer) BetraegeAusBrutto(decimal brutto, decimal ratePercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ratePercent);
        var netto = MoneyRounding.ToCents(brutto * 100m / (100m + ratePercent));
        return (netto, MoneyRounding.ToCents(brutto) - netto);
    }
}
