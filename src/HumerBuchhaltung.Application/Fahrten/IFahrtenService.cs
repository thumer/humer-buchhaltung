using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Fahrten;

/// <summary>The rates of the rule set a year is calculated with: euro per km, surcharge per passenger and km, the yearly limit.</summary>
public sealed record KilometergeldSaetze(decimal RatePerKm, decimal MitfahrerSurchargePerKm, int MaxKmPerJahr);

/// <summary>The figures of a year: trips, kilometres driven and with Kilometergeld, the amount and the part the passengers add.</summary>
public sealed record FahrtenSummen(int Anzahl, decimal KmGefahren, decimal KmAngesetzt, decimal KmUeberGrenze, decimal Betrag, decimal MitfahrerZuschlag);

/// <summary>
/// A trip as the Fahrtenliste shows it, with its Kilometergeld by the rule set of its year.
/// <see cref="KmAngesetzt"/> is below <see cref="KmGefahren"/> only where the yearly limit is reached.
/// </summary>
public sealed record FahrtView(
    Guid Id,
    DateOnly Datum,
    Guid? StreckeId,
    string? StreckeName,
    string? Von,
    string? Nach,
    decimal KmEinfach,
    bool HinUndZurueck,
    decimal KmGefahren,
    decimal KmAngesetzt,
    string Zweck,
    Guid FahrerId,
    string FahrerName,
    int Mitfahrer,
    string? MitfahrerNamen,
    string? Note,
    decimal Betrag,
    decimal MitfahrerZuschlag,
    int Version);

/// <summary>
/// The transfer of a year into the books: when and by whom, the Buchung it created and the figures and
/// rates as taken over. <see cref="Zuruecknehmbar"/> says whether it can still be taken back: while the
/// Buchung is neither reported nor in a reported period.
/// </summary>
public sealed record FahrtenUebernahmeView(
    DateTimeOffset UebernommenAm,
    string? UebernommenVon,
    Guid BuchungId,
    string Belegnummer,
    DateOnly? Buchungsdatum,
    FahrtenSummen Summen,
    KilometergeldSaetze Saetze,
    bool Zuruecknehmbar,
    UebernahmeRuecknahme Ruecknahme = UebernahmeRuecknahme.Zuruecknehmen);

/// <summary>A Kategorie that can take the Kilometergeld of a year: an Ausgabe that feeds the line „Reise- und Fahrtspesen“ in that year.</summary>
public sealed record Reisekategorie(Guid Id, string Name);

/// <summary>
/// The Fahrtenliste of one year of the open Mandant: the trips in the order driven, the sums, the
/// rates of the year, and the transfer once there is one. <see cref="Reisekategorien"/> are the
/// Kategorien the transfer can use; <see cref="VorgeschlagenerPartnerId"/> is the Geschäftspartner the
/// transfer proposes (the last year's, or the only one whose usual Kategorie is a travel Kategorie).
/// </summary>
public sealed record FahrtenJahr(
    int Jahr,
    KilometergeldSaetze Saetze,
    IReadOnlyList<FahrtView> Fahrten,
    FahrtenSummen Summen,
    FahrtenUebernahmeView? Uebernahme,
    IReadOnlyList<Reisekategorie> Reisekategorien,
    Guid? VorgeschlagenerPartnerId);

/// <summary>
/// A trip as a person enters or changes it. With <see cref="StreckeId"/>, from, to, kilometres and
/// <see cref="HinUndZurueck"/> come from the route where they are left out. Without
/// <see cref="Mitfahrer"/> nobody rode along. <see cref="Version"/> is the version read and is
/// required for a change.
/// </summary>
public sealed record FahrtEingabe(
    DateOnly? Datum,
    Guid? StreckeId,
    string? Von,
    string? Nach,
    decimal? KmEinfach,
    bool? HinUndZurueck,
    string? Zweck,
    Guid? FahrerId,
    int? Mitfahrer,
    string? MitfahrerNamen,
    string? Note,
    int? Version = null);

/// <summary>
/// Taking a year over into the books. <see cref="KategorieId"/> may be left out when the Mandant has
/// exactly one travel Kategorie for the year; <see cref="Datum"/> defaults to 31.12. of the year.
/// </summary>
public sealed record FahrtenUebernahmeEingabe(Guid? GeschaeftspartnerId, Guid? KategorieId, DateOnly? Datum);

public enum FahrtenFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="FahrtenResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>Someone else changed the trip since it was read.</summary>
    Stale,

    /// <summary>The year is taken over into the books; its trips no longer change. <see cref="FahrtenResult{T}.Jahr"/> names it.</summary>
    Uebernommen,

    /// <summary>The year is not taken over; there is nothing to take back.</summary>
    NichtUebernommen,

    /// <summary>The year has no trips, so there is nothing to take over.</summary>
    KeineFahrten,

    /// <summary>The Mandant has no Kategorie for travel in the year; <see cref="FahrtenResult{T}.Jahr"/> names the year.</summary>
    KeineReisekategorie,

    /// <summary>The year has no rule set, so there are no rates; <see cref="FahrtenResult{T}.Jahr"/> names the year.</summary>
    KeinRegelwerk,

    /// <summary>The books refused the Buchung; see <see cref="FahrtenResult{T}.Buchung"/>.</summary>
    Buchung,

    /// <summary>The Fahrtenliste could not be laid to the Buchung as its Beleg, or not taken off it; nothing changed.</summary>
    Anhang,

    /// <summary>The year (<see cref="FahrtenResult{T}.Jahr"/>) is closed (S1-14): its trips and their transfer stay as they are.</summary>
    JahrAbgeschlossen,
}

public sealed record FahrtenResult<T>(T? Value, FahrtenFailure? Failure, IReadOnlyList<FieldError> Errors, int? Jahr = null, BuchungResult? Buchung = null)
    where T : class
{
    public static FahrtenResult<T> Ok(T value) => new(value, null, []);

    public static FahrtenResult<T> Failed(FahrtenFailure failure, int? jahr = null) => new(null, failure, [], jahr);

    public static FahrtenResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, FahrtenFailure.Invalid, errors);

    public static FahrtenResult<T> Refused(BuchungResult buchung) => new(null, FahrtenFailure.Buchung, [], Buchung: buchung);
}

/// <summary>
/// The Fahrtenliste of the Mandant that is open in the current request: trips per year, their
/// Kilometergeld by the rule set of the year, and the transfer of a year into the books as one
/// expense Buchung. The saved routes are master data (<c>IStammdatenService</c>).
/// </summary>
public interface IFahrtenService
{
    /// <summary>The year's trips and figures; null for a year outside 2000 to 2100, <see cref="FahrtenFailure.KeinRegelwerk"/> for a year without rule set.</summary>
    Task<FahrtenResult<FahrtenJahr>?> GetJahrAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>Refused into a year that is taken over or has no rule set.</summary>
    Task<FahrtenResult<FahrtView>> CreateAsync(FahrtEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Refused when the version is not the stored one, and out of or into a year that is taken over.</summary>
    Task<FahrtenResult<FahrtView>> UpdateAsync(Guid id, FahrtEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Refused in a year that is taken over, and when <paramref name="version"/> is given and not the stored one.</summary>
    Task<FahrtenResult<FahrtView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the year over into the books: one expense Buchung for its Kilometergeld, confirmed by the
    /// signed-in person, the snapshot of the figures, and the Fahrtenliste as a PDF that is the Beleg of
    /// that Buchung – all in one transaction. Refused a second time.
    /// </summary>
    Task<FahrtenResult<FahrtenJahr>> UebernehmenAsync(int jahr, FahrtenUebernahmeEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a transfer back together with its Buchung, as long as the books still allow taking the
    /// Buchung back; the PDF of the Fahrtenliste is laid off the Buchung and discarded (it stays with its file).
    /// </summary>
    Task<FahrtenResult<FahrtenJahr>> UebernahmeZuruecknehmenAsync(int jahr, CancellationToken cancellationToken);
}
