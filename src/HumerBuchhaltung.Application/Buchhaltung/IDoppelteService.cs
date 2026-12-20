using System.Text.Json.Serialization;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>One reason of the rule (<see cref="Geschaeftsfall"/>) with its sentence for the screen.</summary>
public sealed record DoppeltGrund(GeschaeftsfallGrund Grund, string Text);

/// <summary>
/// A Buchung in short form, as a counterpart or one side of a pair: who, which document, how much, whether it is paid and
/// how, its Belege and bank lines, and where it counts (<see cref="Stichtag"/>, <see cref="Zeitraum"/> as the Buchungsliste
/// says). <see cref="Rechnung"/>: the invoice it belongs to. <see cref="Brutto"/> is the total of its positions with their sign. <see cref="Gesperrt"/>: it cannot be
/// changed (<see cref="BuchungView.Gesperrt"/>).
/// </summary>
public sealed record BuchungKurzform(
    Guid Id,
    BuchungArt Art,
    BuchungStatus Status,
    Herkunft Herkunft,
    Guid GeschaeftspartnerId,
    string PartnerName,
    string Belegnummer,
    DateOnly Belegdatum,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    decimal Brutto,
    DateOnly Stichtag,
    string? Zeitraum,
    bool Gesperrt,
    IReadOnlyList<Guid> BelegIds,
    IReadOnlyList<BuchungBankzeile> Bankzeilen,
    BuchungRechnung? Rechnung,
    int Version)
{
    /// <summary>Its document is there: a Beleg, or it is the Buchung of an invoice of the application.</summary>
    public bool HatBeleg => BelegIds.Count > 0 || Rechnung is not null;

    public bool HatBankzeile => Bankzeilen.Count > 0;
}

/// <summary>A Buchung the rule takes for the same business case as what was asked about, with how sure and why.</summary>
public sealed record GeschaeftsfallTreffer(BuchungKurzform Buchung, GeschaeftsfallStaerke Staerke, IReadOnlyList<DoppeltGrund> Gruende);

/// <summary>A waiting Beleg the rule takes for the document of a Buchung, by what its recognition read (<see cref="BelegInfo.Erkannt"/>).</summary>
public sealed record BelegTreffer(BelegInfo Beleg, GeschaeftsfallStaerke Staerke, IReadOnlyList<DoppeltGrund> Gruende);

/// <summary>Which payment the staying Buchung has after merging.</summary>
public enum ZahlungNachZusammenfuehren
{
    /// <summary>Its own, unchanged (also: unpaid when neither was paid).</summary>
    Eigene,

    /// <summary>The payment of the other one: it was unpaid, or only the other's payment is backed by a bank line.</summary>
    Uebernommen,
}

/// <summary>
/// What merging does to the staying Buchung: the Belege and bank lines it receives from the other one, its payment day and
/// way afterwards and where that came from, and the sentence that says which day now counts.
/// </summary>
public sealed record ZusammenfuehrungFolgen(
    IReadOnlyList<Guid> BelegeDazu,
    IReadOnlyList<BuchungBankzeile> BankzeilenDazu,
    DateOnly? Zahlungsdatum,
    Zahlungsweg Zahlungsweg,
    ZahlungNachZusammenfuehren Zahlung,
    string Satz);

/// <summary>Why two Buchungen are not merged; <see cref="ZusammenfuehrungAblehnung.Satz"/> says what works instead.</summary>
public enum ZusammenfuehrungHindernis
{
    /// <summary>The same Buchung twice.</summary>
    Selbe,
    ArtVerschieden,
    BetragVerschieden,

    /// <summary>One is a Vorschlag of the Eingang.</summary>
    Vorschlag,

    /// <summary>One is a Storno or cancelled by one.</summary>
    Storno,

    /// <summary>
    /// One is festgeschrieben. The name is kept so the values stay stable; a reported Buchung alone no longer stops a merge
    /// (docs/AENDERN-STATT-STORNO.md).
    /// </summary>
    Gemeldet,

    /// <summary>One counts in a closed year.</summary>
    JahrAbgeschlossen,

    /// <summary>The one to be deleted is the Buchung of an issued invoice.</summary>
    AusRechnung,

    /// <summary>The staying one is the Buchung of an invoice and unpaid: its payment is confirmed on the invoice.</summary>
    RechnungUnbezahlt,

    /// <summary>One comes from a yearly transfer (Fahrtenliste, Eigenverbrauch).</summary>
    AusJahresuebernahme,

    /// <summary>A Wirtschaftsgut names the one to be deleted.</summary>
    Wirtschaftsgut,

    /// <summary>Both have their own bank lines: two payments.</summary>
    BeideBankzeilen,

    /// <summary>Something else still refers to the one to be deleted.</summary>
    InVerwendung,

    /// <summary>The payment taken over breaks a rule of the books (a reported period, a closed year, the rule set of its year).</summary>
    Zahlung,
}

/// <summary>
/// Merging is not possible, and why, in a sentence that says what works instead. <see cref="Buchung"/> carries the refusal
/// of the books when the payment taken over is refused; the answer then says it in the books' own words.
/// </summary>
public sealed record ZusammenfuehrungAblehnung(ZusammenfuehrungHindernis Grund, string Satz)
{
    [JsonIgnore]
    public BuchungResult? Buchung { get; init; }
}

/// <summary>A decision „ist nicht doppelt“: who took it and when.</summary>
public sealed record NichtDoppeltView(Guid Id, Guid BuchungId, Guid AndereBuchungId, string? EntschiedenVon, DateTimeOffset EntschiedenAm);

/// <summary>
/// Two Buchungen the rule calls likely or sure the same business case. <see cref="Bleibt"/> is the one recommended to stay
/// (the one with the document's data), <see cref="Entfaellt"/> the one merging would delete. <see cref="Folgen"/> says what
/// merging would do, or <see cref="NichtMoeglich"/> why it is not possible (the fixed hindrances; the preview checks the
/// payment against the rules of the books in addition). <see cref="NichtDoppelt"/> is set for a pair a person dismissed.
/// </summary>
public sealed record DoppeltesPaar(
    BuchungKurzform Bleibt,
    BuchungKurzform Entfaellt,
    GeschaeftsfallStaerke Staerke,
    IReadOnlyList<DoppeltGrund> Gruende,
    ZusammenfuehrungFolgen? Folgen,
    ZusammenfuehrungAblehnung? NichtMoeglich,
    NichtDoppeltView? NichtDoppelt = null);

/// <summary>
/// The pairs of a year (at least one side counts in it), most certain first; each Buchung in at most one pair.
/// <see cref="NichtDoppelt"/> are the pairs a person dismissed, to bring them back.
/// </summary>
public sealed record MoeglicheDoppelte(int Jahr, IReadOnlyList<DoppeltesPaar> Paare, IReadOnlyList<DoppeltesPaar> NichtDoppelt);

/// <summary>Merging the Buchung of the address with <see cref="AndereBuchungId"/>, each in the version that was read.</summary>
public sealed record ZusammenfuehrungEingabe(Guid? AndereBuchungId, int? Version, int? AndereVersion);

/// <summary>
/// Both sides as they are and the staying one as it would be (<see cref="Ergebnis"/>: its Belege, bank lines, payment and where
/// it then counts), or the refusal. Nothing is changed.
/// </summary>
public sealed record ZusammenfuehrungVorschau(
    BuchungView Bleibt,
    BuchungView Entfaellt,
    BuchungView? Ergebnis,
    ZusammenfuehrungFolgen? Folgen,
    ZusammenfuehrungAblehnung? Ablehnung);

/// <summary>The staying Buchung after merging, the one that was deleted, and what moved.</summary>
public sealed record Zusammengefuehrt(BuchungView Buchung, BuchungVerweis Entfallen, ZusammenfuehrungFolgen Folgen);

public enum DoppelteFailure
{
    /// <summary>A Buchung or Beleg named is not in the open Mandant (any more).</summary>
    NotFound,

    /// <summary>The input is incomplete; see the field errors.</summary>
    Invalid,

    /// <summary>Someone changed one of the two since they were read.</summary>
    Stale,

    /// <summary>Merging is not possible; see <see cref="ZusammenfuehrungAblehnung"/>.</summary>
    Abgelehnt,
}

public sealed record DoppelteResult<T>(T? Value, DoppelteFailure? Failure, IReadOnlyList<FieldError> Errors, ZusammenfuehrungAblehnung? Ablehnung = null)
    where T : class
{
    public static DoppelteResult<T> Ok(T value) => new(value, null, []);

    public static DoppelteResult<T> Failed(DoppelteFailure failure) => new(null, failure, []);

    public static DoppelteResult<T> Invalid(params FieldError[] errors) => new(null, DoppelteFailure.Invalid, errors);

    public static DoppelteResult<T> Abgelehnt(ZusammenfuehrungAblehnung ablehnung) => new(null, DoppelteFailure.Abgelehnt, [], ablehnung);
}

/// <summary>Two Buchungen a person says are not the same business case.</summary>
public sealed record NichtDoppeltEingabe(Guid? BuchungId, Guid? AndereBuchungId);

/// <summary>
/// Finding and repairing the same business case booked twice (docs/DOPPELTE.md), within the Mandant open in the request, by
/// the one rule <see cref="Geschaeftsfall"/>. Reads by the rule, merges two Buchungen into one without a Storno, and keeps a
/// person's „ist nicht doppelt“.
/// </summary>
public interface IDoppelteService
{
    /// <summary>The most matches a list returns.</summary>
    public const int MaxTreffer = 50;

    /// <summary>
    /// The confirmed Buchungen a Beleg could be the document of, by what its recognition read, best first: Buchungen without a
    /// Beleg before those with one, then by strength. Every year that fits its amount; null when there is no such Beleg.
    /// Empty when the Beleg was never read.
    /// </summary>
    Task<IReadOnlyList<GeschaeftsfallTreffer>?> PassendeBuchungenAsync(Guid belegId, CancellationToken cancellationToken);

    /// <summary>The waiting Belege that could be the document of a Buchung, best first; null when there is no such Buchung.</summary>
    Task<IReadOnlyList<BelegTreffer>?> PassendeBelegeAsync(Guid buchungId, CancellationToken cancellationToken);

    /// <summary>The pairs of the year the rule calls likely or sure; null for a year outside 2000 to 2100.</summary>
    Task<MoeglicheDoppelte?> MoeglicheDoppelteAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>How many pairs <see cref="MoeglicheDoppelteAsync"/> lists for the year (the dismissed ones not counted).</summary>
    Task<int> AnzahlAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>What merging <paramref name="id"/> with the other one would do, or why not. Changes nothing.</summary>
    Task<DoppelteResult<ZusammenfuehrungVorschau>> VorschauAsync(Guid id, ZusammenfuehrungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Makes one Buchung of two: <paramref name="id"/> stays with its content and receives the other's Belege, bank lines and –
    /// where it was unpaid or only the other's payment is backed by a bank line – its payment; the other one is deleted, without
    /// a Storno. One save; both versions are checked.
    /// </summary>
    Task<DoppelteResult<Zusammengefuehrt>> ZusammenfuehrenAsync(Guid id, ZusammenfuehrungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Records that two Buchungen are not the same business case; the same decision again answers the existing one.</summary>
    Task<DoppelteResult<NichtDoppeltView>> NichtDoppeltAsync(NichtDoppeltEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes a decision „ist nicht doppelt“ back; the pair appears again where the rule finds it.</summary>
    Task<DoppelteResult<NichtDoppeltView>> NichtDoppeltZuruecknehmenAsync(Guid id, CancellationToken cancellationToken);
}
