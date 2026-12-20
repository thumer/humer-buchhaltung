using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>How the Umsatzsteuer of a Mandant arises; part of the Steuerprofil.</summary>
public enum Versteuerungsart
{
    /// <summary>
    /// Besteuerung nach vereinnahmten Entgelten (§ 17 UStG): the payment received decides the period.
    /// The usual case for small businesses; the PV-Firma books this way.
    /// </summary>
    Istbesteuerung,

    /// <summary>Besteuerung nach vereinbarten Entgelten (§ 19 Abs. 2 Z 1 lit. a UStG): the service decides the period.</summary>
    Sollbesteuerung,
}

/// <summary>The dates of a Buchung that decide its period. A Storno brings its own dates.</summary>
/// <param name="Kind">Einnahme or Ausgabe.</param>
/// <param name="Belegdatum">Date of the invoice or credit note.</param>
/// <param name="Leistungsdatum">Day, or last day of the period, the service was rendered; when missing, the Belegdatum stands in.</param>
/// <param name="Zahlungsdatum">Day the money was received or paid; missing while unpaid.</param>
/// <param name="InnergemeinschaftlicherErwerb">A purchase from another EU state with Erwerbsteuer (<see cref="Steuerschluessel.IsInnergemeinschaftlicherErwerb"/>).</param>
public sealed record Vorgangsdaten(KategorieKind Kind, DateOnly Belegdatum, DateOnly? Leistungsdatum, DateOnly? Zahlungsdatum, bool InnergemeinschaftlicherErwerb = false);

/// <summary>
/// Which period a transaction belongs to, separately for the Umsatzsteuer and for the
/// Einnahmen-Ausgaben-Rechnung. The legal references are given as far as known; points marked
/// „Steuerberater“ are to be confirmed by a tax adviser before they are relied on.
/// </summary>
public static class Periodenzuordnung
{
    /// <summary>
    /// „Kurze Zeit“ around the turn of the year for regelmäßig wiederkehrende Einnahmen und Ausgaben
    /// (§ 19 Abs. 1 Z 1 and Abs. 2 EStG): 15 days according to case law and the EStR.
    /// </summary>
    public const int KurzeZeitTage = 15;

    /// <summary>
    /// The day whose Voranmeldungszeitraum (<see cref="Voranmeldungszeitraum.Containing"/>) a position belongs to
    /// for the Umsatzsteuer, or null while it belongs to none yet (unpaid under Istbesteuerung).
    /// <list type="bullet">
    /// <item><b>Istbesteuerung, Einnahme</b>: the day of payment (§ 19 Abs. 2 Z 1 lit. b UStG: the tax arises at the end of
    /// the month in which the Entgelt was received). Electricity of December paid in January counts in January. This also
    /// applies to Einnahmen with Übergang der Steuerschuld, which the PV-Firma reports in the month of payment
    /// (Steuerberater: confirm for Kennzahl 021).</item>
    /// <item><b>Istbesteuerung, Ausgabe</b>: the later of payment and Belegdatum. § 12 Abs. 1 Z 1 lit. b UStG makes the payment a
    /// condition of the Vorsteuerabzug for Ist-taxed businesses with a turnover up to 2 million euro, and an invoice is
    /// needed in any case. Steuerberater: confirm that the exception for Versorgungsunternehmen (§ 17 Abs. 1 UStG,
    /// Vorsteuer by invoice) does not apply to the PV-Firma.</item>
    /// <item><b>Sollbesteuerung, Einnahme</b>: the Leistungsdatum (§ 19 Abs. 2 Z 1 lit. a UStG). When the invoice is issued only
    /// after the end of that month, the period moves by one month: to the Belegdatum, but no later than the last day of
    /// the following month. Anzahlungen (Mindest-Istbesteuerung) are not modelled here.</item>
    /// <item><b>Sollbesteuerung, Ausgabe</b>: the later of Leistungsdatum and Belegdatum (§ 12 Abs. 1 Z 1 lit. a UStG: service
    /// rendered and invoice at hand). The day the invoice arrives is not recorded; the Belegdatum stands in for it.</item>
    /// <item><b>Innergemeinschaftlicher Erwerb</b>, whatever the Versteuerungsart: the Erwerbsteuer arises with the invoice, at
    /// the latest on the 15th of the month after the acquisition (Art. 19 Abs. 2 Z 1 Binnenmarktregelung), and its Vorsteuer at
    /// the same time (Art. 12 Abs. 1 Z 3 BMR); the payment does not matter. The day of the acquisition is the Leistungsdatum
    /// (the Belegdatum when there is none). Simplification: an invoice dated before the acquisition counts on its own day.</item>
    /// </list>
    /// A Storno or a change of the Entgelt counts in the period in which it happens (§ 16 UStG); it brings its own dates.
    /// </summary>
    public static DateOnly? UmsatzsteuerStichtag(Versteuerungsart versteuerungsart, Vorgangsdaten daten) =>
        UmsatzsteuerTag(versteuerungsart, daten)?.Tag;

    /// <summary>
    /// The same day as <see cref="UmsatzsteuerStichtag"/>, together with which of the dates it is (<see cref="MassgeblicherTag.Nach"/>):
    /// the one rule says both. A day that is none of the dates – the 15th of the month after an innergemeinschaftlicher Erwerb, the
    /// end of the month after a service invoiced late under Sollbesteuerung – is a <see cref="Massgeblich.Frist"/>. Where two
    /// dates fall on the same day, the one the rule names first decides: the payment under Istbesteuerung, the service under
    /// Sollbesteuerung. Null while it belongs to no period yet.
    /// </summary>
    public static MassgeblicherTag? UmsatzsteuerTag(Versteuerungsart versteuerungsart, Vorgangsdaten daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        var leistung = daten.Leistungsdatum ?? daten.Belegdatum;
        var leistungNach = daten.Leistungsdatum is null ? Massgeblich.Belegdatum : Massgeblich.Leistungsdatum;
        if (daten.InnergemeinschaftlicherErwerb)
        {
            var spaetestens = new DateOnly(leistung.Year, leistung.Month, 15).AddMonths(1);
            return daten.Belegdatum < spaetestens ? new(daten.Belegdatum, Massgeblich.Belegdatum) : new(spaetestens, Massgeblich.Frist);
        }

        return (versteuerungsart, daten.Kind) switch
        {
            (Versteuerungsart.Istbesteuerung, KategorieKind.Einnahme) => daten.Zahlungsdatum is { } paid ? new(paid, Massgeblich.Zahlungsdatum) : null,
            (Versteuerungsart.Istbesteuerung, KategorieKind.Ausgabe) => daten.Zahlungsdatum is { } paid
                ? (paid >= daten.Belegdatum ? new(paid, Massgeblich.Zahlungsdatum) : new(daten.Belegdatum, Massgeblich.Belegdatum))
                : null,
            (Versteuerungsart.Sollbesteuerung, KategorieKind.Einnahme) => SollEinnahme(leistung, leistungNach, daten.Belegdatum),
            (Versteuerungsart.Sollbesteuerung, KategorieKind.Ausgabe) => leistung >= daten.Belegdatum ? new(leistung, leistungNach) : new(daten.Belegdatum, Massgeblich.Belegdatum),
            _ => throw new ArgumentOutOfRangeException(nameof(versteuerungsart)),
        };
    }

    /// <summary>
    /// The year a Buchung belongs to in the Einnahmen-Ausgaben-Rechnung, or null while unpaid. Zufluss-Abfluss-Prinzip
    /// (§ 19 EStG): the year of payment, as the family has always counted. A person may consciously assign a single
    /// Buchung to the neighbouring year (<paramref name="zugeordnetesJahr"/>, see <see cref="JahreswechselJahr"/>); the
    /// assignment counts only while the dates still allow it, otherwise the year of payment does.
    /// </summary>
    public static int? EinnahmenAusgabenJahr(DateOnly? zahlungsdatum, int? zugeordnetesJahr, DateOnly? leistungsdatum)
    {
        if (zahlungsdatum is not { } paid)
        {
            return null;
        }

        return zugeordnetesJahr is { } jahr && JahreswechselJahr(paid, leistungsdatum) == jahr ? jahr : paid.Year;
    }

    /// <summary>
    /// The neighbouring year a payment may be assigned to in the Einnahmen-Ausgaben-Rechnung by its dates, or null.
    /// § 19 Abs. 1 Z 1 and Abs. 2 EStG: regelmäßig wiederkehrende Einnahmen and Ausgaben paid within
    /// <see cref="KurzeZeitTage"/> days before or after the turn of the year they economically belong to count in that
    /// year. The year they belong to is the year of the Leistungsdatum: paid 1 to 15 January for the year before, or
    /// 17 to 31 December for the year after. Whether the payment is regelmäßig wiederkehrend (its Kategorie is marked so) is
    /// for the caller to check; the application never applies the rule by itself, a person assigns each Buchung.
    /// Steuerberater: the case law also requires the due date to fall within the short time; whoever assigns vouches for that.
    /// </summary>
    public static int? JahreswechselJahr(DateOnly? zahlungsdatum, DateOnly? leistungsdatum)
    {
        if (zahlungsdatum is not { } paid || leistungsdatum is not { } leistung)
        {
            return null;
        }

        // Paid shortly after the year it belongs to: 1 to 15 January.
        var paidShortlyAfter = leistung.Year == paid.Year - 1 && paid.DayOfYear <= KurzeZeitTage;

        // Paid shortly before the year it belongs to: 17 to 31 December, at most 15 days before 1 January.
        var paidShortlyBefore = leistung.Year == paid.Year + 1
            && new DateOnly(leistung.Year, 1, 1).DayNumber - paid.DayNumber <= KurzeZeitTage;

        return paidShortlyAfter || paidShortlyBefore ? leistung.Year : null;
    }

    /// <summary>
    /// The neighbouring year a Buchung may be assigned to in the Einnahmen-Ausgaben-Rechnung, or null: its dates allow it
    /// (<see cref="JahreswechselJahr"/>) and every Kategorie of it is regelmäßig wiederkehrend. A Buchung assigned already
    /// (<paramref name="zugeordnetesJahr"/>) stays a candidate also when its Kategorie is no longer marked, so that the
    /// assignment can be taken back. A Storno counts in the year of its own payment and is never one.
    /// </summary>
    public static int? JahreswechselZiel(DateOnly? zahlungsdatum, DateOnly? leistungsdatum, bool storno, bool alleWiederkehrend, int? zugeordnetesJahr) =>
        storno || (zugeordnetesJahr is null && !alleWiederkehrend) ? null : JahreswechselJahr(zahlungsdatum, leistungsdatum);

    private static MassgeblicherTag SollEinnahme(DateOnly leistung, Massgeblich leistungNach, DateOnly beleg)
    {
        var endOfLeistungMonth = EndOfMonth(leistung);
        if (beleg <= endOfLeistungMonth)
        {
            return new(leistung, leistungNach);
        }

        var endOfNextMonth = EndOfMonth(endOfLeistungMonth.AddDays(1));
        return beleg <= endOfNextMonth ? new(beleg, Massgeblich.Belegdatum) : new(endOfNextMonth, Massgeblich.Frist);
    }

    private static DateOnly EndOfMonth(DateOnly date) =>
        new(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));
}

/// <summary>Which day decides where a Buchung counts.</summary>
public enum Massgeblich
{
    /// <summary>The day the money was received or paid.</summary>
    Zahlungsdatum,

    /// <summary>The date of the invoice or credit note.</summary>
    Belegdatum,

    /// <summary>The day, or last day of the period, the service was rendered.</summary>
    Leistungsdatum,

    /// <summary>
    /// A latest day the law sets, which is none of the dates: the 15th of the month after an innergemeinschaftlicher Erwerb,
    /// the end of the month after a service invoiced late under Sollbesteuerung.
    /// </summary>
    Frist,

    /// <summary>A person assigned the Buchung to the neighbouring year (15 days around the turn of the year, § 19 EStG).</summary>
    Zuordnung,
}

/// <summary>The day that decides the period of a Buchung for the Umsatzsteuer, and which of its dates that is.</summary>
public sealed record MassgeblicherTag(DateOnly Tag, Massgeblich Nach);
