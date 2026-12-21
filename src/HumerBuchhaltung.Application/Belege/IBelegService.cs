using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Belege;

/// <summary>Where a Beleg stands, as the Belegprüfung sees it.</summary>
public enum BelegZustand
{
    /// <summary>Waits for the Belegprüfung: laid to no Buchung and not discarded.</summary>
    Offen,

    /// <summary>Proves a Buchung, or is the PDF of a Lohnzettel (<see cref="BelegInfo.Lohnzettel"/>; then without a Buchung).</summary>
    Zugeordnet,

    /// <summary>Discarded in the Belegprüfung; kept, not booked, can be taken back.</summary>
    Verworfen,
}

/// <summary>Which Belege a list shows.</summary>
public enum BelegFilter
{
    /// <summary>The queue of the Belegprüfung, oldest first.</summary>
    Offen,
    Zugeordnet,
    Verworfen,

    /// <summary>All of them, newest first; for "what was sent lately".</summary>
    Alle,
}

/// <summary>
/// The gist of the last stored recognition of a Beleg (<see cref="IBelegerkennungService"/>), as the Buchung was prepared
/// from it; each part null when it was not read. <see cref="PartnerName"/> is the other side of the business: the
/// Geschäftspartner found (as named in the master data), otherwise what was read of it (the name, with the UID when one
/// was read) – the Aussteller of a bill, the Empfänger of an own invoice. <see cref="Brutto"/> is the total of the prepared positions (negative for a credit of a
/// supplier); null when an amount is missing. <see cref="Art"/> as prepared, Einnahme or Ausgabe.
/// <see cref="GeschaeftspartnerId"/> is the Geschäftspartner found, null when none was.
/// </summary>
public sealed record BelegErkannt(string? PartnerName, string? Belegnummer, DateOnly? Belegdatum, decimal? Brutto, BuchungArt? Art, Guid? GeschaeftspartnerId = null);

/// <summary>
/// The mail a Beleg was fetched with from the mailbox (<see cref="Herkunft.Email"/>): from whom, its subject, when the
/// mailbox received it. Shown with the Beleg; never the text of the mail.
/// </summary>
/// <param name="Zuordnung">How it came to this Mandant: by its folder, by the language model, or by a person.</param>
/// <param name="Hinweis">
/// A sentence to show with the Beleg when the Mandant deserves a look: it was assigned by the language model, or it lay
/// in the folder of this Mandant but looks like a Beleg of another. Null when there is nothing to say.
/// </param>
/// <param name="HinweisMandantId">
/// The other Mandant the sentence means – only when the person asking works in that Mandant too, so that moving can be
/// offered; otherwise null, and the sentence names no Mandant.
/// </param>
public sealed record BelegPostfach(
    string? Absender,
    string? Betreff,
    DateTimeOffset EmpfangenAm,
    Domain.Postfach.PostfachZuordnungsart Zuordnung = Domain.Postfach.PostfachZuordnungsart.Ordner,
    string? Hinweis = null,
    Guid? HinweisMandantId = null);

/// <summary>
/// What the application knows about a stored Beleg. The file itself comes separately. A Beleg that goes only with what wrote
/// it names it, as its Buchung does: <see cref="Jahresuebernahme"/> for the annex of a yearly transfer (Fahrtenliste,
/// Eigenverbrauch), <see cref="Rechnung"/> for the PDF of an issued invoice or Stornorechnung. Such a Beleg is neither laid off
/// nor discarded (<see cref="BelegFailure.AnhangEinerUebernahme"/>, <see cref="BelegFailure.BelegEinerRechnung"/>).
/// <see cref="AufbewahrenBis"/> is set for the Beleg of a Buchung a closed year locks: it stays with it
/// (<see cref="BelegFailure.Festgeschrieben"/>) and is kept at least until that day (§ 132 BAO: seven years from the end of the
/// latest year the Buchung counts in). <see cref="Lohnzettel"/> names the Lohnzettel whose PDF the Beleg is: it is zugeordnet
/// without a Buchung and is neither laid to one, discarded nor deleted while the Lohnzettel names it
/// (<see cref="BelegFailure.BeimLohnzettel"/>). <see cref="Erkannt"/> is what the last stored recognition read, so that
/// lists can tell scans apart; null when it was never read (reading the Beleg never starts a recognition).
/// <see cref="Postfach"/> is the mail a Beleg with the Herkunft <see cref="Herkunft.Email"/> came with. Lists, single
/// reads and the answer to an upload of a file that is there already fill all of these; the answers of a change do not.
/// </summary>
public sealed record BelegInfo(
    Guid Id,
    string? FileName,
    string MediaType,
    long Size,
    string Sha256,
    Herkunft Herkunft,
    DateTimeOffset EingegangenAm,
    BelegZustand Zustand,
    Guid? BuchungId,
    DateTimeOffset? VerworfenAm,
    int Version,
    Buchhaltung.BuchungJahresuebernahme? Jahresuebernahme = null,
    Buchhaltung.BuchungRechnung? Rechnung = null,
    DateOnly? AufbewahrenBis = null,
    Veranlagung.LohnzettelVerweis? Lohnzettel = null,
    BelegErkannt? Erkannt = null,
    BelegPostfach? Postfach = null)
{
    public static BelegInfo From(Beleg beleg)
    {
        ArgumentNullException.ThrowIfNull(beleg);
        var zustand = beleg.BuchungId is not null ? BelegZustand.Zugeordnet
            : beleg.VerworfenAm is not null ? BelegZustand.Verworfen
            : BelegZustand.Offen;
        return new BelegInfo(
            beleg.Id, beleg.FileName, beleg.MediaType, beleg.Size, beleg.Sha256, beleg.Herkunft, beleg.EingegangenAm, zustand, beleg.BuchungId, beleg.VerworfenAm, beleg.Version);
    }
}

/// <summary>
/// One file to keep as a Beleg. <paramref name="Content"/> is read once, to its end, while the
/// call runs; the name is only shown later, never used to decide anything.
/// </summary>
public sealed record BelegUpload(Stream Content, string? FileName, Herkunft Herkunft, Guid? BuchungId);

public enum BelegFailure
{
    NotFound,

    /// <summary>The Buchung named does not exist in the open Mandant.</summary>
    BuchungNotFound,

    /// <summary>The Beleg is discarded; it has to be taken back first.</summary>
    Discarded,

    /// <summary>The Beleg proves another Buchung already.</summary>
    LinkedToOther,

    /// <summary>The Beleg proves a Buchung and cannot be discarded.</summary>
    Linked,

    /// <summary>The Beleg is not discarded; there is nothing to take back.</summary>
    NotDiscarded,

    /// <summary>Someone else changed the Beleg at the same moment; reload and try again.</summary>
    Conflict,

    /// <summary>The file was refused; see <see cref="BelegUploadResult.Problem"/>.</summary>
    Refused,

    /// <summary>The content is a HEIC photo, recognised but not kept (see <see cref="BelegFiles"/>).</summary>
    NotDisplayable,

    /// <summary>The origin given is not one an upload can have (only Upload and Foto).</summary>
    InvalidHerkunft,

    /// <summary>
    /// The Beleg is the annex a yearly transfer wrote for its Buchung (<see cref="BelegResult.Jahresuebernahme"/> names it):
    /// it is laid off or discarded only by taking the transfer back.
    /// </summary>
    AnhangEinerUebernahme,

    /// <summary>The application wrote the Beleg itself (Fahrtenliste, Eigenverbrauch, invoices); it is never deleted.</summary>
    Erzeugt,

    /// <summary>The Beleg proves a confirmed Buchung; it documents the books and is kept.</summary>
    BelegtBuchung,

    /// <summary>
    /// The Beleg once proved a Buchung that is reported or festgeschrieben now, or was reported once (changed or deleted
    /// since); it is kept, though laid off since.
    /// </summary>
    BelegteGemeldeteBuchung,

    /// <summary>The Beleg goes with a Vorschlag that is not one of the recognition; that Vorschlag has to be rejected first.</summary>
    GehoertZuVorschlag,

    /// <summary>The Beleg goes with the Vorschlag the recognition made of it alone; deleting it rejects that Vorschlag too, only on request.</summary>
    VorschlagDerErkennung,

    /// <summary>A recognition of this Mandant runs right now; the Beleg is deleted afterwards.</summary>
    ErkennungLaeuft,

    /// <summary>The Beleg proves an electricity bill of an Eigenverbrauch year; it stays until it is taken out of that line.</summary>
    BeimEigenverbrauch,

    /// <summary>The Vorschlag that would go with the Beleg is referred to (a Storno or a Wirtschaftsgut), so it cannot be rejected.</summary>
    VorschlagInVerwendung,

    /// <summary>The Beleg is the PDF of an issued invoice or Stornorechnung: it proves the invoice and stays with its Buchung.</summary>
    BelegEinerRechnung,

    /// <summary>The Beleg proves (or once proved) a Buchung a closed year locks (S1-14): it stays with it and is kept.</summary>
    Festgeschrieben,

    /// <summary>
    /// The Beleg is the PDF of a Lohnzettel: it is zugeordnet there and stays until it is taken out of that Lohnzettel. Until
    /// then it is neither laid to a Buchung, laid off, discarded nor deleted.
    /// </summary>
    BeimLohnzettel,
}

public sealed record BelegResult(BelegInfo? Beleg, BelegFailure? Failure, Buchhaltung.BuchungJahresuebernahme? Jahresuebernahme = null)
{
    public static BelegResult Ok(Beleg beleg) => new(BelegInfo.From(beleg), null);

    public static BelegResult Failed(BelegFailure failure) => new(null, failure);
}

/// <summary>
/// The outcome of an upload. <see cref="Duplicate"/> says that the same file (the same SHA-256)
/// was there already in this Mandant: nothing new was stored, <see cref="Beleg"/> is the existing
/// one, in whatever state it is, discarded included.
/// </summary>
public sealed record BelegUploadResult(BelegInfo? Beleg, bool Duplicate, BelegFailure? Failure, UploadProblem? Problem)
{
    public static BelegUploadResult Stored(Beleg beleg) => new(BelegInfo.From(beleg), false, null, null);

    public static BelegUploadResult Existing(Beleg beleg) => new(BelegInfo.From(beleg), true, null, null);

    public static BelegUploadResult Failed(BelegFailure failure) => new(null, false, failure, null);

    public static BelegUploadResult Refused(UploadProblem problem) => new(null, false, BelegFailure.Refused, problem);
}

/// <summary>A stored file opened for reading; the caller disposes <see cref="Content"/>.</summary>
public sealed record BelegFile(BelegInfo Beleg, Stream Content);

/// <summary>
/// What is known of a Buchung about to be entered for a Beleg. Every field is optional; without a total there is no hint
/// (the rule <see cref="Geschaeftsfall"/> needs the same amount).
/// </summary>
/// <param name="Brutto">The total of all Positionen, as on the Beleg.</param>
/// <param name="Art">When given, the amount matches only a Buchung of the same kind.</param>
/// <param name="ExceptBuchungId">The Buchung being edited, which is no duplicate of itself.</param>
/// <param name="Zahlungsdatum">The day of payment when it is paid.</param>
/// <param name="HatBeleg">It is entered with its Beleg (the Belegprüfung).</param>
/// <param name="HatBankzeile">It is entered for a bank line.</param>
public sealed record DuplicateHintQuery(
    Guid? GeschaeftspartnerId,
    string? Belegnummer,
    DateOnly? Belegdatum,
    decimal? Brutto,
    BuchungArt? Art,
    Guid? ExceptBuchungId,
    DateOnly? Zahlungsdatum = null,
    bool HatBeleg = false,
    bool HatBankzeile = false);

public enum DuplicateHintReason
{
    /// <summary>Same Belegnummer (as a person reads it) and the same amount: most likely the same document.</summary>
    SamePartnerAndBelegnummer,

    /// <summary>The same amount, and dates, partner or payment that fit: possibly the same business case entered differently.</summary>
    SameAmountAndDate,
}

/// <summary>
/// An existing Buchung that may stand for the same business case, by the rule <see cref="Geschaeftsfall"/> (possible at least).
/// A hint; saving refuses only what the rule calls likely or sure (<see cref="Staerke"/>). <see cref="Reasons"/> is the coarse
/// reason earlier screens read, <see cref="Gruende"/> each reason of the rule with its sentence.
/// </summary>
public sealed record DuplicateHint(
    Guid BuchungId,
    IReadOnlyList<DuplicateHintReason> Reasons,
    BuchungArt Art,
    BuchungStatus Status,
    Guid GeschaeftspartnerId,
    string Belegnummer,
    DateOnly Belegdatum,
    decimal Brutto,
    GeschaeftsfallStaerke Staerke = GeschaeftsfallStaerke.Moeglich,
    IReadOnlyList<Buchhaltung.DoppeltGrund>? Gruende = null,
    string? PartnerName = null,
    DateOnly? Zahlungsdatum = null,
    bool HatBeleg = false,
    bool HatBankzeile = false);

/// <summary>
/// The Belege of the Mandant open in the current request: storing an uploaded file, listing,
/// showing, laying to a Buchung, discarding. Files are written once and never deleted; a
/// discarded Beleg stays with its file.
/// </summary>
public interface IBelegService
{
    /// <summary>The most a list returns in one answer.</summary>
    public const int MaxListSize = 500;

    /// <summary>The <see cref="Beleg.Urheber"/> of a Beleg fetched from the mailbox.</summary>
    public const string PostfachUrheber = "Postfach";

    /// <summary>
    /// Checks the file by its content, stores it and records it. The same file again (same
    /// SHA-256 in this Mandant) stores nothing and answers with the existing Beleg. With a
    /// <see cref="BelegUpload.BuchungId"/> the new Beleg is laid to that Buchung at once; so is an
    /// existing one that waits for the Belegprüfung, never one that is discarded or proves another Buchung.
    /// </summary>
    Task<BelegUploadResult> UploadAsync(BelegUpload upload, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a document the application wrote itself (the annex of a yearly transfer) with the Herkunft
    /// <see cref="Herkunft.Erzeugt"/> and lays it to <paramref name="buchungId"/>. Never reachable from an upload. The
    /// content must differ from every stored file (for example by an identifier in its properties); otherwise the existing
    /// Beleg is answered and nothing is laid.
    /// </summary>
    Task<BelegUploadResult> ErzeugtAblegenAsync(Stream content, string fileName, Guid buchungId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores an attachment fetched from the mailbox of the open Mandant exactly as an uploaded file (checked by its content,
    /// the same file again stores nothing and answers with the existing Beleg), with the Herkunft <see cref="Herkunft.Email"/>
    /// and the Urheber <see cref="PostfachUrheber"/>. Never reachable from an upload. <paramref name="eingegangenAm"/>: when
    /// it arrived, null for now (a Beleg moved from another Mandant keeps its time).
    /// </summary>
    Task<BelegUploadResult> AusPostfachAblegenAsync(Stream content, string? fileName, DateTimeOffset? eingegangenAm, CancellationToken cancellationToken);

    /// <summary>Belege by state (see <see cref="BelegFilter"/>), or those of one Buchung in the order they arrived.</summary>
    Task<IReadOnlyList<BelegInfo>> ListAsync(BelegFilter filter, Guid? buchungId, int take, CancellationToken cancellationToken);

    Task<BelegInfo?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Null when there is no such Beleg in the open Mandant.</summary>
    Task<BelegFile?> OpenFileAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Lays the Beleg to a Buchung of the open Mandant, also to a reported one.</summary>
    Task<BelegResult> LinkAsync(Guid id, Guid buchungId, CancellationToken cancellationToken);

    /// <summary>Takes the Beleg off its Buchung; it waits for the Belegprüfung again.</summary>
    Task<BelegResult> UnlinkAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Marks the Beleg as not to be booked. The file stays stored.</summary>
    Task<BelegResult> DiscardAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Takes a discard back; the Beleg waits for the Belegprüfung again.</summary>
    Task<BelegResult> RestoreAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a Beleg for good: its row, its stored file, its kept recognition result. Only a Beleg that
    /// never documented the books – it waits in the Belegprüfung, is discarded, or goes only with the
    /// Vorschlag the recognition made of it (then <paramref name="mitVorschlag"/> rejects that Vorschlag in
    /// the same step). Never the PDF of an invoice, a Beleg the application wrote, one an Eigenverbrauch year
    /// names for an electricity bill, the PDF of a Lohnzettel, one of a confirmed Buchung, or one that once proved a Buchung reported
    /// or festgeschrieben since. The change log keeps that it was deleted, with
    /// its technical name and checksum. Answers with the Beleg as it was.
    /// </summary>
    Task<BelegResult> DeleteAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <see cref="DeleteAsync"/> would delete the Beleg for good right now, by the same checks, without deleting
    /// anything: null when it would, otherwise its refusal (<see cref="BelegFailure.NotFound"/> included). A recognition
    /// running at that moment is not looked at; the delete itself still waits for it.
    /// </summary>
    Task<BelegFailure?> LoeschbarAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken);

    /// <summary>
    /// Existing Buchungen, Vorschläge included, that may stand for the same business case (requirement C-06), by the rule
    /// <see cref="Geschaeftsfall"/>, best first. Stornos and Buchungen cancelled by one are left out, because booking a
    /// document anew after a Storno is right.
    /// </summary>
    Task<IReadOnlyList<DuplicateHint>> FindDuplicateHintsAsync(DuplicateHintQuery query, CancellationToken cancellationToken);
}
