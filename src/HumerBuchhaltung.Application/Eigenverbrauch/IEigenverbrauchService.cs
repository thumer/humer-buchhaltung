using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Eigenverbrauch;

/// <summary>A site of the Mandant; <see cref="Hauszaehler"/> when it has a meter for electricity bought (Bezug).</summary>
public sealed record EigenverbrauchStandort(Guid Id, string Name, bool Hauszaehler);

/// <summary>A choice in a list: a Geschäftspartner, a Kategorie.</summary>
public sealed record EigenverbrauchAuswahl(Guid Id, string Name);

/// <summary>A Steuerschlüssel of the year that can carry a taxable Eigenverbrauch: an Einnahme with a rate.</summary>
public sealed record EigenverbrauchSteuerschluessel(string Code, string Label, decimal SatzProzent);

/// <summary>
/// The transfer of a year into the books: when and by whom, the Buchung and the PDF annex (a Beleg of that
/// Buchung). <see cref="Ruecknahme"/> says what taking it back does now (<see cref="Jahresuebernahme.Ruecknahme"/>);
/// <see cref="GemeldetIn"/> names the reported period that holds the Buchung, if one does.
/// </summary>
public sealed record EigenverbrauchUebernahmeView(
    DateTimeOffset UebernommenAm,
    string? UebernommenVon,
    Guid BuchungId,
    string Belegnummer,
    DateOnly? Buchungsdatum,
    Guid? AnhangBelegId,
    UebernahmeRuecknahme Ruecknahme,
    string? GemeldetIn)
{
    /// <summary>Taking back is possible now: deleting a fresh Buchung, or releasing a cancelled one.</summary>
    public bool Zuruecknehmbar => Ruecknahme is UebernahmeRuecknahme.Zuruecknehmen or UebernahmeRuecknahme.Freigeben;
}

/// <summary>
/// The Eigenverbrauch of one year and site as the screen shows it. <see cref="Berechnung"/> carries the
/// quantities with their sources, the invoice lines, the price, the result and the findings; once the year
/// is taken over it is the calculation as taken over. <see cref="Angelegt"/> is false while nothing is stored
/// yet: the settings are then those the year would start with (last year's, else the standard).
/// </summary>
public sealed record EigenverbrauchView(
    int Jahr,
    Guid StandortId,
    string StandortName,
    bool Angelegt,
    int Version,
    EigenverbrauchJahrData Einstellungen,
    EigenverbrauchBerechnung Berechnung,
    string Rundungsregel,
    EigenverbrauchUebernahmeView? Uebernahme,
    IReadOnlyList<EigenverbrauchStandort> Standorte,
    IReadOnlyList<EigenverbrauchAuswahl> Geschaeftspartner,
    IReadOnlyList<EigenverbrauchAuswahl> Kategorien,
    IReadOnlyList<EigenverbrauchSteuerschluessel> Steuerschluessel,
    Guid? VorgeschlagenerPartnerId);

/// <summary>
/// The settings as a person changes them; <see cref="Version"/> is the version of the year read (0 before it is stored).
/// With <see cref="Bewertungsmethode.EigenerWert"/> the value in Cent and its source; saving confirms a value carried over.
/// </summary>
public sealed record EigenverbrauchEinstellungenEingabe(
    Bewertungsmethode? Methode,
    decimal? EigenerWertCent,
    string? EigenerWertQuelle,
    Preisbestandteile? Preisbestandteile,
    string? PreisbestandteileBegruendung,
    EigenverbrauchUmsatzsteuer? Umsatzsteuer,
    string? Steuerschluessel,
    string? UmsatzsteuerBegruendung,
    string? Note,
    int? Version)
{
    public EigenverbrauchJahrData ToData() =>
        new(Methode, EigenerWertCent, EigenerWertQuelle, Preisbestandteile, PreisbestandteileBegruendung, Umsatzsteuer, Steuerschluessel, UmsatzsteuerBegruendung, Note);
}

/// <summary>A source of a quantity as a person enters or changes it, with the version of the year read.</summary>
public sealed record EigenverbrauchQuelleEingabe(
    EigenverbrauchMenge? Menge,
    EigenverbrauchQuellenArt? Art,
    decimal? Kwh,
    decimal? ZaehlerstandBeginn,
    decimal? ZaehlerstandEnde,
    DateOnly? Von,
    DateOnly? Bis,
    string? Note,
    int? Version)
{
    public EigenverbrauchQuelleData ToData() => new(Menge, Art, Kwh, ZaehlerstandBeginn, ZaehlerstandEnde, Von, Bis, Note);
}

/// <summary>An invoice of the supplier as a person enters or changes it, with the version of the year read.</summary>
public sealed record EigenverbrauchRechnungEingabe(
    DateOnly? Von,
    DateOnly? Bis,
    Guid? LieferantId,
    decimal? Kwh,
    decimal? EnergiekostenNetto,
    Guid? BuchungId,
    Guid? BelegId,
    string? Note,
    int? Version)
{
    public EigenverbrauchRechnungszeileData ToData() => new(Von, Bis, LieferantId, Kwh, EnergiekostenNetto, BuchungId, BelegId, Note);
}

/// <summary>
/// Taking the year over. <see cref="KategorieId"/> may be left out when exactly one Kategorie feeds the line
/// „Eigenverbrauch“ in the year; <see cref="GeschaeftspartnerId"/> is the partner of the Buchung (usually the
/// Beteiligten); <see cref="Version"/> is the version of the calculation the person saw.
/// </summary>
public sealed record EigenverbrauchUebernahmeEingabe(Guid? GeschaeftspartnerId, Guid? KategorieId, int? Version);

/// <summary>Choosing a source: only the version of the year read.</summary>
public sealed record EigenverbrauchWahlEingabe(int? Version);

public enum EigenverbrauchFailure
{
    /// <summary>The site, source or invoice line does not exist in the open Mandant.</summary>
    NotFound,

    /// <summary>The input has errors; see <see cref="EigenverbrauchResult.Errors"/>.</summary>
    Invalid,

    /// <summary>Someone else changed the year since it was read.</summary>
    Stale,

    /// <summary>The year is taken over; nothing changes until the transfer is taken back.</summary>
    Uebernommen,

    /// <summary>The year is not taken over; there is nothing to take back.</summary>
    NichtUebernommen,

    /// <summary>Something is missing for a result; see <see cref="EigenverbrauchResult.Fehlt"/>.</summary>
    KeinErgebnis,

    /// <summary>No Kategorie feeds the line „Eigenverbrauch“ in the year.</summary>
    KeineKategorie,

    /// <summary>The Mandant has no Standort.</summary>
    KeinStandort,

    /// <summary>The year has no rule set.</summary>
    KeinRegelwerk,

    /// <summary>The books refused the Buchung or taking it back; see <see cref="EigenverbrauchResult.Buchung"/>.</summary>
    Buchung,

    /// <summary>The annex could not be stored as a Beleg of the Buchung.</summary>
    Anhang,

    /// <summary>The year is closed (S1-14): its Eigenverbrauch and its transfer stay as they are.</summary>
    JahrAbgeschlossen,
}

public sealed record EigenverbrauchResult(
    EigenverbrauchView? Value,
    EigenverbrauchFailure? Failure,
    IReadOnlyList<FieldError> Errors,
    int Jahr,
    BuchungResult? Buchung = null,
    IReadOnlyList<EigenverbrauchFehlt>? Fehlt = null)
{
    public static EigenverbrauchResult Ok(EigenverbrauchView value) => new(value, null, [], value.Jahr);

    public static EigenverbrauchResult Failed(EigenverbrauchFailure failure, int jahr) => new(null, failure, [], jahr);

    public static EigenverbrauchResult Invalid(IReadOnlyList<FieldError> errors, int jahr) => new(null, EigenverbrauchFailure.Invalid, errors, jahr);

    public static EigenverbrauchResult Refused(BuchungResult buchung, int jahr) => new(null, EigenverbrauchFailure.Buchung, [], jahr, buchung);

    public static EigenverbrauchResult Unvollstaendig(IReadOnlyList<EigenverbrauchFehlt> fehlt, int jahr) => new(null, EigenverbrauchFailure.KeinErgebnis, [], jahr, Fehlt: fehlt);
}

/// <summary>
/// The Eigenverbrauch of the Mandant open in the current request, per year and site: settings, sources of the
/// quantities, the supplier's invoices, the calculation with its findings, and the transfer into the books as one
/// Einnahme with the calculation as a PDF annex. A year is stored on its first change; every change names the
/// version of the year it is based on.
/// </summary>
public interface IEigenverbrauchService
{
    /// <summary>The year of a site; without <paramref name="standortId"/> the site with the house meter. Null for a year outside 2000 to 2100.</summary>
    Task<EigenverbrauchResult?> GetAsync(int jahr, Guid? standortId, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> ChangeEinstellungenAsync(int jahr, Guid standortId, EigenverbrauchEinstellungenEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>The first source of a quantity is chosen by itself.</summary>
    Task<EigenverbrauchResult> AddQuelleAsync(int jahr, Guid standortId, EigenverbrauchQuelleEingabe eingabe, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> ChangeQuelleAsync(int jahr, Guid standortId, Guid quelleId, EigenverbrauchQuelleEingabe eingabe, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> RemoveQuelleAsync(int jahr, Guid standortId, Guid quelleId, int? version, CancellationToken cancellationToken);

    /// <summary>Makes the source the valid figure of its quantity.</summary>
    Task<EigenverbrauchResult> WaehleQuelleAsync(int jahr, Guid standortId, Guid quelleId, int? version, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> AddRechnungAsync(int jahr, Guid standortId, EigenverbrauchRechnungEingabe eingabe, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> ChangeRechnungAsync(int jahr, Guid standortId, Guid zeileId, EigenverbrauchRechnungEingabe eingabe, CancellationToken cancellationToken);

    Task<EigenverbrauchResult> RemoveRechnungAsync(int jahr, Guid standortId, Guid zeileId, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the year over in one transaction: the Einnahme through the books, confirmed by the signed-in
    /// person, the PDF annex as its Beleg, the result and the snapshot. Refused a second time, while
    /// something is missing for a result, and when the version is not the one stored.
    /// </summary>
    Task<EigenverbrauchResult> UebernehmenAsync(int jahr, Guid standortId, EigenverbrauchUebernahmeEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the transfer back with its Buchung while the books still allow it. The annex is taken off the
    /// Buchung and discarded: kept with its file in the Belege, no longer the proof of anything.
    /// </summary>
    Task<EigenverbrauchResult> UebernahmeZuruecknehmenAsync(int jahr, Guid standortId, CancellationToken cancellationToken);
}
