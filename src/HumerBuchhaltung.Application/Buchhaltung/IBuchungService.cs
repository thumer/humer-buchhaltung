using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>One line of a Buchung as the screens show it: the stored amounts and the name of its Kategorie.</summary>
public sealed record BuchungPositionView(
    int Nr,
    string? Bezeichnung,
    Guid KategorieId,
    string KategorieName,
    string Steuerschluessel,
    decimal Netto,
    decimal Umsatzsteuer,
    decimal Brutto,
    decimal? PrivatanteilProzent);

/// <summary>
/// A line of a bank statement that belongs to a Buchung: assigned to it on the bank page, or the line a Vorschlag was made
/// from. <see cref="BankkontoLabel"/> names the account as the bank page does; <see cref="Betrag"/> is the part of the line
/// that belongs to this Buchung, with the sign of the account (a Sammelzahlung shows each Buchung its own part, a
/// Teilzahlung shows each line with its part). <see cref="Zuruecknehmbar"/>: the bank page offers „Zurücknehmen“ for the
/// line right now, by its own rule – in lists as in the single read.
/// </summary>
public sealed record BuchungBankzeile(
    Guid Id,
    Guid BankkontoId,
    string BankkontoLabel,
    DateOnly Buchungsdatum,
    decimal Betrag,
    string Text,
    bool Zuruecknehmbar);

/// <summary>Another Buchung named where it matters (Storno and original, a duplicate), with the day that decides its period.</summary>
public sealed record BuchungVerweis(Guid Id, string Belegnummer, DateOnly Datum);

/// <summary>
/// A Buchung as the Buchungsliste and the form read it. <see cref="Stichtag"/> is the day that
/// decides period and year by the rule set; while it belongs to no period yet (unpaid under
/// Istbesteuerung) it is the Belegdatum and <see cref="StichtagVorlaeufig"/> says so.
/// <see cref="Gesperrt"/> is true when the Buchung is reported or festgeschrieben, or its period
/// was reported: then it is no longer changed, only cancelled. <see cref="Jahresuebernahme"/> names the
/// yearly transfer that created the Buchung; such a Buchung is changed or taken back only there.
/// <see cref="NachgeholtIn"/> names the open period an Ausgabe's Vorsteuer is caught up in because its own period
/// (<see cref="NachgeholtAus"/>) was reported already; the Stichtag stays its own date. <see cref="EaJahr"/> is the
/// neighbouring year a person assigned it to in the Einnahmen-Ausgaben-Rechnung. <see cref="PeriodenTag"/> is the day whose
/// period it counts in (the start of the catching-up period, else the Stichtag; null while it counts nowhere yet) and
/// <see cref="Zeitraum"/> that period („2026-Q4“): lists filter and sum periods by these, never by the Stichtag.
/// <see cref="Bankzeilen"/> are the lines of bank statements that belong to it, oldest first; empty when none does.
/// </summary>
public sealed record BuchungView(
    Guid Id,
    BuchungArt Art,
    BuchungStatus Status,
    Guid GeschaeftspartnerId,
    string PartnerName,
    string Belegnummer,
    DateOnly Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    Guid? TechnischeAnlageId,
    string? Begruendung,
    Herkunft Herkunft,
    DateOnly Stichtag,
    bool StichtagVorlaeufig,
    bool Gesperrt,
    string? GemeldetIn,
    IReadOnlyList<Guid> BelegIds,
    Guid? StornoVonId,
    BuchungVerweis? Original,
    BuchungVerweis? StorniertDurch,
    DateTimeOffset? ConfirmedAt,
    int Version,
    IReadOnlyList<BuchungPositionView> Positionen,
    BuchungJahresuebernahme? Jahresuebernahme = null,
    string? NachgeholtIn = null,
    string? NachgeholtAus = null,
    int? EaJahr = null,
    DateOnly? PeriodenTag = null,
    string? Zeitraum = null,
    BuchungRechnung? Rechnung = null)
{
    public IReadOnlyList<BuchungBankzeile> Bankzeilen { get; init; } = [];
}

/// <summary>A Meldezeitraum with a UVA report: nothing is booked into it or changed in it any more.</summary>
public sealed record GemeldeterZeitraum(string Bezeichnung, DateOnly Von, DateOnly Bis, DateOnly GemeldetAm);

/// <summary>The Buchungen of one year of the open Mandant, oldest first, and the periods of that year that are reported.</summary>
public sealed record BuchungenJahr(
    int Jahr,
    Versteuerungsart Versteuerungsart,
    IReadOnlyList<BuchungView> Buchungen,
    IReadOnlyList<GemeldeterZeitraum> GemeldeteZeitraeume);

/// <summary>
/// A Buchung as a person enters or changes it. <see cref="TrotzdemSpeichern"/> confirms that a
/// Buchung with the same partner and Belegnummer may exist already; <see cref="Version"/> is the
/// version the person read and is required for a change. <see cref="BelegIds"/> only applies when
/// entering: stored Belege that wait for the Belegprüfung and are laid to the new Buchung in the
/// same step (a change lays Belege one by one through the Belege).
/// </summary>
public sealed record BuchungEingabe(
    BuchungArt? Art,
    Guid? GeschaeftspartnerId,
    string? Belegnummer,
    DateOnly? Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg? Zahlungsweg,
    Guid? TechnischeAnlageId,
    string? Begruendung,
    IReadOnlyList<BuchungPositionData>? Positionen,
    Herkunft? Herkunft = null,
    bool TrotzdemSpeichern = false,
    int? Version = null,
    IReadOnlyList<Guid>? BelegIds = null)
{
    /// <summary>The most Belege a Buchung takes along when it is entered.</summary>
    public const int MaxBelege = 20;

    public BuchungData ToData() =>
        new(Art, GeschaeftspartnerId, Belegnummer, Belegdatum, Leistungsdatum, Zahlungsdatum, Zahlungsweg, TechnischeAnlageId, Begruendung, Positionen);
}

/// <summary>
/// Cancelling a Buchung. Without <see cref="Datum"/> the Storno is dated today; without
/// <see cref="Zahlungsdatum"/> it counts as paid today when the original was paid, otherwise as unpaid.
/// </summary>
public sealed record StornoEingabe(DateOnly? Datum, DateOnly? Zahlungsdatum, string? Begruendung);

/// <summary>
/// Assigning a Buchung to the neighbouring year in the Einnahmen-Ausgaben-Rechnung, or with <see cref="Jahr"/> null back to
/// the year of payment. <see cref="Version"/> is the version that was read.
/// </summary>
public sealed record EaJahrEingabe(int? Jahr, int? Version);

/// <summary>
/// One position as far as the hints need it: its Kategorie and net amount, and – to decide whether a reported period lets
/// it be caught up – its Steuerschlüssel, Umsatzsteuer and Privatanteil.
/// </summary>
public sealed record EinordnungPosition(Guid? KategorieId, decimal? Netto, string? Steuerschluessel = null, decimal? Umsatzsteuer = null, decimal? PrivatanteilProzent = null);

/// <summary>
/// The fields of a Buchung being typed, for the hints of <see cref="IBuchungService.EinordnenAsync"/>; every field may still
/// be missing. <see cref="ExceptBuchungId"/> names the Buchung being changed, so that its own choices are kept.
/// </summary>
public sealed record EinordnungFrage(
    BuchungArt? Art,
    DateOnly? Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    IReadOnlyList<EinordnungPosition>? Positionen,
    Guid? ExceptBuchungId = null,
    Guid? GeschaeftspartnerId = null);

/// <summary>The reported period a Buchung would fall into by its own dates, with the day it was reported.</summary>
public sealed record EinordnungGemeldet(string Bezeichnung, DateOnly GemeldetAm);

/// <summary>
/// A payment within 15 days of a turn of the year for a Leistung of the other year, all of its Kategorien regelmäßig
/// wiederkehrend: it counts in <see cref="Zahlungsjahr"/> unless a person assigns it to <see cref="Zieljahr"/>.
/// <see cref="Zugeordnet"/>: the Buchung being changed is assigned there already.
/// </summary>
public sealed record EinordnungJahreswechsel(int Zahlungsjahr, int Zieljahr, bool Zugeordnet);

/// <summary>A position above the limit for geringwertige Wirtschaftsgüter in a Kategorie whose line takes purchases.</summary>
public sealed record EinordnungGwg(int Index, string KategorieName, decimal Grenze);

/// <summary>
/// What the Buchung form says while typing, decided here and nowhere else: whether its period is reported
/// (<see cref="Gemeldet"/>), the period its Vorsteuer would be caught up in (<see cref="NachgeholtIn"/>, an Ausgabe), or
/// that it would be a Nachtrag (<see cref="NurNachtrag"/>); a possible assignment to another year
/// (<see cref="Jahreswechsel"/>); positions that probably belong into the Anlagenverzeichnis (<see cref="Gwg"/>);
/// <see cref="ErwerbAus"/> the country code of a supplier in another EU state when no position is booked as
/// innergemeinschaftlicher Erwerb yet; <see cref="ErwerbGemischt"/> an Erwerb shares the Buchung with a position whose key
/// feeds other Kennzahlen, which saving refuses. <see cref="OhneVorsteuerabzug"/>: by these dates the Mandant deducts no
/// Vorsteuer (Kleinunternehmer or no Unternehmer on the day of payment, before payment the Leistungsdatum, else the
/// Belegdatum), so an Ausgabe counts with its Umsatzsteuer – the rule the Einnahmen-Ausgaben-Rechnung and the UVA follow.
/// </summary>
public sealed record BuchungEinordnung(
    EinordnungGemeldet? Gemeldet,
    string? NachgeholtIn,
    bool NurNachtrag,
    EinordnungJahreswechsel? Jahreswechsel,
    IReadOnlyList<EinordnungGwg> Gwg,
    string? ErwerbAus = null,
    bool ErwerbGemischt = false,
    bool OhneVorsteuerabzug = false)
{
    public static BuchungEinordnung Leer { get; } = new(null, null, false, null, []);
}

/// <summary>
/// Reads and writes the Buchungen of the Mandant that is open in the current request. Every
/// Buchung entered here is confirmed by the signed-in person at once (status Geprueft); what
/// lies in a reported period stays as it is, a correction is a Storno.
/// </summary>
public interface IBuchungService
{
    /// <summary>The Buchungen whose Stichtag falls into <paramref name="jahr"/>; null for a year outside 2000 to 2100.</summary>
    Task<BuchungenJahr?> ListAsync(int jahr, CancellationToken cancellationToken);

    Task<BuchungView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Enters the Buchung and lays the Belege of <see cref="BuchungEingabe.BelegIds"/> to it in one
    /// transaction: either the Buchung is saved with all of them, or nothing is. A Beleg that is not in
    /// the open Mandant, discarded or laid to another Buchung refuses the whole input.
    /// An Ausgabe whose period is reported catches its Vorsteuer up in the next open period of the year
    /// (<see cref="BuchungPerioden.Einordnen"/>); an Einnahme there, or an Ausgabe of a year without one, is refused.
    /// </summary>
    Task<BuchungResult> CreateAsync(BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Enters a Buchung into the reported <paramref name="zeitraum"/> as a Nachtrag: a receipt that
    /// belongs there but was missing from the report. It is confirmed, but reported only with the
    /// Berichtigung of that period; until then it is the difference the UVA shows. Refused when the
    /// Buchung does not fall into that period or the period is not reported.
    /// </summary>
    Task<BuchungResult> CreateNachtragAsync(BuchungEingabe eingabe, Voranmeldungszeitraum zeitraum, CancellationToken cancellationToken);

    /// <summary>Only while the Buchung is Geprueft, no Storno and not in a reported period; refused when <see cref="BuchungEingabe.Version"/> is not the stored one.</summary>
    Task<BuchungResult> UpdateAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Allowed also for a reported Buchung: the Storno lands in its own, open period.</summary>
    Task<BuchungResult> StornoAsync(Guid id, StornoEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes a fresh entry back. Refused once locked, in a reported period, or when a Beleg, Storno or Wirtschaftsgut refers to it.</summary>
    Task<BuchungResult> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns a Buchung to the neighbouring year in the Einnahmen-Ausgaben-Rechnung, or back to the year of payment. Only
    /// when every Kategorie is regelmäßig wiederkehrend and its dates allow it; also once reported (the UVA does not read it),
    /// never once festgeschrieben. Recorded in the change log like every change.
    /// </summary>
    Task<BuchungResult> ZuordnenEaJahrAsync(Guid id, EaJahrEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>The hints for a Buchung being typed; nothing is saved. Incomplete input gives no hints.</summary>
    Task<BuchungEinordnung> EinordnenAsync(EinordnungFrage frage, CancellationToken cancellationToken);
}
