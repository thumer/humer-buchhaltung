using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

public enum BuchungFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="BuchungResult.Errors"/> and <see cref="BuchungResult.RuleErrors"/>.</summary>
    Invalid,

    /// <summary>
    /// A year the Buchung counts or would count in is closed, or it is festgeschrieben; see <see cref="BuchungResult.Sperre"/>.
    /// A reported period locks nothing (docs/AENDERN-STATT-STORNO.md).
    /// </summary>
    Locked,

    /// <summary>Someone else changed the Buchung since it was read.</summary>
    Stale,

    /// <summary>
    /// The same business case seems booked already (<see cref="Geschaeftsfall"/>, likely or sure); see
    /// <see cref="BuchungResult.Doppelte"/>, the first of them also in <see cref="BuchungResult.Dublette"/>.
    /// </summary>
    Duplicate,

    /// <summary>The Buchung is cancelled already.</summary>
    AlreadyCancelled,

    /// <summary>The step does not apply to this Buchung (a Storno is not changed or cancelled, a Vorschlag is not changed here).</summary>
    NotPossible,

    /// <summary>A Storno or a Wirtschaftsgut refers to the Buchung, so it cannot be taken back (its Belege only wait again).</summary>
    InUse,

    /// <summary>
    /// The Buchung carries a yearly transfer (see <see cref="BuchungResult.Jahresuebernahme"/>); it is changed or
    /// taken back only there, so that it never differs from what the transfer stored.
    /// </summary>
    AusJahresuebernahme,

    /// <summary>
    /// The Buchung is the Einnahme of an issued invoice (see <see cref="BuchungResult.Rechnung"/>); it is paid, and cancelled
    /// with a Stornorechnung, only on the invoice, so that it never differs from what the invoice says.
    /// </summary>
    AusRechnung,

    /// <summary>
    /// A Storno was asked for a Buchung whose year is open: it is changed or deleted instead, also once reported
    /// (docs/AENDERN-STATT-STORNO.md). A Storno is only for a Buchung its closed year keeps.
    /// </summary>
    Aenderbar,
}

/// <summary>The invoice a Buchung belongs to: an issued invoice or a Stornorechnung, by its number.</summary>
public sealed record BuchungRechnung(Guid Id, string? Nummer, bool Stornorechnung);

/// <summary>The functions that take a year over into the books as one Buchung of their own.</summary>
public enum JahresuebernahmeArt
{
    Fahrtenliste,
    Eigenverbrauch,
}

/// <summary>Where a Buchung comes from when a yearly transfer created it: the Fahrtenliste 2026, the Eigenverbrauch 2026.</summary>
public sealed record BuchungJahresuebernahme(JahresuebernahmeArt Art, int Jahr);

/// <summary>What „take the transfer back“ does now, by the state of its Buchung; the screens say it in words.</summary>
public enum UebernahmeRuecknahme
{
    /// <summary>
    /// The year of the Buchung is open (reported or not) and it is not cancelled: taking back deletes it and opens the year
    /// again; a reported one then shows as a difference to its report.
    /// </summary>
    Zuruecknehmen,

    /// <summary>
    /// The Buchung is cancelled by a Storno (from before docs/AENDERN-STATT-STORNO.md, or after its year was closed): the
    /// transfer lets go of it without deleting anything (Buchung, Storno and annex stay), and the year can be taken over anew.
    /// </summary>
    Freigeben,

    /// <summary>No longer given: a reported Buchung is taken back like any other while its year is open. Kept so that the values stay stable.</summary>
    Gemeldet,

    /// <summary>The Buchung is festgeschrieben, or a year it counts in is closed: it stays.</summary>
    Festgeschrieben,
}

/// <summary>The rule behind <see cref="UebernahmeRuecknahme"/>, one place for the Fahrtenliste and the Eigenverbrauch.</summary>
public static class Jahresuebernahme
{
    /// <summary>What taking back does for a transfer whose Buchung is <paramref name="buchung"/>; a missing Buchung counts as cancelled.</summary>
    public static UebernahmeRuecknahme Ruecknahme(BuchungView? buchung) => buchung switch
    {
        null or { StorniertDurch: not null } => UebernahmeRuecknahme.Freigeben,
        { Status: BuchungStatus.Festgeschrieben } or { AbgeschlossenIn: not null } => UebernahmeRuecknahme.Festgeschrieben,
        _ => UebernahmeRuecknahme.Zuruecknehmen,
    };

    /// <summary>
    /// The Belegnummer of a transfer Buchung: the plain one the first time, „(2)“, „(3)“ … once earlier Buchungen with it
    /// exist (a transfer released after a Storno), so that the new one passes the duplicate check and is told apart.
    /// </summary>
    public static string Belegnummer(string grundform, IReadOnlyCollection<string> vorhanden)
    {
        ArgumentNullException.ThrowIfNull(vorhanden);
        if (!vorhanden.Contains(grundform, StringComparer.OrdinalIgnoreCase))
        {
            return grundform;
        }

        var nummer = 2;
        while (vorhanden.Contains($"{grundform} ({nummer})", StringComparer.OrdinalIgnoreCase))
        {
            nummer++;
        }

        return $"{grundform} ({nummer})";
    }
}

/// <summary>A rule of the books an input breaks, beyond the shape of the fields.</summary>
public enum BuchungRule
{
    /// <summary>The Kategorie is for the other Art (an Einnahme with a Kategorie for Ausgaben).</summary>
    KategoriePasstNicht,

    /// <summary>
    /// The Kategorie is not entered in the books (<see cref="BuchungRuleError.Hinweis"/> says why): a position on it is kept for
    /// information only and may not feed a Kennzahl – its Steuerschlüssel has to be one without Vorsteuer.
    /// </summary>
    KategorieNichtAnsetzbar,

    /// <summary>The rule set of the year has no such Steuerschlüssel.</summary>
    SteuerschluesselUnbekannt,

    /// <summary>The Steuerschlüssel is for the other Art.</summary>
    SteuerschluesselPasstNicht,

    /// <summary>The Steuerschlüssel has no rate, but the position carries Umsatzsteuer.</summary>
    UmsatzsteuerOhneSatz,

    /// <summary>A Privatanteil applies to an Ausgabe only.</summary>
    PrivatanteilNurBeiAusgabe,

    /// <summary>The year the Buchung belongs to has no rule set.</summary>
    KeinRegelwerk,

    /// <summary>
    /// A Nachtrag names a reported period (<see cref="BuchungRuleError.Name"/>), but the Buchung does
    /// not belong to it: it falls into another period, the period is not reported, or it is unpaid.
    /// </summary>
    NachtragNichtImZeitraum,

    /// <summary>
    /// The Buchung cannot count in the year asked for (<see cref="BuchungRuleError.Jahr"/>): not every Kategorie is regelmäßig
    /// wiederkehrend, or it is not paid within 15 days of the turn of the year for a Leistung of that year.
    /// </summary>
    JahreswechselNichtMoeglich,

    /// <summary>The year (<see cref="BuchungRuleError.Jahr"/>) is closed (S1-14): nothing is assigned into or out of its Einnahmen-Ausgaben-Rechnung.</summary>
    JahrAbgeschlossen,

    /// <summary>
    /// The Steuerschlüssel is reserved for one line of the Einnahmen-Ausgaben-Rechnung (<see cref="BuchungRuleError.Hinweis"/>
    /// names it), and the Kategorie of the position does not feed that line in the year.
    /// </summary>
    SteuerschluesselNurFuerZeile,

    /// <summary>
    /// The Steuerschlüssel (<see cref="BuchungRuleError.Name"/>) is only for a Mandant whose Steuerprofil on the day of the
    /// service has the status in <see cref="BuchungRuleError.Hinweis"/> („KU“: Kleinunternehmer).
    /// </summary>
    SteuerschluesselNurFuerStatus,

    /// <summary>The Zahlungsweg „Entnahme“ is only for an Einnahme whose positions all feed the line of the Eigenverbrauch.</summary>
    EntnahmeNurEigenverbrauch,

    /// <summary>A Beleg to take along does not exist in the open Mandant.</summary>
    BelegUnbekannt,

    /// <summary>A Beleg to take along is discarded; it has to be taken back first.</summary>
    BelegVerworfen,

    /// <summary>A Beleg to take along proves another Buchung already.</summary>
    BelegSchonZugeordnet,

    /// <summary>A Beleg to take along is the PDF of a Lohnzettel; it is taken out there first.</summary>
    BelegBeimLohnzettel,

    /// <summary>Belege are taken along only when entering; a change lays them one by one.</summary>
    BelegeNurBeimErfassen,

    /// <summary>
    /// An innergemeinschaftlicher Erwerb (<see cref="BuchungRuleError.Name"/> its key) shares a Buchung with a position whose
    /// key feeds other Kennzahlen: the Erwerb counts by its invoice, domestic Vorsteuer by the payment, so the Buchung would
    /// count as a whole in the wrong period. Two Buchungen are needed.
    /// </summary>
    ErwerbGemischt,
}

/// <summary>
/// One broken rule at one field. <see cref="Name"/> is the name of the Kategorie or the code of the
/// Steuerschlüssel concerned, <see cref="Hinweis"/> the hint of a Kategorie that is not entered,
/// <see cref="Jahr"/> the year of the rule set, <see cref="Art"/> the Art of the Buchung something does not fit.
/// </summary>
public sealed record BuchungRuleError(string Field, BuchungRule Rule, string? Name = null, string? Hinweis = null, int? Jahr = null, BuchungArt? Art = null);

/// <summary>
/// Why a Buchung is locked: a year it counts or would count in is closed (<see cref="Jahr"/>, S1-14), or it is festgeschrieben
/// (<see cref="Status"/>). <see cref="Zeitraum"/> is no longer set: a reported period locks nothing; kept so the shape stays.
/// <see cref="Field"/> is the date that put it there.
/// </summary>
public sealed record BuchungSperre(string? Zeitraum, string? Field, BuchungStatus? Status, int? Jahr = null);

public sealed record BuchungResult(
    BuchungView? Value,
    BuchungFailure? Failure,
    IReadOnlyList<FieldError> Errors,
    IReadOnlyList<BuchungRuleError> RuleErrors,
    BuchungSperre? Sperre = null,
    BuchungVerweis? Dublette = null,
    BuchungJahresuebernahme? Jahresuebernahme = null,
    BuchungRechnung? Rechnung = null,
    IReadOnlyList<GeschaeftsfallTreffer>? Doppelte = null)
{
    public static BuchungResult Ok(BuchungView value) => new(value, null, [], []);

    public static BuchungResult Failed(BuchungFailure failure) => new(null, failure, [], []);

    public static BuchungResult Invalid(IReadOnlyList<FieldError> errors, IReadOnlyList<BuchungRuleError> ruleErrors) =>
        new(null, BuchungFailure.Invalid, errors, ruleErrors);

    public static BuchungResult Locked(BuchungSperre sperre) => new(null, BuchungFailure.Locked, [], [], Sperre: sperre);

    /// <summary>Refused as the same business case booked twice: the counterparts, best first; the first also as <see cref="Dublette"/>.</summary>
    public static BuchungResult Duplicate(IReadOnlyList<GeschaeftsfallTreffer> doppelte)
    {
        ArgumentNullException.ThrowIfNull(doppelte);
        var erste = doppelte[0].Buchung;
        return new(null, BuchungFailure.Duplicate, [], [], Dublette: new BuchungVerweis(erste.Id, erste.Belegnummer, erste.Stichtag), Doppelte: doppelte);
    }

    public static BuchungResult AusJahresuebernahme(BuchungJahresuebernahme herkunft) =>
        new(null, BuchungFailure.AusJahresuebernahme, [], [], Jahresuebernahme: herkunft);

    public static BuchungResult AusRechnung(BuchungRechnung rechnung) =>
        new(null, BuchungFailure.AusRechnung, [], [], Rechnung: rechnung);
}
