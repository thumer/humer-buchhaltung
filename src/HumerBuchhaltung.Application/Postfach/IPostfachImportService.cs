using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// A folder the mails of the open Mandant are fetched from. <see cref="Hinweis"/>: a sentence when it cannot be read;
/// <see cref="Gemeinsam"/>: a folder several Mandanten share, whose attachments are assigned per document.
/// </summary>
public sealed record PostfachOrdnerStand(Guid Id, string Konto, string Pfad, DateOnly AbholenAb, DateTimeOffset? LetzterAbrufAm, string? Hinweis, bool Gemeinsam = false);

/// <summary>
/// One attachment of a fetched mail. <see cref="Text"/> is the sentence for the page („Als Beleg übernommen.“, „Kein Beleg:
/// Allgemeine Geschäftsbedingungen.“) – a fixed sentence per outcome, never words of a language model.
/// <see cref="BelegId"/> only while that Beleg exists; <see cref="KannUebernommenWerden"/>: a person can take it over anyway.
/// </summary>
public sealed record PostfachAnhangView(
    Guid Id,
    int Nr,
    string? Dateiname,
    long Groesse,
    PostfachAnhangErgebnis Ergebnis,
    string Text,
    Guid? BelegId,
    bool KannUebernommenWerden);

/// <summary>
/// A fetched mail. <see cref="Hinweis"/>: a sentence about the mail as a whole („Ohne Anhang.“);
/// <see cref="ZuKlaeren"/>: something of it was not taken over and nobody ticked it off yet.
/// </summary>
public sealed record PostfachNachrichtView(
    Guid Id,
    DateTimeOffset EmpfangenAm,
    string? Absender,
    string? Betreff,
    DateTimeOffset AbgeholtAm,
    bool Erledigt,
    bool ZuKlaeren,
    string? Hinweis,
    IReadOnlyList<PostfachAnhangView> Anhaenge);

/// <summary>A Mandant an attachment of a shared folder can be assigned to.</summary>
public sealed record PostfachMandantWahl(Guid MandantId, string Name);

/// <summary>
/// An attachment of a shared folder that waits for a person to choose its Mandant (or to say it is no Beleg). <see cref="Text"/>
/// is a fixed sentence per kind („Vermutlich eine Rechnung – die Firma ist nicht sicher.“), never words of the model;
/// <see cref="VorschlagMandantId"/>: the Mandant the model named without the document confirming it; <see cref="Mandanten"/>:
/// the Mandanten of the shared folder in the administrator's order. Its file is not stored; it is fetched for a look.
/// </summary>
public sealed record PostfachZuordnungView(
    Guid Id,
    DateTimeOffset EmpfangenAm,
    string? Absender,
    string? Betreff,
    string? Dateiname,
    long Groesse,
    string Text,
    Guid? VorschlagMandantId,
    IReadOnlyList<PostfachMandantWahl> Mandanten);

/// <summary>The Beleg an attachment of a shared folder became in the chosen Mandant.</summary>
public sealed record PostfachZugeordnet(Guid MandantId, Guid BelegId);

/// <summary>The body of „Zuordnen“: the Mandant a person chose.</summary>
public sealed record PostfachZuordnen(Guid MandantId);

/// <summary>
/// The file of an attachment that waits to be assigned, fetched from the mailbox for a look and checked by its content; it is
/// never stored. Whoever gets it disposes <see cref="Content"/>.
/// </summary>
public sealed record PostfachZuordnungDatei(Stream Content, string MediaType, string? FileName, string Sha256);

/// <summary>
/// What „Aus dem Postfach“ shows for the open Mandant. <see cref="Eingerichtet"/>: a folder of its own or a shared one is
/// assigned (without one the section is not shown). <see cref="ZuKlaeren"/>: mails with something not taken over, the
/// oldest first; <see cref="ZuletztAbgeholt"/>: the last mails fetched, the newest first. <see cref="ErkennungAusstehend"/>:
/// Belege the recognition has not read yet; <see cref="Hinweis"/>: a sentence when something needs attention (the mailbox
/// has to be connected again, nothing can be judged, the monthly limit of recognitions is reached).
/// <see cref="Zuordnen"/>: attachments of the shared folders of this Mandant that wait for a person and that this person may
/// decide, the oldest first; <see cref="ZuordnenVerborgen"/>: how many more wait that only someone working in every Mandant
/// of their folder may see – a number, nothing of them.
/// </summary>
public sealed record PostfachUebersicht(
    bool Eingerichtet,
    IReadOnlyList<PostfachOrdnerStand> Ordner,
    IReadOnlyList<PostfachNachrichtView> ZuKlaeren,
    IReadOnlyList<PostfachNachrichtView> ZuletztAbgeholt,
    int ErkennungAusstehend,
    string? Hinweis,
    IReadOnlyList<PostfachZuordnungView> Zuordnen,
    int ZuordnenVerborgen);

/// <summary>
/// What one fetch did, with the sentence for the page („2 Belege aus 3 E-Mails übernommen.“, „Nichts Neues.“).
/// <see cref="Weitere"/>: more mails wait than one run takes; the next run continues. Counts only what concerns the open
/// Mandant; <see cref="Zuzuordnen"/>: attachments of a shared folder this run left waiting for a person.
/// </summary>
public sealed record PostfachAbholErgebnis(int Nachrichten, int Belege, int NichtUebernommen, bool Weitere, string Text, string? Hinweis, int Zuzuordnen = 0);

/// <summary>Where a Beleg from the mailbox goes; <see cref="Version"/> as the page read it, <see cref="MitVorschlag"/> rejects the Vorschlag the recognition made of it.</summary>
public sealed record PostfachBelegVerschieben(Guid ZielMandantId, int Version, bool MitVorschlag);

/// <summary>The Beleg as it lies in the other Mandant now.</summary>
public sealed record PostfachVerschoben(Guid ZielMandantId, Guid BelegId);

public enum PostfachImportFailure
{
    NotFound,

    /// <summary>No folder is assigned to this Mandant.</summary>
    KeinOrdner,

    /// <summary>A fetch for this Mandant is running; one at a time.</summary>
    LaeuftGerade,

    /// <summary>The mailbox has to be connected again by an administrator.</summary>
    PostfachGestoert,

    /// <summary>The mailbox did not answer; try again later.</summary>
    NichtErreichbar,

    /// <summary>The mail or the attachment is no longer in the mailbox.</summary>
    NichtMehrVorhanden,

    /// <summary>The attachment cannot be taken over: it is a Beleg already, or not a file the application stores.</summary>
    NichtUebernehmbar,

    /// <summary>Only a Beleg that came from the mailbox is moved.</summary>
    KeinPostfachBeleg,

    /// <summary>The Beleg cannot leave this Mandant any more; <see cref="PostfachImportResult{T}.Problem"/> says why.</summary>
    NichtVerschiebbar,

    /// <summary>The Vorschlag the recognition made of the Beleg would go with it; ask the person first.</summary>
    VorschlagDerErkennung,

    /// <summary>The other Mandant does not exist for this person, or is this one.</summary>
    ZielNichtGefunden,

    /// <summary>Changed meanwhile; read again.</summary>
    Conflict,

    /// <summary>A person decided about the attachment of the shared folder already.</summary>
    SchonEntschieden,
}

/// <summary><see cref="Problem"/>: the sentence for the person; the default per failure comes from <see cref="PostfachTexte"/>.</summary>
public sealed record PostfachImportResult<T>(T? Value, PostfachImportFailure? Failure = null, string? Problem = null)
{
    public bool Succeeded => Failure is null;

    public static PostfachImportResult<T> Ok(T value) => new(value);

    public static PostfachImportResult<T> Failed(PostfachImportFailure failure, string? problem = null) => new(default, failure, problem);
}

/// <summary>
/// The Postfachimport of the Mandant open in the current request: fetching what arrived in its folders, and what a person
/// decides about it. Every attachment is checked by its content, stored once and becomes a Beleg „noch nicht gebucht“ with
/// the Herkunft <see cref="Herkunft.Email"/>, exactly like an uploaded one; the Belegerkennung then hands in a Vorschlag.
/// Nothing is ever booked here, and nothing is changed in the mailbox.
/// </summary>
public interface IPostfachImportService
{
    Task<PostfachUebersicht> UebersichtAsync(CancellationToken cancellationToken);

    /// <summary>
    /// How many attachments of the shared folders of the open Mandant wait for a person and may be decided by the person
    /// asking – who works in every Mandant of their folder. It is what the list „Zuordnen“ of <see cref="UebersichtAsync"/>
    /// counts, for the start page; zero for everybody else, who learns nothing of them there.
    /// </summary>
    Task<int> ZuordnenAnzahlAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Fetches what is new in the folders of the open Mandant. A mail fetched before is never fetched again; a file that
    /// is a Beleg of the Mandant already is not stored again. Called by the background run and by „Jetzt abholen“.
    /// </summary>
    Task<PostfachImportResult<PostfachAbholErgebnis>> AbholenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Lets the Belegerkennung read fetched Belege it has not read yet, one after the other, within the monthly limit.
    /// Answers how many were read.
    /// </summary>
    Task<int> ErkennungenNachholenAsync(CancellationToken cancellationToken);

    /// <summary>Ticks a mail off: what was not taken over needs no further look.</summary>
    Task<PostfachImportResult<PostfachNachrichtView>> ErledigtAsync(Guid nachrichtId, CancellationToken cancellationToken);

    /// <summary>Takes over an attachment the pre-check held back: fetches it again and stores it as a Beleg.</summary>
    Task<PostfachImportResult<BelegInfo>> DochUebernehmenAsync(Guid anhangId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a Beleg that came from the mailbox to another Mandant of the same person (the mail lay in the wrong folder).
    /// Only a Beleg that could still be deleted for good, and only into a Mandant the person is assigned to – otherwise the
    /// answer is the same as for a Mandant that does not exist. The file is stored anew there and deleted here.
    /// </summary>
    Task<PostfachImportResult<PostfachVerschoben>> VerschiebenAsync(Guid belegId, PostfachBelegVerschieben eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// A person says the Beleg is right in this Mandant: the hint that it looks like one of another Mandant, or that the
    /// language model assigned it, is not shown any more.
    /// </summary>
    Task<PostfachImportResult<BelegInfo>> HinweisErledigenAsync(Guid belegId, CancellationToken cancellationToken);

    /// <summary>
    /// Assigns an attachment of a shared folder that waits for a person: fetches it from the mailbox again and stores it as a
    /// Beleg of <paramref name="mandantId"/>, a Mandant of that folder. Only for a person working in every Mandant of the
    /// folder, asked through one of them; for anyone else the attachment does not exist. A second attempt after an
    /// interruption completes the first.
    /// </summary>
    Task<PostfachImportResult<PostfachZugeordnet>> ZuordnenAsync(Guid zuordnungId, Guid mandantId, CancellationToken cancellationToken);

    /// <summary>A person found that an attachment of a shared folder is no Beleg; nothing is stored. Same access as <see cref="ZuordnenAsync"/>.</summary>
    Task<PostfachImportResult<bool>> VerwerfenAsync(Guid zuordnungId, CancellationToken cancellationToken);

    /// <summary>The file of an attachment that waits, fetched for a look before deciding and never stored. Same access as <see cref="ZuordnenAsync"/>.</summary>
    Task<PostfachImportResult<PostfachZuordnungDatei>> ZuordnungDateiAsync(Guid zuordnungId, CancellationToken cancellationToken);
}
