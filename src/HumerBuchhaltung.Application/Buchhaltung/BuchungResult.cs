using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

public enum BuchungFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="BuchungResult.Errors"/> and <see cref="BuchungResult.RuleErrors"/>.</summary>
    Invalid,

    /// <summary>The Buchung, or the period it would land in, is reported; see <see cref="BuchungResult.Sperre"/>.</summary>
    Locked,

    /// <summary>Someone else changed the Buchung since it was read.</summary>
    Stale,

    /// <summary>A Buchung with the same partner and Belegnummer exists; see <see cref="BuchungResult.Dublette"/>.</summary>
    Duplicate,

    /// <summary>The Buchung is cancelled already.</summary>
    AlreadyCancelled,

    /// <summary>The step does not apply to this Buchung (a Storno is not changed or cancelled, a Vorschlag is not changed here).</summary>
    NotPossible,

    /// <summary>A Beleg, a Storno or a Wirtschaftsgut refers to the Buchung, so it cannot be taken back.</summary>
    InUse,

    /// <summary>
    /// The Buchung carries a yearly transfer (see <see cref="BuchungResult.Jahresuebernahme"/>); it is changed or
    /// taken back only there, so that it never differs from what the transfer stored.
    /// </summary>
    AusJahresuebernahme,
}

/// <summary>The functions that take a year over into the books as one Buchung of their own.</summary>
public enum JahresuebernahmeArt
{
    Fahrtenliste,
    Eigenverbrauch,
}

/// <summary>Where a Buchung comes from when a yearly transfer created it: the Fahrtenliste 2026, the Eigenverbrauch 2026.</summary>
public sealed record BuchungJahresuebernahme(JahresuebernahmeArt Art, int Jahr);

/// <summary>A rule of the books an input breaks, beyond the shape of the fields.</summary>
public enum BuchungRule
{
    /// <summary>The Kategorie is for the other Art (an Einnahme with a Kategorie for Ausgaben).</summary>
    KategoriePasstNicht,

    /// <summary>Such costs are not entered at all; <see cref="BuchungRuleError.Hinweis"/> says why.</summary>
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

    /// <summary>A Beleg to take along does not exist in the open Mandant.</summary>
    BelegUnbekannt,

    /// <summary>A Beleg to take along is discarded; it has to be taken back first.</summary>
    BelegVerworfen,

    /// <summary>A Beleg to take along proves another Buchung already.</summary>
    BelegSchonZugeordnet,

    /// <summary>Belege are taken along only when entering; a change lays them one by one.</summary>
    BelegeNurBeimErfassen,
}

/// <summary>
/// One broken rule at one field. <see cref="Name"/> is the name of the Kategorie or the code of the
/// Steuerschlüssel concerned, <see cref="Hinweis"/> the hint of a Kategorie that is not entered,
/// <see cref="Jahr"/> the year of the rule set, <see cref="Art"/> the Art of the Buchung something does not fit.
/// </summary>
public sealed record BuchungRuleError(string Field, BuchungRule Rule, string? Name = null, string? Hinweis = null, int? Jahr = null, BuchungArt? Art = null);

/// <summary>Why a Buchung is locked: its period was reported (<see cref="Zeitraum"/>) or it is reported itself (<see cref="Status"/>). <see cref="Field"/> is the date that put it there.</summary>
public sealed record BuchungSperre(string? Zeitraum, string? Field, BuchungStatus? Status);

public sealed record BuchungResult(
    BuchungView? Value,
    BuchungFailure? Failure,
    IReadOnlyList<FieldError> Errors,
    IReadOnlyList<BuchungRuleError> RuleErrors,
    BuchungSperre? Sperre = null,
    BuchungVerweis? Dublette = null,
    BuchungJahresuebernahme? Jahresuebernahme = null)
{
    public static BuchungResult Ok(BuchungView value) => new(value, null, [], []);

    public static BuchungResult Failed(BuchungFailure failure) => new(null, failure, [], []);

    public static BuchungResult Invalid(IReadOnlyList<FieldError> errors, IReadOnlyList<BuchungRuleError> ruleErrors) =>
        new(null, BuchungFailure.Invalid, errors, ruleErrors);

    public static BuchungResult Locked(BuchungSperre sperre) => new(null, BuchungFailure.Locked, [], [], Sperre: sperre);

    public static BuchungResult Duplicate(BuchungVerweis existing) => new(null, BuchungFailure.Duplicate, [], [], Dublette: existing);

    public static BuchungResult AusJahresuebernahme(BuchungJahresuebernahme herkunft) =>
        new(null, BuchungFailure.AusJahresuebernahme, [], [], Jahresuebernahme: herkunft);
}
