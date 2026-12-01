using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Rechnungen;

/// <summary>
/// One turnover as the Kleinunternehmer limit counts it: the day it was performed (Ausführung) and its amount gross,
/// negative for a cancellation.
/// </summary>
public sealed record KleinunternehmerUmsatz(Guid BuchungId, DateOnly Ausfuehrung, decimal Betrag);

/// <summary>
/// The turnover counter of a year (requirement H-13): the sum against the limit of the year, the level, how much is left,
/// the day the limit and the tolerance were crossed, and the previous year (whoever exceeded the limit there is no
/// Kleinunternehmer this year).
/// </summary>
public sealed record KleinunternehmerStand(
    int Jahr,
    Kleinunternehmerregel Regel,
    decimal Umsatz,
    decimal UmsatzVorjahr,
    KleinunternehmerStufe Stufe,
    KleinunternehmerFolge Folge,
    bool VorjahrUeberschritten,
    decimal BisZurGrenze,
    DateOnly? GrenzeUeberschrittenAm,
    DateOnly? ToleranzUeberschrittenAm);

/// <summary>
/// Counts the turnovers of a year for the Kleinunternehmerregelung (§ 6 Abs. 1 Z 27 UStG; UStR 2000 Rz 995–996): by the day
/// each was performed, gross, cancellations negative. Which turnovers count is for the caller to say; this only adds and
/// compares with the rule of the year.
/// </summary>
public static class KleinunternehmerZaehler
{
    /// <param name="umsaetze">The turnovers of <paramref name="jahr"/> and of the year before; others are left out.</param>
    public static KleinunternehmerStand Berechnen(int jahr, Kleinunternehmerregel regel, IEnumerable<KleinunternehmerUmsatz> umsaetze)
    {
        ArgumentNullException.ThrowIfNull(regel);
        ArgumentNullException.ThrowIfNull(umsaetze);
        var liste = umsaetze.ToList();
        var imJahr = liste.Where(umsatz => umsatz.Ausfuehrung.Year == jahr).OrderBy(umsatz => umsatz.Ausfuehrung).ThenBy(umsatz => umsatz.BuchungId).ToList();
        var vorjahr = liste.Where(umsatz => umsatz.Ausfuehrung.Year == jahr - 1).Sum(umsatz => umsatz.Betrag);
        var summe = imJahr.Sum(umsatz => umsatz.Betrag);

        // The first day the running sum went above the limit and above the tolerance, in the order performed.
        DateOnly? grenze = null;
        DateOnly? toleranz = null;
        var laufend = 0m;
        foreach (var umsatz in imJahr)
        {
            laufend += umsatz.Betrag;
            if (grenze is null && laufend > regel.Umsatzgrenze)
            {
                grenze = umsatz.Ausfuehrung;
            }

            if (toleranz is null && laufend > regel.Toleranzgrenze)
            {
                toleranz = umsatz.Ausfuehrung;
            }
        }

        return new KleinunternehmerStand(
            jahr,
            regel,
            summe,
            vorjahr,
            regel.Stufe(summe),
            regel.Folge(summe),
            vorjahr > regel.Umsatzgrenze,
            Math.Max(0m, regel.Umsatzgrenze - summe),
            grenze,
            toleranz);
    }
}
