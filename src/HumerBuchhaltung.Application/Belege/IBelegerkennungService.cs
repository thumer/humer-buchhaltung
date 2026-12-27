using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Belege;

/// <summary>Whether recognition can run, and how many pages it reads at most.</summary>
public sealed record BelegerkennungStatus(bool Verfuegbar, int MaxSeiten);

/// <summary>How sure the recognition is about a value, as the forms show it („sicher erkannt“, „bitte prüfen“).</summary>
public enum ErkennungsSicherheit
{
    Hoch,
    Mittel,
    Niedrig,
}

/// <summary>
/// A field of the prepared Buchung that was read off the document. <see cref="Feld"/> is named as the
/// fields of the Buchung form (<c>partnerId</c>, <c>belegnummer</c>, <c>positionen.0.ust</c>); a few
/// fields only inform (<c>iban</c>, <c>zahlungsreferenz</c>). <see cref="Text"/> is the value as read.
/// </summary>
public sealed record ErkanntesBuchungsfeld(string Feld, string Label, string? Text, ErkennungsSicherheit Sicherheit, double? Konfidenz, ErkannteStelle? Stelle);

/// <summary>A field the Buchung needs or uses that was not found, or found but not matched (<see cref="Gelesen"/>: what was read).</summary>
public sealed record NichtGefundenesFeld(string Feld, string Label, string? Gelesen);

/// <summary>
/// What the mapping rules made of a recognition: the Buchung as far as it is known (unknown parts
/// empty), the fields that were read with their confidence, what was not found, hints for the person,
/// and what is still missing for a Vorschlag in the Eingang (empty: one was handed in).
/// <see cref="NeuerPartner"/>: the Stammdaten read of a partner the Mandant does not have yet, for a person to create.
/// </summary>
public sealed record BelegErkennungVorbereitung(
    BuchungData Buchung,
    IReadOnlyList<ErkanntesBuchungsfeld> Felder,
    IReadOnlyList<NichtGefundenesFeld> NichtGefunden,
    IReadOnlyList<string> Hinweise,
    IReadOnlyList<string> FehltFuerVorschlag,
    PartnerVorschlag? NeuerPartner = null)
{
    public bool Vollstaendig => FehltFuerVorschlag.Count == 0;
}

/// <summary>
/// The last recognition of a Beleg as the Belegprüfung shows it. <see cref="VorschlagId"/> names the
/// Vorschlag handed in to the Eingang; <see cref="VorschlagOffen"/> says whether it still waits there.
/// <see cref="PartnerNachlesen"/>: the result was kept before address and IBAN of a new partner were; reading again gets them.
/// </summary>
public sealed record BelegErkennungView(
    Guid BelegId,
    DateTimeOffset ErkanntAm,
    string Quelle,
    int? Seiten,
    Guid? VorschlagId,
    bool VorschlagOffen,
    BuchungData Buchung,
    IReadOnlyList<ErkanntesBuchungsfeld> Felder,
    IReadOnlyList<NichtGefundenesFeld> NichtGefunden,
    IReadOnlyList<string> Hinweise,
    IReadOnlyList<string> FehltFuerVorschlag,
    PartnerVorschlag? NeuerPartner = null,
    bool PartnerNachlesen = false);

public enum BelegErkennungFehler
{
    NotFound,

    /// <summary>The Beleg is discarded; it has to be taken back first.</summary>
    Discarded,

    /// <summary>The Beleg proves a confirmed Buchung; nothing is recognised for it any more.</summary>
    Gebucht,

    /// <summary>The Beleg goes with a Vorschlag from elsewhere (a takeover); that one is never replaced here.</summary>
    AndererVorschlag,

    /// <summary>The Beleg is the PDF of a Lohnzettel: zugeordnet without a Buchung, so nothing is recognised for one.</summary>
    BeimLohnzettel,

    /// <summary>A Vorschlag of an earlier recognition waits in the Eingang; recognising again replaces it only on request.</summary>
    VorschlagVorhanden,

    /// <summary>The Beleg was read already and its result is kept; reading again is charged again, so only on request.</summary>
    SchonGelesen,

    /// <summary>A recognition of this Mandant is running; one at a time.</summary>
    Laeuft,

    /// <summary>The service delivered nothing; <see cref="BelegErkennungResult.Problem"/> says why.</summary>
    Erkennung,
}

public sealed record BelegErkennungResult(BelegErkennungView? Value, BelegErkennungFehler? Fehler, BelegErkennungProblem? Problem)
{
    public static BelegErkennungResult Ok(BelegErkennungView value) => new(value, null, null);

    public static BelegErkennungResult Failed(BelegErkennungFehler fehler) => new(null, fehler, null);

    public static BelegErkennungResult Failed(BelegErkennungProblem problem) => new(null, BelegErkennungFehler.Erkennung, problem);
}

/// <summary>
/// Recognition of the Belege of the Mandant open in the current request. Reading a Beleg prepares a
/// Buchung by <see cref="BelegerkennungRegeln"/>; when it is complete enough, it is handed in as one
/// Vorschlag (<see cref="Herkunft.Erkennung"/>) through <see cref="IVorschlagService.ProposeAsync"/>,
/// with the Beleg going along. Nothing is ever booked here: a person confirms the Vorschlag in the
/// Eingang, or books the prepared values in the Belegprüfung.
/// </summary>
/// <remarks>
/// One result per Beleg is kept, so a result paid for per page is shown again without reading anew.
/// Recognising a Beleg whose earlier Vorschlag still waits replaces that Vorschlag only on request
/// (<c>ersetzen</c>), never a confirmed Buchung and never a Vorschlag of another origin.
/// </remarks>
public interface IBelegerkennungService
{
    BelegerkennungStatus Status { get; }

    /// <summary>The kept result of the last recognition; null when the Beleg was never recognised (or is not in this Mandant).</summary>
    Task<BelegErkennungView?> GetAsync(Guid belegId, CancellationToken cancellationToken);

    /// <summary>Reads the Beleg, prepares the Buchung and hands in a Vorschlag when it is complete enough.</summary>
    Task<BelegErkennungResult> ErkennenAsync(Guid belegId, bool ersetzen, CancellationToken cancellationToken);
}
