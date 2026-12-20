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
/// <see cref="Gesperrt"/> means exactly „cannot be changed here“ and <see cref="Sperrgrund"/> says why and what works
/// instead: a year it counts in is closed (<see cref="AbgeschlossenIn"/>) or it is festgeschrieben, it is a Storno, it
/// belongs to an issued invoice (<see cref="Rechnung"/>) or to a yearly transfer (<see cref="Jahresuebernahme"/>). Being
/// reported locks nothing: <see cref="Uva"/> says where it counts in the UVA and how that relates to the report.
/// <see cref="GemeldetIn"/> names the reported period it counts in (information, not a lock).
/// <see cref="NachgeholtIn"/> names the period an Ausgabe's Vorsteuer was caught up in under the earlier rules because its own
/// period (<see cref="NachgeholtAus"/>) was reported already; the Stichtag stays its own date. <see cref="EaJahr"/> is the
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

    /// <summary>Why <see cref="Gesperrt"/> is true, as a sentence that says what works instead; null while it can be changed.</summary>
    public string? Sperrgrund { get; init; }

    /// <summary>The closed year that keeps the Buchung as it is (S1-14); null while every year it counts in is open.</summary>
    public int? AbgeschlossenIn { get; init; }

    /// <summary>Where the Buchung counts in the UVA and how that relates to what was reported; null for a Vorschlag.</summary>
    public BuchungUva? Uva { get; init; }

    /// <summary>
    /// Where the Buchung counts – UVA period and year of the Einnahmen-Ausgaben-Rechnung –, which day decided it, whether the
    /// 15-day rule around the turn of the year applies, and the sentence that says so (docs/WELCHER-TAG-ZAEHLT.md); null for a
    /// Vorschlag, which counts nowhere until confirmed.
    /// </summary>
    public Zaehlauskunft? Zaehlt { get; init; }
}

/// <summary>
/// The confirmed Buchungen of a year (paid in it or belonging to it) that a person may assign to the neighbouring year of the
/// Einnahmen-Ausgaben-Rechnung and has not decided about yet (<see cref="Zaehlauskunft.Jahreswechsel"/> is
/// <see cref="JahreswechselEntscheidung.Offen"/>), in the order of payment.
/// </summary>
public sealed record JahreswechselOffen(int Jahr, IReadOnlyList<BuchungView> Buchungen);

/// <summary>
/// A Buchung in the UVA, for the screens to say it in words. <see cref="Zeitraum"/> and <see cref="Bezeichnung"/>: the period
/// it counts in now (null while it counts nowhere yet: unpaid under Istbesteuerung, or no UVA), <see cref="Jahr"/> the UVA
/// year. <see cref="Gemeldet"/>: that period is reported (<see cref="GemeldetAm"/> the day of its latest report).
/// <see cref="EnthaltenIn"/> (<see cref="EnthaltenInBezeichnung"/>): the period of the report the Buchung was last part of,
/// when it was; another one than <see cref="Zeitraum"/> means it moved since. <see cref="WeichtAb"/>: the Buchung differs from what that report read of it
/// (changed after it, moved out of it, or entered into a reported period after its report) – the UVA page shows the
/// difference; no error, a Berichtigung or the annual declaration settles it. <see cref="OhneKennzahl"/>: it feeds no
/// Kennzahl, so no report contains it.
/// </summary>
public sealed record BuchungUva(
    string? Zeitraum,
    string? Bezeichnung,
    int? Jahr,
    bool Gemeldet,
    DateOnly? GemeldetAm,
    string? EnthaltenIn,
    string? EnthaltenInBezeichnung,
    bool WeichtAb,
    bool OhneKennzahl);

/// <summary>A Meldezeitraum with a UVA report. Information: Buchungen in it stay changeable until the year is closed.</summary>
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
/// (<see cref="Gemeldet"/>: information – the Buchung counts there and shows as a difference to the report), the period an
/// Ausgabe caught up under the earlier rules keeps counting in (<see cref="NachgeholtIn"/>); <see cref="NurNachtrag"/> is
/// always false now (nothing is a Nachtrag any more) and kept so the shape stays; a possible assignment to another year
/// (<see cref="Jahreswechsel"/>); positions that probably belong into the Anlagenverzeichnis (<see cref="Gwg"/>);
/// <see cref="ErwerbAus"/> the country code of a supplier in another EU state when no position is booked as
/// innergemeinschaftlicher Erwerb yet; <see cref="ErwerbGemischt"/> an Erwerb shares the Buchung with a position whose key
/// feeds other Kennzahlen, which saving refuses. <see cref="OhneVorsteuerabzug"/>: by these dates the Mandant deducts no
/// Vorsteuer (Kleinunternehmer or no Unternehmer on the day of payment, before payment the Leistungsdatum, else the
/// Belegdatum), so an Ausgabe counts with its Umsatzsteuer – the rule the Einnahmen-Ausgaben-Rechnung and the UVA follow.
/// <see cref="Zaehlt"/>: where the Buchung would count by the dates typed so far, which day decides and the sentence that says
/// so, as <see cref="BuchungView.Zaehlt"/> says it once saved.
/// </summary>
public sealed record BuchungEinordnung(
    EinordnungGemeldet? Gemeldet,
    string? NachgeholtIn,
    bool NurNachtrag,
    EinordnungJahreswechsel? Jahreswechsel,
    IReadOnlyList<EinordnungGwg> Gwg,
    string? ErwerbAus = null,
    bool ErwerbGemischt = false,
    bool OhneVorsteuerabzug = false,
    Zaehlauskunft? Zaehlt = null)
{
    public static BuchungEinordnung Leer { get; } = new(null, null, false, null, []);
}

/// <summary>
/// Reads and writes the Buchungen of the Mandant that is open in the current request. Every
/// Buchung entered here is confirmed by the signed-in person at once (status Geprueft). A Buchung is
/// changed and deleted until its year is closed, also once reported (docs/AENDERN-STATT-STORNO.md);
/// the report keeps its own figures and the UVA shows the difference.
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
    /// It counts in the period its dates say, a reported one included (there it shows as a difference to the report);
    /// refused only for a closed year.
    /// </summary>
    Task<BuchungResult> CreateAsync(BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Enters a Buchung for the reported <paramref name="zeitraum"/> from the UVA page: an ordinary Buchung that must fall
    /// into exactly that period (refused otherwise). Kept for the older way of entering it; <see cref="CreateAsync"/> does the same.
    /// </summary>
    Task<BuchungResult> CreateNachtragAsync(BuchungEingabe eingabe, Voranmeldungszeitraum zeitraum, CancellationToken cancellationToken);

    /// <summary>
    /// While the Buchung is confirmed (Geprueft or Gemeldet), no Storno, and no year it counts in before or after is closed;
    /// refused when <see cref="BuchungEingabe.Version"/> is not the stored one. A reported one stays Gemeldet.
    /// </summary>
    Task<BuchungResult> UpdateAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Only for a Buchung its closed year keeps (festgeschrieben or counting in a closed year): the Storno is dated in an open
    /// year. While its year is open the Buchung is changed or deleted instead (<see cref="BuchungFailure.Aenderbar"/>).
    /// </summary>
    Task<BuchungResult> StornoAsync(Guid id, StornoEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a Buchung, also a reported one, while no year it counts in is closed. Its Belege wait for a Buchung again, its
    /// bank lines are ungeklärt again. Refused when a Storno or a Wirtschaftsgut refers to it.
    /// </summary>
    Task<BuchungResult> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns a Buchung to the neighbouring year in the Einnahmen-Ausgaben-Rechnung, or back to the year of payment. Only
    /// when every Kategorie is regelmäßig wiederkehrend and its dates allow it (the UVA does not read it), never into or
    /// out of a closed year. Recorded in the change log like every change.
    /// </summary>
    Task<BuchungResult> ZuordnenEaJahrAsync(Guid id, EaJahrEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// The Buchungen paid in <paramref name="jahr"/> or belonging to it that a person may assign to the neighbouring year and
    /// has not decided about (<see cref="JahreswechselOffen"/>); null for a year outside 2000 to 2100. Assigns nothing.
    /// </summary>
    Task<JahreswechselOffen?> JahreswechselOffenAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>The hints for a Buchung being typed; nothing is saved. Incomplete input gives no hints.</summary>
    Task<BuchungEinordnung> EinordnenAsync(EinordnungFrage frage, CancellationToken cancellationToken);
}
