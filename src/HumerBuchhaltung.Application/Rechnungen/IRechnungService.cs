using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Rechnungen;

/// <summary>
/// One line of an invoice as the screens show it. Amounts with tax are null on a draft whose year has no rule set.
/// <see cref="ProvisionUeberschrieben"/>: a commission line whose amount is not order sum × rate (set by hand, or a figure missing);
/// the screen and the PDF then show no equation („Provision laut Vereinbarung“).
/// </summary>
public sealed record RechnungPositionView(
    int Nr,
    string? Bezeichnung,
    decimal Menge,
    string? Einheit,
    decimal Einzelpreis,
    string? Steuerschluessel,
    Guid? KategorieId,
    string? KategorieName,
    Guid? VermittlungsfallId,
    string? VermittlungsfallBezeichnung,
    string? Auftragsnummer,
    decimal? Auftragssumme,
    decimal? ProvisionssatzProzent,
    decimal Netto,
    decimal? SteuersatzProzent,
    decimal? Umsatzsteuer,
    decimal? Brutto,
    bool ProvisionUeberschrieben = false);

/// <summary>The sum of the lines of one tax rate.</summary>
public sealed record RechnungSteuersatzView(decimal SteuersatzProzent, decimal Netto, decimal Umsatzsteuer, decimal Brutto);

/// <summary>The recipient: on an issued invoice as printed, on a draft as its Geschäftspartner says now.</summary>
public sealed record RechnungEmpfaengerView(Guid? GeschaeftspartnerId, string? Name, string? Zusatz, string? Strasse, string? Plz, string? Ort, string? Land, string? Uid);

/// <summary>Another invoice named where it matters: the original of a Stornorechnung and the other way round, the corrected one.</summary>
public sealed record RechnungVerweis(Guid Id, RechnungArt Art, string? Nummer, DateOnly? Rechnungsdatum);

/// <summary>
/// An invoice as the screens read it. On a draft <see cref="Pflichtangaben"/> lists what is missing before it can be issued
/// (each blocking one keeps it from being issued) and <see cref="NaechsteNummer"/> the number it would get if issued on its
/// day: the date asked for, else its stored <see cref="Rechnungsdatum"/>, else today; its amounts are those of that day.
/// <see cref="UeberfaelligTage"/> counts the days since <see cref="FaelligAm"/> while it is open.
/// <see cref="Befreiungshinweis"/> is the Kleinunternehmer's note as printed, on a draft as it would be printed that day.
/// <see cref="ZahlungZuruecknehmbar"/> says whether a confirmed payment can still be taken back (its period is not
/// reported, nothing is festgeschrieben). <see cref="HatPdf"/>: there is a PDF to show (the invoice's own, or for a
/// taken-over invoice one laid to its Buchung later). <see cref="RueckzahlungMoeglich"/>, on a Stornorechnung: its original
/// was paid and the money is neither paid back nor carried over, so „bezahlt am“ can confirm the refund.
/// <see cref="FaelligAmVorschlag"/>, on a draft: the due date issuing would take – the stored <see cref="FaelligAm"/>, else its
/// day plus the payment term of the settings – so that the form computes nothing. <see cref="ZahlungUebertragenAuf"/>, on a
/// Stornorechnung: it was settled by carrying the payment of its original over to this correction (no money went back);
/// <see cref="ZahlungUebertragenVon"/>, on such a correction: the cancelled invoice whose payment it took over.
/// <see cref="ZahlungRuecknahme"/>, on a paid invoice: whether and why its payment can or cannot be taken back.
/// <see cref="AuftragsangabenDrucken"/>: whether the PDF prints order number, order sum and rate under a commission line.
/// </summary>
public sealed record RechnungView(
    Guid Id,
    RechnungArt Art,
    RechnungStatus Status,
    string? Nummer,
    DateOnly? Rechnungsdatum,
    DateOnly? LeistungVon,
    DateOnly? LeistungBis,
    string? Betreff,
    string? Text,
    RechnungEmpfaengerView Empfaenger,
    UmsatzsteuerStatus? Umsatzsteuer,
    string? Befreiungshinweis,
    IReadOnlyList<RechnungPositionView> Positionen,
    IReadOnlyList<RechnungSteuersatzView> JeSteuersatz,
    decimal SummeNetto,
    decimal? SummeUmsatzsteuer,
    decimal? SummeBrutto,
    DateOnly? FaelligAm,
    int? UeberfaelligTage,
    DateOnly? BezahltAm,
    Zahlungsweg? Zahlungsweg,
    DateOnly? LetzteErinnerungAm,
    bool Uebernommen,
    Guid? BuchungId,
    Guid? BelegId,
    RechnungVerweis? StornoVon,
    RechnungVerweis? StorniertDurch,
    RechnungVerweis? KorrekturVon,
    IReadOnlyList<PflichtangabeView> Pflichtangaben,
    string? NaechsteNummer,
    DateTimeOffset? AusgestelltAm,
    string? AusgestelltVon,
    bool ZahlungZuruecknehmbar,
    int Version,
    string? NachtragIn = null,
    bool ZahlungUebertragbar = false,
    bool HatPdf = false,
    bool RueckzahlungMoeglich = false,
    DateOnly? FaelligAmVorschlag = null,
    RechnungVerweis? ZahlungUebertragenAuf = null,
    RechnungVerweis? ZahlungUebertragenVon = null,
    ZahlungRuecknahme? ZahlungRuecknahme = null,
    bool AuftragsangabenDrucken = true);

/// <summary>Whether and how the confirmed payment of a paid invoice can be taken back, so that the page words it truthfully.</summary>
public enum ZahlungRuecknahme
{
    /// <summary>
    /// It can be taken back: its year is open, also when its period is reported (the UVA page then shows the difference to
    /// the report).
    /// </summary>
    Moeglich,

    /// <summary>No longer given: a payment in a reported period is taken back like any while its year is open. Kept so the values stay stable.</summary>
    BisZurBerichtigung,

    /// <summary>No longer given for a payment of a reported period; only when the Buchung cannot be read. Kept so the values stay stable.</summary>
    Gemeldet,

    /// <summary>The year is closed (festgeschrieben): nothing of it changes any more.</summary>
    Festgeschrieben,
}

/// <summary>A line as a person enters it; a line with a Vermittlungsfall takes price and order details from the case.</summary>
public sealed record RechnungPositionEingabe(
    string? Bezeichnung,
    decimal? Menge,
    string? Einheit,
    decimal? Einzelpreis,
    string? Steuerschluessel,
    Guid? KategorieId,
    Guid? VermittlungsfallId);

/// <summary>
/// A draft as a person enters or changes it; <see cref="Version"/> is required for a change. <see cref="Rechnungsdatum"/> and
/// <see cref="FaelligAm"/> are kept with the draft and taken when it is issued without other dates.
/// <see cref="AuftragsangabenDrucken"/>: whether the PDF prints the order details under a commission line; without it, yes.
/// </summary>
public sealed record RechnungEingabe(
    Guid? GeschaeftspartnerId,
    DateOnly? LeistungVon,
    DateOnly? LeistungBis,
    string? Betreff,
    string? Text,
    IReadOnlyList<RechnungPositionEingabe>? Positionen,
    int? Version = null,
    DateOnly? Rechnungsdatum = null,
    DateOnly? FaelligAm = null,
    bool? AuftragsangabenDrucken = null);

/// <summary>
/// Issuing a draft: without <see cref="Rechnungsdatum"/> it is dated as stored with the draft (else today), without
/// <see cref="FaelligAm"/> due as stored with the draft (else after the days of the settings). <see cref="GrenzeBestaetigt"/> confirms issuing without Umsatzsteuer although the Kleinunternehmer limit is
/// passed beyond its tolerance (or was passed in the previous year). <see cref="ZahlungUebertragen"/>, for the correction of a
/// paid invoice (<see cref="RechnungView.ZahlungUebertragbar"/>): the payment of the cancelled invoice counts for this one.
/// </summary>
public sealed record AusstellenEingabe(DateOnly? Rechnungsdatum, DateOnly? FaelligAm, int? Version, bool GrenzeBestaetigt = false, bool ZahlungUebertragen = false);

/// <summary>Confirming that the full amount arrived (for a Stornorechnung: was paid back).</summary>
public sealed record ZahlungEingabe(DateOnly? BezahltAm, Zahlungsweg? Zahlungsweg, int? Version);

/// <summary>
/// Cancelling an issued invoice with a Stornorechnung, dated <see cref="Datum"/> (today without it). With
/// <see cref="Korrektur"/> a new draft is prepared from the original at the same time.
/// </summary>
public sealed record RechnungStornoEingabe(DateOnly? Datum, string? Text, bool Korrektur, int? Version);

/// <summary>
/// An invoice written outside the application (requirement H-12), with its number as printed. <see cref="BelegId"/> is its
/// PDF uploaded before through the Belege and waiting in the Belegprüfung; it becomes the Beleg of the invoice.
/// <see cref="BuchungId"/> names a confirmed Einnahme booked already for it (from the takeover of the workbooks or by hand):
/// the invoice takes it over instead of booking the income a second time. <see cref="NummerBestaetigt"/> confirms a number
/// that is not the next of its year (it leaves a gap or fills one).
/// </summary>
public sealed record RechnungUebernahmeEingabe(
    string? Nummer,
    DateOnly? Rechnungsdatum,
    DateOnly? FaelligAm,
    Guid? GeschaeftspartnerId,
    DateOnly? LeistungVon,
    DateOnly? LeistungBis,
    string? Betreff,
    string? Text,
    IReadOnlyList<RechnungPositionEingabe>? Positionen,
    DateOnly? BezahltAm,
    Zahlungsweg? Zahlungsweg,
    Guid? BelegId,
    Guid? BuchungId = null,
    bool NummerBestaetigt = false);

/// <summary>A payment reminder for the open invoices of one customer; all of them, or those named.</summary>
public sealed record ZahlungserinnerungEingabe(Guid? GeschaeftspartnerId, IReadOnlyList<Guid>? RechnungIds);

/// <summary>
/// What a Stornorechnung did: the Stornorechnung, the original now cancelled, and the correction draft if asked for.
/// <see cref="RueckzahlungOffen"/>: the original was paid; the money is either paid back (confirm „bezahlt am“ on the
/// Stornorechnung with the day of the refund) or carried over to the correction when it is issued.
/// </summary>
public sealed record StornoErgebnis(RechnungView Stornorechnung, RechnungView Original, RechnungView? Korrektur, bool RueckzahlungOffen = false);

/// <summary>The open invoices, the earliest due first, with their sum, the sum of those overdue and how many are overdue.</summary>
public sealed record OffeneRechnungen(IReadOnlyList<RechnungView> Rechnungen, decimal Summe, decimal SummeUeberfaellig, int AnzahlUeberfaellig = 0);

/// <summary>Drafts lying around: how many, and the one when there is exactly one.</summary>
public sealed record EntwuerfeZahl(int Anzahl, Guid? EinzigerId);

/// <summary>The number the next invoice of <see cref="Jahr"/> would get, and the pattern it is written with.</summary>
public sealed record NummerVorschau(int Jahr, string Nummer, string Muster, int Mindeststellen);

/// <summary>
/// The Kleinunternehmer counter of a year (requirement H-13): the turnovers performed in the year, gross, against the limit
/// of the rule set, with the level and what follows; the previous year beside it. <see cref="ImEntwurf"/> is the sum of the
/// drafts, which do not count yet. <see cref="Umsatzsteuer"/> is the status of the Steuerprofil at the end of the year (or
/// today in the current year).
/// </summary>
public sealed record KleinunternehmerView(
    int Jahr,
    decimal Umsatzgrenze,
    decimal Toleranzgrenze,
    decimal Warngrenze,
    decimal Umsatz,
    decimal UmsatzVorjahr,
    KleinunternehmerStufe Stufe,
    KleinunternehmerFolge Folge,
    bool VorjahrUeberschritten,
    decimal BisZurGrenze,
    DateOnly? GrenzeUeberschrittenAm,
    DateOnly? ToleranzUeberschrittenAm,
    UmsatzsteuerStatus? Umsatzsteuer,
    decimal ImEntwurf,
    int Anzahl);

/// <summary>A generated or stored file to hand out; the caller disposes <see cref="Content"/>.</summary>
public sealed record RechnungDatei(string FileName, string MediaType, Stream Content);

public enum RechnungFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="RechnungResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>Someone else changed the invoice since it was read.</summary>
    Stale,

    /// <summary>The invoice is issued; it never changes again (a correction is a Stornorechnung).</summary>
    Ausgestellt,

    /// <summary>The step does not apply in the invoice's state (not paid, cancelled already, a Stornorechnung …).</summary>
    FalscherStatus,

    /// <summary>Mandatory details are missing; see <see cref="RechnungResult{T}.Pflichtangaben"/>.</summary>
    Unvollstaendig,

    /// <summary>The books refused the Buchung; see <see cref="RechnungResult{T}.Buchung"/>.</summary>
    Buchung,

    /// <summary>The PDF could not be stored as the Beleg of the Buchung, or the Beleg given cannot be taken.</summary>
    Beleg,

    /// <summary>A taken-over number exists already in the Mandant.</summary>
    NummerVergeben,

    /// <summary>A case of the invoice is settled already by another invoice or a credit note (see the field errors).</summary>
    FallVergeben,

    /// <summary>The customer has no open invoice to remind of (none overdue, unless invoices were named).</summary>
    NichtsOffen,

    /// <summary>A taken-over number is not the next of its year; see <see cref="RechnungResult{T}.ErwarteteNummer"/>. Confirm it to take it.</summary>
    NummerLuecke,

    /// <summary>A taken-over invoice can no longer be withdrawn: an invoice was issued after it, or its Buchung is reported.</summary>
    NichtZurueckzunehmen,
}

/// <summary>The outcome of a step on an invoice.</summary>
public sealed record RechnungResult<T>(
    T? Value,
    RechnungFailure? Failure,
    IReadOnlyList<FieldError> Errors,
    IReadOnlyList<Pflichtangabe> Pflichtangaben,
    BuchungResult? Buchung = null,
    string? ErwarteteNummer = null)
    where T : class
{
    public static RechnungResult<T> Ok(T value) => new(value, null, [], []);

    public static RechnungResult<T> Failed(RechnungFailure failure) => new(null, failure, [], []);

    public static RechnungResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, RechnungFailure.Invalid, errors, []);

    public static RechnungResult<T> Unvollstaendig(IReadOnlyList<Pflichtangabe> pflichtangaben) => new(null, RechnungFailure.Unvollstaendig, [], pflichtangaben);

    public static RechnungResult<T> Refused(BuchungResult buchung) => new(null, RechnungFailure.Buchung, [], [], buchung);

    public RechnungResult<TOther> As<TOther>()
        where TOther : class => new(null, Failure, Errors, Pflichtangaben, Buchung, ErwarteteNummer);
}

/// <summary>
/// The outgoing invoices of the Mandant open in the current request (requirements H-01 to H-14). A draft is free; issuing
/// gives it the next number of its year, fixes it for good, books the Einnahme through <see cref="IBuchungService"/> and
/// stores its PDF as the Beleg of that Buchung – all in one transaction, confirmed by the signed-in person. The payment is
/// confirmed on the invoice and reaches the books from there; a correction is a Stornorechnung.
/// </summary>
public interface IRechnungService
{
    /// <summary>The invoices whose number belongs to <paramref name="jahr"/> (or dated in it), newest first, and every draft; null for a year outside 2000 to 2100.</summary>
    Task<IReadOnlyList<RechnungView>?> ListAsync(int jahr, CancellationToken cancellationToken);

    Task<RechnungView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// One invoice; a draft as if issued on <paramref name="datum"/> (today without it): the findings and the number of that
    /// day and year, for an invoice dated back, such as one of 30 December issued on 2 January.
    /// </summary>
    Task<RechnungView?> GetAsync(Guid id, DateOnly? datum, CancellationToken cancellationToken);

    Task<RechnungResult<RechnungView>> CreateAsync(RechnungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// The draft as it would be with <paramref name="eingabe"/> if issued on <paramref name="datum"/> (today without it),
    /// without storing anything: its lines completed (a case line from its case), its figures, what it still lacks and the
    /// number it would get. For the form while a person types.
    /// </summary>
    Task<RechnungResult<RechnungView>> VorschauAsync(RechnungEingabe eingabe, DateOnly? datum, CancellationToken cancellationToken);

    Task<RechnungResult<RechnungView>> UpdateAsync(Guid id, RechnungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Only a draft; returns it, so that it can be entered again.</summary>
    Task<RechnungResult<RechnungView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>Issues a draft: number, date, Buchung and PDF in one transaction. Refused while a blocking detail is missing.</summary>
    Task<RechnungResult<RechnungView>> AusstellenAsync(Guid id, AusstellenEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Confirms the payment and records it on the Buchung, so that it counts by its Zufluss.</summary>
    Task<RechnungResult<RechnungView>> ZahlungAsync(Guid id, ZahlungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes a confirmed payment back, while the books allow it (period not reported, nothing festgeschrieben).</summary>
    Task<RechnungResult<RechnungView>> ZahlungZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>Cancels an issued invoice with a Stornorechnung of its own number; optionally prepares the corrected draft.</summary>
    Task<RechnungResult<StornoErgebnis>> StornoAsync(Guid id, RechnungStornoEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes over an invoice written outside the application with its number; it books like an issued one.</summary>
    Task<RechnungResult<RechnungView>> UebernehmenAsync(RechnungUebernahmeEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws a taken-over invoice that was taken over by mistake: the invoice goes (the change log keeps it), its own Buchung
    /// with it, an adopted Buchung and its PDF stay. Only while no invoice of its year was issued after it and its Buchung is
    /// neither reported nor festgeschrieben.
    /// </summary>
    Task<RechnungResult<RechnungView>> UebernahmeZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>The PDF of an issued invoice; null when there is no such invoice or it has none (a draft).</summary>
    Task<RechnungDatei?> PdfAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The PDF a draft would get if issued on <paramref name="datum"/> (else its stored date, else today), built exactly as
    /// issuing builds it – the number it would get included – and marked „Vorschau“ across every page. Stores nothing, books
    /// nothing, takes no number. <see cref="RechnungFailure.NotFound"/> for anything but a draft; <see cref="RechnungFailure.Unvollstaendig"/>
    /// while a blocking detail is missing (the Kleinunternehmer limit that issuing lets a person confirm does not block it).
    /// </summary>
    Task<RechnungResult<RechnungDatei>> VorschauPdfAsync(Guid id, DateOnly? datum, CancellationToken cancellationToken);

    /// <summary>The open invoices (issued, not paid, not cancelled) of the Mandant.</summary>
    Task<OffeneRechnungen> OffeneAsync(CancellationToken cancellationToken);

    /// <summary>The number the next invoice of the year would get; null for a year outside 2000 to 2100.</summary>
    /// <remarks>
    /// With <paramref name="muster"/> or <paramref name="mindeststellen"/> the number as it would be written with that
    /// pattern, for the settings while the pattern is typed; nothing is stored. A pattern that is not valid is refused per field.
    /// </remarks>
    Task<RechnungResult<NummerVorschau>?> NaechsteNummerAsync(int jahr, string? muster, int? mindeststellen, CancellationToken cancellationToken);

    /// <summary>A calm reminder as a PDF for the open invoices of one customer; notes the day on each invoice.</summary>
    Task<RechnungResult<RechnungDatei>> ZahlungserinnerungAsync(ZahlungserinnerungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>The Kleinunternehmer counter of a year; null for a year without rule set.</summary>
    Task<KleinunternehmerView?> KleinunternehmerAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>
    /// The same; with <paramref name="nurFuerKleinunternehmer"/> the Steuerprofil is read first and the counter is calculated
    /// only for a Kleinunternehmer (null otherwise), for the start page.
    /// </summary>
    Task<KleinunternehmerView?> KleinunternehmerAsync(int jahr, bool nurFuerKleinunternehmer, CancellationToken cancellationToken);

    /// <summary>How many drafts lie around, whatever their year, and the one when there is exactly one; counted, not listed.</summary>
    Task<EntwuerfeZahl> EntwuerfeAsync(CancellationToken cancellationToken);
}
