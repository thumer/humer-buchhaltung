using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Bank;

/// <summary>An uploaded statement: its content and the name the browser sent. The name is only read for the IBAN the bank puts into it, never kept.</summary>
public sealed record BankDatei(Stream Inhalt, string? Dateiname);

/// <summary>
/// An account of the Mandant with where its bank lines stand: how many are open and cleared, the days the imported statements
/// cover and the last import. <see cref="Iban"/> as in the master data.
/// </summary>
public sealed record BankkontoStand(
    Guid Id,
    string Label,
    string Iban,
    bool IsActive,
    int Offen,
    int ImEingang,
    int Geklaert,
    DateOnly? AuszuegeAb,
    DateOnly? AuszuegeBis,
    DateTimeOffset? LetzterImport);

public sealed record BankUebersicht(IReadOnlyList<BankkontoStand> Konten, int Offen);

/// <summary>A stored line a line of a new file is, or may be.</summary>
public sealed record BankVorhandeneZeile(Guid Id, DateOnly Buchungsdatum, decimal Betrag, string Text, BankbewegungStand Stand);

/// <summary>
/// One line of a file as the preview shows it. <see cref="Fingerabdruck"/> names a questionable line when the person takes it
/// anyway (<see cref="BankImportBestaetigung.FraglichUebernehmen"/>).
/// </summary>
public sealed record BankVorschauZeile(
    int Index,
    string Fingerabdruck,
    DateOnly Buchungsdatum,
    DateOnly? Valuta,
    decimal Betrag,
    string Text,
    string? Gegenpartei,
    Dublettenstand Stand,
    BankVorhandeneZeile? Vorhanden);

/// <summary>
/// What importing a file would do; nothing is stored. <see cref="Pruefsumme"/> is the SHA-256 of the file: the import
/// takes the file only when it is this one. <see cref="Kontrolle"/> is what a PDF states about its lines, which were found to
/// match; <see cref="AusPdf"/> asks the person to compare sum and count with the statement. <see cref="DateiSchonImportiert"/>:
/// this very file was imported before into this account.
/// </summary>
public sealed record BankauszugVorschau(
    BankauszugArt Art,
    string Pruefsumme,
    DateOnly Von,
    DateOnly Bis,
    int Anzahl,
    int Neu,
    int SchonVorhanden,
    int Fraglich,
    decimal SummeEingaenge,
    decimal SummeAusgaenge,
    BankauszugKontrolle? Kontrolle,
    bool AusPdf,
    bool DateiSchonImportiert,
    IReadOnlyList<BankVorschauZeile> Zeilen,
    bool KontoNichtGenannt = false,
    bool NichtGegengeprueft = false);

/// <summary>
/// Importing the file of the preview. <see cref="Pruefsumme"/> is the one the preview showed; a different file is refused.
/// <see cref="FraglichUebernehmen"/> names questionable lines (by fingerprint) the person takes anyway.
/// </summary>
public sealed record BankImportBestaetigung(string? Pruefsumme, IReadOnlyList<string>? FraglichUebernehmen);

public sealed record BankimportErgebnis(Guid ImportId, int Neu, int SchonVorhanden, int Fraglich, int FraglichUebernommen, DateOnly Von, DateOnly Bis);

public enum BankFilter
{
    Offen,
    Geklaert,
    Alle,
}

/// <summary>The labelled parts of a line's text, for the folded-out view.</summary>
public sealed record BankzeileTeileView(
    string? Gegenpartei,
    string? GegenIban,
    string? GegenBic,
    string? Zahlungsreferenz,
    string? Verwendungszweck,
    string? Auftraggeberreferenz,
    string? Mandat,
    string? CreditorId,
    string? Vorspann);

/// <summary>
/// A Buchung a line is assigned to. <see cref="Fehlt"/>: the Buchung is gone (a Vorschlag rejected in the Eingang, a Buchung
/// deleted); when all are gone, the line counts as ungeklärt again. <see cref="ZahlungGesetzt"/>: this assignment recorded its payment.
/// </summary>
public sealed record BankZuordnungView(
    Guid BuchungId,
    decimal Betrag,
    string? Belegnummer,
    string? PartnerName,
    DateOnly? Belegdatum,
    BuchungArt? Art,
    BuchungStatus? Status,
    bool Fehlt,
    Guid? RechnungId,
    bool ZahlungGesetzt);

public enum BankVorschlagArt
{
    /// <summary>One Buchung with exactly this amount.</summary>
    Zuordnung,

    /// <summary>Several Buchungen of one partner that add up to the amount.</summary>
    Sammelzahlung,

    /// <summary>Part of a Buchung's amount.</summary>
    Teilzahlung,

    /// <summary>The line reverses an earlier one (or is reversed by it).</summary>
    Rueckbuchung,

    /// <summary>No Buchung fits: a new one, prepared from rules, partner and Vorlagen.</summary>
    NeueBuchung,

    /// <summary>A learned rule says: no business transaction.</summary>
    KeinGeschaeftsfall,
}

/// <summary>
/// A Buchung of a proposal. <see cref="Betrag"/> is the part of the line (sign of the account) it would get;
/// <see cref="Offen"/> what is still to come for it. <see cref="Hinweis"/> says in a sentence what assigning would change
/// (the day of payment), or why it changes nothing. <see cref="ZahlungsdatumUebernehmbar"/>: the Buchung is paid already on
/// another day than the line's, and may still be changed – assigning with
/// <see cref="BankZuordnungEingabe.ZahlungsdatumUebernehmen"/> then makes the line's day its Zahlungsdatum. When it may not
/// (reported, festgeschrieben, cancelled, its year closed, an invoice confirmed as paid), <see cref="Hinweis"/> says why the
/// day stays.
/// </summary>
public sealed record BankVorschlagPosten(
    Guid BuchungId,
    decimal Betrag,
    string Belegnummer,
    string PartnerName,
    BuchungArt Art,
    DateOnly Belegdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    decimal Brutto,
    decimal Offen,
    Guid? RechnungId,
    string? RechnungNummer,
    string? Hinweis,
    bool ZahlungsdatumUebernehmbar = false);

/// <summary>
/// A new Buchung prepared for a line without one. <see cref="Vollstaendig"/>: it can go to the Eingang as a Vorschlag as it
/// is; otherwise <see cref="Fehlt"/> says what is missing and the form opens with <see cref="Eingabe"/>.
/// </summary>
public sealed record BankNeueBuchung(
    BuchungEingabe Eingabe,
    string? PartnerName,
    string? KategorieName,
    bool Vollstaendig,
    IReadOnlyList<string> Fehlt,
    IReadOnlyList<string> Herkunft);

/// <summary>
/// A proposal for a line, from <see cref="Quelle"/> (the fixed rules now; later possibly an assistant). Only a proposal: a
/// person confirms it. <see cref="Begruendung"/> says in sentences why it fits.
/// </summary>
public sealed record BankVorschlagView(
    BankVorschlagArt Art,
    string Quelle,
    int Punkte,
    bool Eindeutig,
    IReadOnlyList<BankVorschlagPosten> Posten,
    IReadOnlyList<string> Begruendung,
    Guid? RueckbuchungZuId = null,
    BankVorhandeneZeile? Rueckbuchung = null,
    KeinGeschaeftsfallGrund? Grund = null,
    BankNeueBuchung? NeueBuchung = null);

/// <summary>
/// A bank line of the worklist. <see cref="Stand"/> is where it stands now: a Vorschlag confirmed in the Eingang makes it
/// assigned; one rejected there, or Buchungen that are all gone or cancelled by a Storno without a line of its own, make it
/// ungeklärt (<see cref="BankbewegungStand.Offen"/>) again, and <see cref="Hinweis"/> says so. <see cref="Vorschlaege"/> are
/// the proposals for an ungeklärt line, best first. <see cref="Zuruecknehmbar"/>: the step that cleared it can be taken back
/// now; otherwise <see cref="Hinweis"/> says why not. A line assigned that kept another day of payment says that, too.
/// </summary>
public sealed record BankbewegungView(
    Guid Id,
    Guid BankkontoId,
    DateOnly Buchungsdatum,
    DateOnly? Valuta,
    decimal Betrag,
    string Text,
    BankzeileTeileView Teile,
    BankbewegungStand Stand,
    KeinGeschaeftsfallGrund? Grund,
    string? Notiz,
    IReadOnlyList<BankZuordnungView> Zuordnungen,
    Guid? VorschlagBuchungId,
    Guid? RueckbuchungZuId,
    IReadOnlyList<BankVorschlagView> Vorschlaege,
    bool Zuruecknehmbar,
    string? Hinweis,
    DateTimeOffset? GeklaertAm,
    string? GeklaertVon,
    int Version,
    bool BitteAnsehen = false);

/// <summary>
/// The worklist of one account: its lines by <see cref="Filter"/>, newest first, and the counts above it.
/// <see cref="Eindeutig"/> counts the open lines whose best proposal is clear (for „alle eindeutigen zuordnen“).
/// </summary>
public sealed record BankArbeitsliste(
    Guid BankkontoId,
    BankFilter Filter,
    int Offen,
    int ImEingang,
    int Geklaert,
    int Eindeutig,
    DateOnly? AuszuegeAb,
    DateOnly? AuszuegeBis,
    IReadOnlyList<BankbewegungView> Zeilen,
    int Weitere = 0);

/// <summary>A Buchung found by „Andere Buchung …“: confirmed, in the direction of the line, not fully assigned.</summary>
public sealed record BankBuchungTreffer(BankVorschlagPosten Buchung, bool BetragGleich);

/// <summary>
/// Assigning one line to the Buchungen the person saw (<see cref="Posten"/>; several may have both directions when the line is
/// their net). <see cref="ZahlungsdatumUebernehmen"/> (default false: the books keep their day): a Buchung paid already on
/// another day gets the day of the line – the bank line is the proof of the payment – where it may still be changed
/// (<see cref="BankVorschlagPosten.ZahlungsdatumUebernehmbar"/>); otherwise it keeps its day and the line's hint says why.
/// Taking the line back restores the day before. <see cref="Merken"/>: learn a rule from it.
/// </summary>
public sealed record BankZuordnungEingabe(
    Guid BewegungId,
    int? Version,
    IReadOnlyList<BankZuordnungPosten>? Posten,
    bool ZahlungsdatumUebernehmen = false,
    bool Merken = false);

/// <summary>
/// A Buchung and the part of the line it gets (sign of the account); without <see cref="Betrag"/> the line's amount (one
/// Buchung) or the Buchung's unpaid amount (several). With several, each part goes in the direction of its own Buchung, so
/// that a credit and its reversal can share a line of their net.
/// </summary>
public sealed record BankZuordnungPosten(Guid BuchungId, decimal? Betrag);

/// <summary>Marking a line as no business transaction; <see cref="Merken"/> learns a rule from it.</summary>
public sealed record KeinGeschaeftsfallEingabe(int? Version, KeinGeschaeftsfallGrund? Grund, string? Notiz, bool Merken = false);

/// <summary>Pairing a line with the earlier one it reverses.</summary>
public sealed record RueckbuchungEingabe(int? Version, Guid? GegenzeileId);

/// <summary>A Vorschlag for the Eingang from a line: the prepared Buchung, possibly with the person's choices, and whether to learn the partner.</summary>
public sealed record BankVorschlagEingabe(int? Version, Guid? GeschaeftspartnerId, Guid? KategorieId, string? Steuerschluessel, string? Belegnummer, bool Merken = false);

/// <summary>A Buchung entered by hand for a line (the form, when the Vorschlag would lack something), assigned in the same step.</summary>
public sealed record BankBuchungEingabe(int? Version, BuchungEingabe? Buchung, bool Merken = false);

/// <summary>A learned rule as the list shows it, with the names of what it proposes.</summary>
public sealed record BankregelView(
    Guid Id,
    BankregelMerkmal Merkmal,
    string Wert,
    BankregelErgebnis Ergebnis,
    Guid? GeschaeftspartnerId,
    string? PartnerName,
    Guid? KategorieId,
    string? KategorieName,
    BuchungArt? Art,
    KeinGeschaeftsfallGrund? Grund,
    DateTimeOffset GelerntAm,
    string? GelerntVon,
    int Version);

/// <summary>
/// The open items of an account for the days its statements cover (<see cref="Von"/> to <see cref="Bis"/>): bank lines not
/// cleared, and confirmed Buchungen paid through the bank in those days without a bank line. A Buchung paid in cash, from
/// private money or by withdrawal never counts as missing a bank line.
/// </summary>
public sealed record BankOffenePosten(
    Guid BankkontoId,
    DateOnly? Von,
    DateOnly? Bis,
    IReadOnlyList<BankbewegungView> Bankzeilen,
    IReadOnlyList<BankVorschlagPosten> BuchungenOhneBankzeile,
    IReadOnlyList<BankAbschnitt>? Abschnitte = null);

/// <summary>Days a statement covers: what a PDF names as its period, for a CSV the days of its first and last line.</summary>
public sealed record BankAbschnitt(DateOnly Von, DateOnly Bis);

public enum BankFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="BankResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>The file is no statement this application reads; see <see cref="BankResult{T}.Lesefehler"/>.</summary>
    Unlesbar,

    /// <summary>The file is larger than <see cref="BankauszugDatei.MaxBytes"/>.</summary>
    ZuGross,

    /// <summary>The file names another account than the one chosen.</summary>
    AnderesKonto,

    /// <summary>The file is not the one of the preview (another checksum).</summary>
    AndereDatei,

    /// <summary>The file has no line that is not stored already.</summary>
    NichtsNeues,

    /// <summary>The file has no new line but questionable ones, and none of them was taken.</summary>
    NurFraglich,

    /// <summary>Someone else changed the line since it was read, or imported into the account at the same moment.</summary>
    Stale,

    /// <summary>The line is not in the state the step starts from (cleared already, not cleared).</summary>
    FalscherStand,

    /// <summary>The amounts do not fit the line or the Buchung; see <see cref="BankResult{T}.Errors"/>.</summary>
    Betrag,

    /// <summary>The books refused to record or take back a payment; see <see cref="BankResult{T}.Buchung"/>.</summary>
    Buchung,

    /// <summary>The invoice refused to record or take back its payment; see <see cref="BankResult{T}.Rechnung"/>.</summary>
    Rechnung,

    /// <summary>The parts of a Teilzahlung fall into different periods: the Buchung has to be split first.</summary>
    Uneinheitlich,

    /// <summary>
    /// A festgeschriebene payment hangs on the step: it stays. The name is kept so the values stay stable; a reported payment
    /// alone no longer stops a step (docs/AENDERN-STATT-STORNO.md).
    /// </summary>
    Gemeldet,

    /// <summary>
    /// A Vorschlag made from the line was confirmed already and its Buchung may no longer be changed (its year is closed), so
    /// the line stays with it. While it may, taking back only lets go of the line; the Buchung stays.
    /// </summary>
    Bestaetigt,

    /// <summary>The account is no longer active, or the Mandant has no account.</summary>
    KontoInaktiv,
}

/// <summary>A problem with one line of a step on several, all-or-nothing.</summary>
public sealed record BankProblem(Guid BewegungId, BankFailure Failure, IReadOnlyList<FieldError> Errors, BuchungResult? Buchung, string? Rechnung);

/// <summary>The outcome of a step on bank lines.</summary>
public sealed record BankResult<T>(
    T? Value,
    BankFailure? Failure,
    IReadOnlyList<FieldError> Errors,
    IReadOnlyList<BankauszugFehler> Lesefehler,
    BuchungResult? Buchung = null,
    string? Rechnung = null,
    IReadOnlyList<BankProblem>? Probleme = null,
    string? DateiIbanEnde = null)
    where T : class
{
    public static BankResult<T> Ok(T value) => new(value, null, [], []);

    public static BankResult<T> Failed(BankFailure failure) => new(null, failure, [], []);

    public static BankResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, BankFailure.Invalid, errors, []);

    public static BankResult<T> Unlesbar(IReadOnlyList<BankauszugFehler> fehler) => new(null, BankFailure.Unlesbar, [], fehler);

    public static BankResult<T> Refused(BuchungResult buchung) => new(null, BankFailure.Buchung, [], [], buchung);

    public BankResult<TOther> As<TOther>()
        where TOther : class => new(null, Failure, Errors, Lesefehler, Buchung, Rechnung, Probleme, DateiIbanEnde);
}

/// <summary>
/// Bank statements of the Mandant open in the current request (requirements D-01, D-03, D-06, D-10, C-15): importing a
/// statement without duplicates, the worklist of its lines with proposals, and clearing each line by a person – assigning
/// it to Buchungen (which records their payment through the books' own steps), a Vorschlag for the Eingang, a Buchung
/// entered for it, or „no business transaction“. Nothing is assigned or booked without a person; every step can be taken
/// back while nothing reported or festgeschrieben hangs on it.
/// </summary>
public interface IBankService
{
    /// <summary>The accounts of the Mandant with where their lines stand.</summary>
    Task<BankUebersicht> UebersichtAsync(CancellationToken cancellationToken);

    /// <summary>Reads a file and says what importing it would do; stores nothing.</summary>
    Task<BankResult<BankauszugVorschau>> VorschauAsync(Guid bankkontoId, BankDatei datei, CancellationToken cancellationToken);

    /// <summary>Imports the file of the preview in one transaction; imports into the same account wait for each other.</summary>
    Task<BankResult<BankimportErgebnis>> ImportierenAsync(Guid bankkontoId, BankDatei datei, BankImportBestaetigung bestaetigung, CancellationToken cancellationToken);

    /// <summary>The lines of an account by filter, with proposals for the open ones; null for an account the Mandant does not have.</summary>
    Task<BankArbeitsliste?> ListeAsync(Guid bankkontoId, BankFilter filter, int? anzahl, CancellationToken cancellationToken);

    /// <summary>One line with its proposals; null when there is no such line.</summary>
    Task<BankbewegungView?> GetAsync(Guid bewegungId, CancellationToken cancellationToken);

    /// <summary>„Andere Buchung …“: Buchungen that could take the line, by a search text (partner, Belegnummer, amount).</summary>
    Task<IReadOnlyList<BankBuchungTreffer>?> SuchenAsync(Guid bewegungId, string? suche, CancellationToken cancellationToken);

    /// <summary>Assigns lines to Buchungen, as the person confirmed; all or none.</summary>
    Task<BankResult<IReadOnlyList<BankbewegungView>>> ZuordnenAsync(IReadOnlyList<BankZuordnungEingabe> zuordnungen, CancellationToken cancellationToken);

    /// <summary>Puts a Vorschlag made from the line into the Eingang; refused with what is missing when it is not complete.</summary>
    Task<BankResult<BankbewegungView>> VorschlagAsync(Guid bewegungId, BankVorschlagEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Enters a confirmed Buchung for the line and assigns the line to it, in one transaction.</summary>
    Task<BankResult<BankbewegungView>> BuchungErfassenAsync(Guid bewegungId, BankBuchungEingabe eingabe, CancellationToken cancellationToken);

    Task<BankResult<BankbewegungView>> KeinGeschaeftsfallAsync(Guid bewegungId, KeinGeschaeftsfallEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Pairs a line with the earlier one it reverses; a payment recorded through the earlier one is taken back.</summary>
    Task<BankResult<BankbewegungView>> RueckbuchungAsync(Guid bewegungId, RueckbuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes back what cleared the line, while nothing reported or festgeschrieben hangs on it.</summary>
    Task<BankResult<BankbewegungView>> ZuruecknehmenAsync(Guid bewegungId, int? version, CancellationToken cancellationToken);

    Task<IReadOnlyList<BankregelView>> RegelnAsync(CancellationToken cancellationToken);

    /// <summary>Deletes a learned rule; the change log keeps it.</summary>
    Task<BankResult<BankregelView>> RegelLoeschenAsync(Guid regelId, int? version, CancellationToken cancellationToken);

    /// <summary>The open items of an account; null for an account the Mandant does not have.</summary>
    Task<BankOffenePosten?> OffenePostenAsync(Guid bankkontoId, CancellationToken cancellationToken);

    /// <summary>The lines waiting for a person across all accounts, for the start page; null while the Mandant has imported none.</summary>
    Task<Wartend?> WartendAsync(CancellationToken cancellationToken);
}
