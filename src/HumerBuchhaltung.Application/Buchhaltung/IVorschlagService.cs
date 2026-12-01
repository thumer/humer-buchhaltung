using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// Vorschläge an importer hands in together: one origin and one label for all of them, for example
/// <see cref="Herkunft.Uebernahme"/> and „Übernahme 2026 aus der Tabelle“. The label is kept as the
/// <c>Urheber</c> of each Vorschlag and shown in the Eingang.
/// </summary>
public sealed record VorschlaegeEinreichen(Herkunft Herkunft, string? Bezeichnung, IReadOnlyList<VorschlagEingabe> Vorschlaege)
{
    /// <summary>The most Vorschläge handed in at once; a business year of a small business fits.</summary>
    public const int MaxVorschlaege = 2000;
}

/// <summary>One Vorschlag: the Buchung as prepared, and stored Belege that wait for the Belegprüfung and go along with it.</summary>
public sealed record VorschlagEingabe(BuchungData Buchung, IReadOnlyList<Guid>? BelegIds = null);

/// <summary>What is wrong with the Vorschlag at <see cref="Index"/> of a hand-in; nothing was stored.</summary>
public sealed record VorschlagFehler(int Index, BuchungResult Result);

/// <summary>The IDs of the stored Vorschläge in the order handed in, or what refused the whole hand-in.</summary>
public sealed record VorschlaegeEingereicht(IReadOnlyList<Guid> Ids, IReadOnlyList<FieldError> Errors, IReadOnlyList<VorschlagFehler> Fehler)
{
    public bool Succeeded => Errors.Count == 0 && Fehler.Count == 0;
}

/// <summary>
/// A Vorschlag as the Eingang shows it: the Buchung as prepared (with names, Belege, Stichtag and
/// whether its period is reported), where it came from, when it came in, the Voranmeldungszeitraum it
/// would fall into, existing Buchungen that may be the same document, and what would refuse it now.
/// </summary>
/// <param name="Bezeichnung">The label of the hand-in, for example the name of the takeover.</param>
/// <param name="Zeitraum">„4. Quartal 2026“; null while unpaid under Istbesteuerung or in a year without UVA.</param>
/// <param name="Regelverstoesse">Rules of its year it breaks as it is: confirming it unchanged would be refused for these.</param>
/// <param name="Hinweise">
/// What the importer asks a person to look at before confirming, as sentences (for a takeover: the
/// notes of the workbook row, such as a date outside its quarter or the Storno it belongs to). Kept
/// apart from the Begründung, which is the person's own text and part of the Buchung.
/// </param>
public sealed record VorschlagView(
    BuchungView Buchung,
    string? Bezeichnung,
    DateTimeOffset EingegangenAm,
    string? Zeitraum,
    IReadOnlyList<DuplicateHint> Dubletten,
    IReadOnlyList<BuchungRuleError> Regelverstoesse,
    IReadOnlyList<string>? Hinweise = null);

/// <summary>A Vorschlag or Buchung named with the version that was read.</summary>
public sealed record VorschlagVersion(Guid Id, int? Version);

/// <summary>
/// Confirming one Vorschlag. Without <see cref="Buchung"/> it is booked as proposed; with it, as
/// changed by the person (Belege are not changed here: the Vorschlag keeps its own).
/// <see cref="TrotzdemSpeichern"/> books it although a Buchung with the same partner and Belegnummer exists.
/// </summary>
public sealed record VorschlagBestaetigung(Guid Id, int? Version, BuchungEingabe? Buchung = null, bool TrotzdemSpeichern = false);

/// <summary>A rejected Vorschlag as the client got it back, handed in again to undo the rejection.</summary>
public sealed record VorschlagWiederherstellung(Guid Id, BuchungEingabe? Buchung, IReadOnlyList<Guid>? BelegIds);

/// <summary>What refused one of the Vorschläge or Buchungen of a step; <see cref="Result"/> says why, as for a single Buchung.</summary>
public sealed record VorschlagProblem(Guid Id, BuchungResult Result);

/// <summary>
/// The outcome of a step on several Vorschläge: all of them done (<see cref="Value"/>, one per ID in
/// the order asked), or none, and <see cref="Problems"/> names every one that refused it.
/// </summary>
public sealed record VorschlaegeResult<T>(IReadOnlyList<T> Value, IReadOnlyList<VorschlagProblem> Problems)
{
    public bool Succeeded => Problems.Count == 0;

    public static VorschlaegeResult<T> Ok(IReadOnlyList<T> value) => new(value, []);

    public static VorschlaegeResult<T> Refused(IReadOnlyList<VorschlagProblem> problems) => new([], problems);
}

/// <summary>
/// The Eingang of the Mandant that is open in the current request: Vorschläge prepared by an importer,
/// confirmed or rejected by a person. A Vorschlag counts nowhere (UVA, Einnahmen-Ausgaben-Rechnung,
/// Buchungsliste) until a person confirms it; confirming checks it exactly like a Buchung entered by
/// hand. Every step on several Vorschläge is all-or-nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>What a Vorschlag must have</b> to be stored (checked by <see cref="ProposeAsync"/>): what the
/// database needs of every Buchung – Art, a Geschäftspartner, Belegnummer, Belegdatum, Zahlungsweg and
/// one to 100 Positionen each with Kategorie, a well-formed Steuerschlüssel code and amounts that add up
/// (Netto + Umsatzsteuer = Brutto, at most two decimals) – and the partner, the Kategorien and the
/// Anlage must exist in the Mandant. Left to the confirmation, and shown in the Eingang beforehand
/// (<see cref="VorschlagView.Regelverstoesse"/>): whether Kategorie and Steuerschlüssel fit the Art and
/// exist in the rule set of the year, a Kategorie that is not entered at all, a private share of an
/// Einnahme, a reported period, and the same document booked already.
/// </para>
/// <para>
/// <b>Undo</b> lasts <see cref="UndoWindow"/> and is for the person who did the step: a confirmation
/// is taken back (<see cref="UnconfirmAsync"/>) while nothing refers to the Buchung but its Belege and
/// its period is not reported; a rejection is undone (<see cref="RestoreAsync"/>) by handing the
/// rejected Vorschlag back, which comes back as a Vorschlag with the origin, label and arrival the
/// change log recorded – never as a Buchung.
/// </para>
/// </remarks>
public interface IVorschlagService
{
    /// <summary>The most Vorschläge or Buchungen one step takes.</summary>
    public const int MaxJeSchritt = 500;

    /// <summary>How long confirming and rejecting can be undone, by the person who did it.</summary>
    public static readonly TimeSpan UndoWindow = TimeSpan.FromHours(1);

    /// <summary>
    /// Stores Vorschläge for the Eingang in one transaction: all of them or, when one is refused, none
    /// (<see cref="VorschlaegeEingereicht.Fehler"/> names each by its index). Not for people: an
    /// importer calls this after resolving partners and Kategorien. <see cref="Herkunft.Manuell"/> is
    /// refused – what a person types is entered as a Buchung.
    /// </summary>
    Task<VorschlaegeEingereicht> ProposeAsync(VorschlaegeEinreichen einreichen, CancellationToken cancellationToken);

    /// <summary>Every open Vorschlag of the Mandant, oldest arrival first.</summary>
    Task<IReadOnlyList<VorschlagView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Null when there is no open Vorschlag with this ID (also when it is confirmed meanwhile).</summary>
    Task<VorschlagView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Changes a Vorschlag without confirming it; it stays in the Eingang. Shape and references are checked, the rules on confirming.</summary>
    Task<VorschlagChangeResult> ChangeAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Confirms the Vorschläge as the signed-in person: each becomes a Buchung (Geprueft). All or none.</summary>
    Task<VorschlaegeResult<BuchungView>> ConfirmAsync(IReadOnlyList<VorschlagBestaetigung> bestaetigungen, CancellationToken cancellationToken);

    /// <summary>
    /// Rejects the Vorschläge: each is deleted (the change log keeps it); its Belege return to the
    /// Belegprüfung. Answers with the Vorschläge as they were, to hand back to <see cref="RestoreAsync"/>. All or none.
    /// </summary>
    Task<VorschlaegeResult<VorschlagView>> RejectAsync(IReadOnlyList<VorschlagVersion> vorschlaege, CancellationToken cancellationToken);

    /// <summary>Takes confirmations back (undo): each Buchung becomes the Vorschlag it was. All or none.</summary>
    Task<VorschlaegeResult<VorschlagView>> UnconfirmAsync(IReadOnlyList<VorschlagVersion> buchungen, CancellationToken cancellationToken);

    /// <summary>Undoes a rejection: each Vorschlag comes back under its ID, with its Belege as far as they still wait. All or none.</summary>
    Task<VorschlaegeResult<VorschlagView>> RestoreAsync(IReadOnlyList<VorschlagWiederherstellung> vorschlaege, CancellationToken cancellationToken);
}

/// <summary>The outcome of changing one Vorschlag; refusals as for a Buchung.</summary>
public sealed record VorschlagChangeResult(VorschlagView? Value, BuchungResult? Refusal)
{
    public static VorschlagChangeResult Ok(VorschlagView value) => new(value, null);

    public static VorschlagChangeResult Refused(BuchungResult refusal) => new(null, refusal);
}
