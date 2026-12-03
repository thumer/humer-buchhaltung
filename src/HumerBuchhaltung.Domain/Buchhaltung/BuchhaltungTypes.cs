using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Buchhaltung;

public enum BuchungArt
{
    Einnahme,
    Ausgabe,
}

/// <summary>
/// Where a Buchung stands. Only these steps are possible: Vorschlag → Geprueft (a person
/// confirms), Geprueft → Vorschlag (the confirmation is taken back, while nothing is reported),
/// Geprueft → Gemeldet (part of a reported UVA), Geprueft or Gemeldet → Festgeschrieben (part of a
/// filed annual declaration). Gemeldet and Festgeschrieben are final: such a Buchung is never
/// changed or deleted, a correction is a Storno of its own.
/// </summary>
public enum BuchungStatus
{
    /// <summary>Prepared by an import or an assistant; not yet confirmed by a person, counts nowhere.</summary>
    Vorschlag,

    /// <summary>Confirmed by a person; counts in every evaluation.</summary>
    Geprueft,

    Gemeldet,
    Festgeschrieben,
}

public enum Zahlungsweg
{
    Bank,
    Bar,

    /// <summary>Paid by a partner from private money and owed back by the business.</summary>
    PrivatAusgelegt,

    /// <summary>
    /// No money flows: the partners take something of the business for private use, such as the PV
    /// electricity of the Eigenverbrauch, and its value counts as income. The Zahlungsdatum is the day
    /// the value counts as received – for the yearly Eigenverbrauch the last day of the year – so that it
    /// counts in that year like a paid Einnahme (Zufluss with the Entnahme).
    /// </summary>
    Entnahme,
}

/// <summary>
/// Where a Buchung or a Beleg came from. Stored as text, so that later sources (assistant, MCP)
/// are new members without a change of the schema; who exactly prepared it goes to <c>Urheber</c>.
/// </summary>
public enum Herkunft
{
    /// <summary>Typed in by a person.</summary>
    Manuell,
    Email,
    Bank,
    Upload,
    Foto,

    /// <summary>
    /// Taken over from the records kept before this application, for example the spreadsheets of a
    /// business year; <c>Urheber</c> names the takeover. Always a Vorschlag until a person confirms it.
    /// </summary>
    Uebernahme,

    /// <summary>
    /// Written by the application itself, such as the PDF of the Fahrtenliste or of the Eigenverbrauch that proves the
    /// Buchung of a yearly transfer. Stored as text: a new member, no change of the schema.
    /// </summary>
    Erzeugt,

    /// <summary>
    /// Read off a stored Beleg by the Belegerkennung; <c>Urheber</c> names it. Always a Vorschlag
    /// until a person confirms it.
    /// </summary>
    Erkennung,

    /// <summary>
    /// Proposed by the Assistent in a chat and laid into the Eingang by the person who took over its card; <c>Urheber</c>
    /// names the Assistent. Always a Vorschlag until a person confirms it. Stored as text: a new member, no change of the schema.
    /// </summary>
    Assistent,
}

/// <summary>Who confirmed something and when: the person behind "no Buchung without human confirmation".</summary>
public readonly record struct Confirmation(Guid UserId, DateTimeOffset At);

/// <summary>A record of the books of a Mandant (Buchung, Beleg, Wirtschaftsgut, UVA). The change log names it by its label.</summary>
public interface IBuchhaltungsdaten : IMandantOwned
{
    /// <summary>What a person would call this record, for the change log.</summary>
    string DisplayLabel { get; }
}

/// <summary>
/// A tax key as stored with a Position or Vorlage: its stable code ("USt20", "VSt10", "RC").
/// Here only its shape is checked; whether the code exists in the rule set of the year is up to
/// the service that knows the rule set.
/// </summary>
public static partial class SteuerschluesselCode
{
    public const int MaxLength = 10;

    public static bool IsWellFormed(string? code) => code is { Length: > 0 and <= MaxLength } && Shape().IsMatch(code);

    [GeneratedRegex("^[A-Za-z0-9]+$")]
    private static partial Regex Shape();
}

/// <summary>Why the books refuse a change. The service turns it into an answer (usually 409).</summary>
public enum RuleViolation
{
    /// <summary>The Buchung is reported or festgeschrieben and can no longer be changed or deleted.</summary>
    BuchungLocked,

    /// <summary>The Buchung is not in the status this step starts from.</summary>
    InvalidStatusTransition,

    /// <summary>A Storno carries the negated amounts of its original and is not edited; it can be removed while open.</summary>
    StornoNotEditable,

    /// <summary>A Storno cannot be cancelled again; the Buchung is entered anew if needed.</summary>
    StornoOfStorno,

    /// <summary>A Vorschlag counts nowhere and is rejected instead of cancelled.</summary>
    StornoOfVorschlag,

    /// <summary>The Beleg is discarded; it has to be taken back first.</summary>
    BelegDiscarded,

    /// <summary>The Beleg belongs to another Buchung already, or is still laid to one.</summary>
    BelegLinked,

    /// <summary>The Beleg is not discarded; there is nothing to take back.</summary>
    BelegNotDiscarded,

    /// <summary>The records belong to different Mandanten.</summary>
    OtherMandant,

    /// <summary>The Wirtschaftsgut has left the business already.</summary>
    WirtschaftsgutDisposed,

    /// <summary>The Wirtschaftsgut has not left the business; there is no disposal to take back.</summary>
    WirtschaftsgutNotDisposed,

    /// <summary>The dates of the Buchung do not allow counting it in another year of the Einnahmen-Ausgaben-Rechnung.</summary>
    JahreswechselNichtMoeglich,

    /// <summary>The invoice is issued: it has its number and never changes again; a correction is a Stornorechnung.</summary>
    RechnungAusgestellt,

    /// <summary>The invoice is not in the state this step starts from (not paid, cancelled already, no draft).</summary>
    RechnungFalscherStatus,

    /// <summary>The Vermittlungsfall is settled by an invoice or a credit note; only its note still changes.</summary>
    FallAbgerechnet,

    /// <summary>The Vermittlungsfall has no order yet (still „beraten“) and cannot be settled.</summary>
    FallOhneAuftrag,

    /// <summary>The Einreichung of an Arbeitnehmerveranlagung was taken back already.</summary>
    EinreichungZurueckgenommen,
}

/// <summary>A change the books refuse because a rule forbids it, not because an input is malformed.</summary>
public sealed class RuleViolationException(RuleViolation violation, string message) : InvalidOperationException(message)
{
    public RuleViolation Violation { get; } = violation;
}
