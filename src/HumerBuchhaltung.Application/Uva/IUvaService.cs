using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Uva;

/// <summary>Where a period stands in time: not begun, running (today falls into it) or over.</summary>
public enum UvaLage
{
    Kommend,
    Laufend,
    Abgeschlossen,
}

/// <summary>Open (not reported), reported once, or reported and corrected with at least one Berichtigung.</summary>
public enum UvaZeitraumStatus
{
    Offen,
    Gemeldet,
    Berichtigt,
}

/// <summary>Kennzahl 095 said without a sign: Zahllast or Guthaben and the amount.</summary>
public sealed record UvaErgebnisView(UvaErgebnisArt Art, decimal Betrag)
{
    public static UvaErgebnisView From(UvaErgebnis ergebnis)
    {
        ArgumentNullException.ThrowIfNull(ergebnis);
        return new UvaErgebnisView(ergebnis.Art, ergebnis.Amount);
    }
}

/// <summary>One figure of a report as stored: Kennzahl, amount and, where the form has the column, the tax.</summary>
public sealed record UvaGemeldeterWert(string Kennzahl, decimal Betrag, decimal? Steuer);

/// <summary>
/// One report of a period: the first one or a Berichtigung, the day it was filed as the person
/// said, who marked it and when, the result and the figures exactly as reported.
/// </summary>
public sealed record UvaMeldungView(
    Guid Id,
    bool Berichtigung,
    DateOnly GemeldetAm,
    DateTimeOffset ErfasstAm,
    string ErfasstVon,
    UvaErgebnisView Ergebnis,
    string? Regelwerk,
    IReadOnlyList<UvaGemeldeterWert> Kennzahlen);

/// <summary>
/// A Voranmeldungszeitraum of the open Mandant. <see cref="Kennung"/> („2026-Q3“, „2026-07“) names it
/// in addresses. <see cref="Ergebnis"/> is what today's data give (null for a year without rule set);
/// for a reported period <see cref="Gemeldet"/> is what counts now (the last report of the chain) and
/// <see cref="Abweichung"/> says whether the books now differ from it – no error: Buchungen stay changeable until the year
/// is closed, and a Berichtigung or the annual declaration settles the difference. <see cref="FaelligAm"/> is the due date
/// moved past weekends and holidays; <see cref="MeldbarAb"/> the first day it can be marked as reported (the day after it ended).
/// <see cref="VorDerAnwendung"/>: a period of a past year before the books of the application begin
/// (<see cref="Buchhaltung.BuchungPerioden.VorDerAnwendung"/>); its UVA was filed outside, it is never due here.
/// <see cref="Differenz"/>: for a reported period, Kennzahl 095 by the books minus as reported (signed: positive is more to
/// pay or less credit); null while not reported or without rule set.
/// </summary>
public sealed record UvaZeitraumView(
    string Kennung,
    UvaZeitraum Art,
    int Nummer,
    string Bezeichnung,
    DateOnly Von,
    DateOnly Bis,
    DateOnly FaelligAm,
    UvaLage Lage,
    UvaZeitraumStatus Status,
    UvaMeldungView? Gemeldet,
    UvaErgebnisView? Ergebnis,
    bool Abweichung,
    DateOnly MeldbarAb,
    bool VorDerAnwendung = false)
{
    public decimal? Differenz { get; init; }
}

/// <summary>
/// One Kennzahl as reported (the snapshot of the latest report), as the books give it now (<see cref="LautBuechern"/>,
/// calculated by the rule set) and the difference (by the books minus reported); the same for the tax column where the form
/// has one. A Kennzahl the report or today's form does not have counts as zero there.
/// </summary>
public sealed record UvaVergleichKennzahl(
    string Nummer,
    string Label,
    decimal Gemeldet,
    decimal LautBuechern,
    decimal Differenz,
    decimal? GemeldetSteuer,
    decimal? LautBuechernSteuer,
    decimal? SteuerDifferenz);

/// <summary>Kennzahl 095 as reported, by the books and the difference, each signed (positive Zahllast, negative Guthaben) and said in words.</summary>
public sealed record UvaVergleichErgebnis(decimal Gemeldet, decimal LautBuechern, decimal Differenz, UvaErgebnisView GemeldetView, UvaErgebnisView LautBuechernView);

/// <summary>
/// Reported against the books for a period or a year (<see cref="UvaJahr.Vergleich"/>: the reported periods added up):
/// every Kennzahl in the order of the form, and Kennzahl 095. <see cref="HatUnterschied"/>: some figure differs. No error –
/// a Berichtigung (a report of its own that names the one it corrects) or the annual declaration settles it.
/// </summary>
public sealed record UvaVergleichView(IReadOnlyList<UvaVergleichKennzahl> Kennzahlen, UvaVergleichErgebnis Ergebnis, bool HatUnterschied);

/// <summary>Why a Buchung differs from the report of the period (<see cref="UvaBuchungAbweichung"/>).</summary>
public enum UvaAbweichungsgrund
{
    /// <summary>Counts in the period but was part of no report of it: entered (or moved in) after the report.</summary>
    NichtGemeldet,

    /// <summary>Was part of the report and was changed since (what the UVA reads of it differs).</summary>
    Geaendert,

    /// <summary>Was part of the report and counts in another period now (<see cref="UvaBuchungAbweichung.JetztIn"/>).</summary>
    Verschoben,
}

/// <summary>
/// A Buchung that makes the books differ from the report of a period, so a person sees what happened since. A Buchung
/// deleted since is not listed (the change log keeps it); its share shows in the difference of the figures.
/// </summary>
public sealed record UvaBuchungAbweichung(Guid BuchungId, string Belegnummer, string PartnerName, DateOnly Datum, UvaAbweichungsgrund Grund, string? JetztIn);

/// <summary>
/// The periods of a year in order. <see cref="Heute"/> is today in Austria, which decides <see cref="UvaLage"/>.
/// <see cref="Vergleich"/>: the reported periods of the year added up, as reported against the books now (null while none is
/// reported or the year has no rule set); <see cref="NichtGemeldet"/> names the periods of the year (by
/// <see cref="UvaZeitraumView.Kennung"/>) that have no report and are not before the books of the application, so that a
/// year total is never mistaken for complete.
/// </summary>
public sealed record UvaJahr(int Jahr, DateOnly Heute, bool Regelwerk, IReadOnlyList<UvaZeitraumView> Zeitraeume)
{
    public UvaVergleichView? Vergleich { get; init; }

    public IReadOnlyList<string> NichtGemeldet { get; init; } = [];
}

/// <summary>A period that has begun and is not reported, with the day its UVA is due.</summary>
public sealed record UvaOffenerZeitraum(string Kennung, string Bezeichnung, DateOnly Von, DateOnly Bis, DateOnly FaelligAm);

/// <summary>
/// Where the UVA of the Mandant stands today. <see cref="Offen"/>: the periods of the current year that
/// have begun and are not reported, the earliest due first (the running one among them); those of the
/// previous year as well, but only from the first period these books cover (a report, or a Buchung that
/// counts in it); the periods before were filed outside the application. <see cref="Laufend"/>: the period today falls into, with the result of today's data (null
/// result for a year without rule set); null when the Mandant has no UVA today. Both empty for a
/// Mandant without UVA (no Steuerprofil, or Kleinunternehmer).
/// </summary>
public sealed record UvaStand(DateOnly Heute, IReadOnlyList<UvaOffenerZeitraum> Offen, UvaZeitraumView? Laufend);

/// <summary>
/// One item behind a figure: a position of a Buchung with what it adds to that figure.
/// <see cref="Datum"/> is the Stichtag of the Buchung (the Belegdatum while unpaid), its own date also when its Vorsteuer
/// is caught up here; <see cref="NachgeholtAus"/> then names the reported period it belongs to by that date.
/// </summary>
public sealed record UvaPostenView(Guid BuchungId, int PositionNr, DateOnly Datum, string Belegnummer, string PartnerName, string Bezeichnung, decimal Betrag, string? NachgeholtAus = null);

/// <summary>
/// One Kennzahl of the form with its figure, the tax beside it where the form has that column,
/// and the items each of the two consists of. <see cref="RechnerischBetrag"/> and <see cref="RechnerischSteuer"/>: a
/// Bemessungsgrundlage negative in the period, reported as zero; the items add up to these.
/// </summary>
public sealed record UvaKennzahlView(
    string Nummer,
    UvaKennzahlRole Rolle,
    string Label,
    string Erklaerung,
    decimal Betrag,
    decimal? Steuer,
    IReadOnlyList<UvaPostenView> Posten,
    IReadOnlyList<UvaPostenView> SteuerPosten,
    decimal? RechnerischBetrag = null,
    decimal? RechnerischSteuer = null);

/// <summary>
/// A Kennzahl whose figure from today's data differs from the one reported, with the difference
/// (calculated by the rule set) and the items of Buchungen that are part of no report of the period.
/// </summary>
public sealed record UvaAbweichungView(
    string Nummer,
    string Label,
    decimal Gemeldet,
    decimal Heute,
    decimal Differenz,
    decimal? GemeldetSteuer,
    decimal? HeuteSteuer,
    decimal? SteuerDifferenz,
    IReadOnlyList<UvaPostenView> Posten);

/// <summary>
/// What should be done before reporting, or what is missing from a report: Vorschläge dated in the
/// period (Eingang), Belege received in the period and waiting for the Belegprüfung, Buchungen that
/// count but have no Beleg, and Buchungen dated in the period that do not count because they are
/// unpaid (Istbesteuerung). Amounts of the items are gross as on the Beleg, Ausgaben negative.
/// </summary>
public sealed record UvaNochOffen(
    int Vorschlaege,
    int BelegeZuPruefen,
    IReadOnlyList<UvaPostenView> OhneBeleg,
    IReadOnlyList<UvaPostenView> Unbezahlt);

/// <summary>
/// The UVA of one period. <see cref="Kennzahlen"/> and <see cref="Ergebnis"/> come from today's data:
/// what to type into FinanzOnline while the period is open. For a reported period
/// <see cref="Meldungen"/> holds the chain of reports (first report, then Berichtigungen),
/// <see cref="Gemeldet"/> the figures that count now with the items of the reported Buchungen, and
/// <see cref="Abweichungen"/> where today's data differ; <see cref="Nachtraege"/> are Buchungen of the
/// period that are part of no report yet. <see cref="Vergleich"/> is the same as three columns for every Kennzahl and 095 –
/// gemeldet, laut Büchern, Differenz – and <see cref="Abweichende"/> the Buchungen behind a difference (null and empty
/// while the period is not reported). <see cref="Vorlaeufig"/> says calmly what of the rule set of the year is still
/// provisional for the UVA (the form of the year not published yet); empty when nothing is. <see cref="Hinweise"/> says
/// where a negative figure is reported differently or needs to be clarified (<see cref="UvaHinweise"/>).
/// </summary>
public sealed record UvaAuswertungView(
    UvaZeitraumView Zeitraum,
    Versteuerungsart Versteuerungsart,
    string? Regelwerk,
    IReadOnlyList<UvaKennzahlView> Kennzahlen,
    UvaErgebnisView? Ergebnis,
    IReadOnlyList<UvaMeldungView> Meldungen,
    IReadOnlyList<UvaKennzahlView> Gemeldet,
    IReadOnlyList<UvaAbweichungView> Abweichungen,
    IReadOnlyList<UvaPostenView> Nachtraege,
    UvaNochOffen NochOffen,
    IReadOnlyList<string>? Vorlaeufig = null,
    IReadOnlyList<string>? Hinweise = null)
{
    public UvaVergleichView? Vergleich { get; init; }

    public IReadOnlyList<UvaBuchungAbweichung> Abweichende { get; init; } = [];
}

/// <summary>
/// Marking a period as reported. <see cref="GemeldetAm"/> is the day it was filed in FinanzOnline, at the earliest the day
/// after the period ended. <see cref="TrotzOffenerVorschlaege"/> confirms reporting although Vorschläge that would fall into
/// the period still wait in the Eingang (they are then missing from the report and need a Berichtigung).
/// </summary>
public sealed record UvaMeldenEingabe(DateOnly? GemeldetAm, bool TrotzOffenerVorschlaege = false);

/// <summary>Marking a Berichtigung as reported; <see cref="GemeldetAm"/> is the day it was filed.</summary>
public sealed record UvaBerichtigungEingabe(DateOnly? GemeldetAm);

public enum UvaFailure
{
    /// <summary>The open Mandant has no such period.</summary>
    NotFound,

    /// <summary>See <see cref="UvaResult.Errors"/>.</summary>
    Invalid,

    /// <summary>The year of the period has no rule set, so nothing can be calculated.</summary>
    KeinRegelwerk,

    /// <summary>The period has not begun.</summary>
    NotBegun,

    /// <summary>The period has not ended yet; it can be marked as reported from the day after its end.</summary>
    Running,

    /// <summary>The period is reported already.</summary>
    AlreadyReported,

    /// <summary>A Berichtigung for a period that is not reported.</summary>
    NotReported,

    /// <summary>A Berichtigung although today's data give exactly what was reported.</summary>
    NothingToCorrect,

    /// <summary>Someone reported or corrected the period at the same moment.</summary>
    Concurrent,

    /// <summary>Vorschläge that would fall into the period wait in the Eingang (<see cref="UvaResult.OffeneVorschlaege"/>), and reporting anyway was not confirmed.</summary>
    OffeneVorschlaege,
}

/// <summary>Why the day of filing was refused.</summary>
public enum UvaEingabeFehler
{
    Fehlt,
    InDerZukunft,
    VorZeitraumende,
    VorLetzterMeldung,
}

public sealed record UvaFieldError(string Field, UvaEingabeFehler Fehler, DateOnly? Grenze = null);

/// <param name="OffeneVorschlaege">With <see cref="UvaFailure.OffeneVorschlaege"/>: how many wait.</param>
public sealed record UvaResult(UvaAuswertungView? Value, UvaFailure? Failure, IReadOnlyList<UvaFieldError> Errors, int? OffeneVorschlaege = null)
{
    public static UvaResult Ok(UvaAuswertungView value) => new(value, null, []);

    public static UvaResult Failed(UvaFailure failure) => new(null, failure, []);

    public static UvaResult Invalid(params UvaFieldError[] errors) => new(null, UvaFailure.Invalid, errors);
}

/// <summary>
/// The Umsatzsteuervoranmeldung of the Mandant open in the current request: its periods, the
/// figures of one period calculated by the rule set, reporting it and correcting a report. Nothing
/// is sent to FinanzOnline from here; the figures are typed there and the result marked here.
/// </summary>
public interface IUvaService
{
    /// <summary>The periods of the year; null for a year outside 2000 to 2100.</summary>
    Task<UvaJahr?> ListAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>
    /// What is due and the result of the running period, for the start page. Cheaper than
    /// <see cref="ListAsync"/>: only the running period is calculated, without the items behind its figures.
    /// </summary>
    Task<UvaStand> StandAsync(CancellationToken cancellationToken);

    /// <summary>The UVA of one period (<see cref="Voranmeldungszeitraum.Kennung"/>); null for a period the Mandant does not have.</summary>
    Task<UvaAuswertungView?> GetAsync(string kennung, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the figures as reported (the snapshot, never changed afterwards) and marks every Buchung of the period Gemeldet
    /// with what the report read of it, together.
    /// Refused before the day after the period ended (<see cref="Voranmeldungszeitraum.MeldbarAb"/>), a second time, and while
    /// Vorschläge for the period wait in the Eingang unless confirmed (<see cref="UvaMeldenEingabe.TrotzOffenerVorschlaege"/>).
    /// </summary>
    Task<UvaResult> MeldenAsync(string kennung, UvaMeldenEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a Berichtigung of a reported period whose books differ from what was reported: a report of its own that names
    /// the one it corrects, which stays as it is. Every Buchung of the period is marked Gemeldet with it, together.
    /// </summary>
    Task<UvaResult> BerichtigenAsync(string kennung, UvaBerichtigungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Enters a Buchung for the reported period from the UVA page (<see cref="IBuchungService.CreateNachtragAsync"/>): an
    /// ordinary Buchung that must fall into that period. Null when the Mandant has no such period; refused while the period
    /// is not reported. Kept for the older screens; entering it in the Buchungsliste does the same.
    /// </summary>
    Task<BuchungResult?> NachtragAsync(string kennung, BuchungEingabe eingabe, CancellationToken cancellationToken);
}
