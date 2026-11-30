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

/// <summary>Another Buchung named where it matters (Storno and original, a duplicate), with the day that decides its period.</summary>
public sealed record BuchungVerweis(Guid Id, string Belegnummer, DateOnly Datum);

/// <summary>
/// A Buchung as the Buchungsliste and the form read it. <see cref="Stichtag"/> is the day that
/// decides period and year by the rule set; while it belongs to no period yet (unpaid under
/// Istbesteuerung) it is the Belegdatum and <see cref="StichtagVorlaeufig"/> says so.
/// <see cref="Gesperrt"/> is true when the Buchung is reported or festgeschrieben, or its period
/// was reported: then it is no longer changed, only cancelled. <see cref="Jahresuebernahme"/> names the
/// yearly transfer that created the Buchung; such a Buchung is changed or taken back only there.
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
    BuchungJahresuebernahme? Jahresuebernahme = null);

/// <summary>A Meldezeitraum with a UVA report: nothing is booked into it or changed in it any more.</summary>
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
/// Reads and writes the Buchungen of the Mandant that is open in the current request. Every
/// Buchung entered here is confirmed by the signed-in person at once (status Geprueft); what
/// lies in a reported period stays as it is, a correction is a Storno.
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
    /// </summary>
    Task<BuchungResult> CreateAsync(BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Enters a Buchung into the reported <paramref name="zeitraum"/> as a Nachtrag: a receipt that
    /// belongs there but was missing from the report. It is confirmed, but reported only with the
    /// Berichtigung of that period; until then it is the difference the UVA shows. Refused when the
    /// Buchung does not fall into that period or the period is not reported.
    /// </summary>
    Task<BuchungResult> CreateNachtragAsync(BuchungEingabe eingabe, Voranmeldungszeitraum zeitraum, CancellationToken cancellationToken);

    /// <summary>Only while the Buchung is Geprueft, no Storno and not in a reported period; refused when <see cref="BuchungEingabe.Version"/> is not the stored one.</summary>
    Task<BuchungResult> UpdateAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Allowed also for a reported Buchung: the Storno lands in its own, open period.</summary>
    Task<BuchungResult> StornoAsync(Guid id, StornoEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Takes a fresh entry back. Refused once locked, in a reported period, or when a Beleg, Storno or Wirtschaftsgut refers to it.</summary>
    Task<BuchungResult> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);
}
