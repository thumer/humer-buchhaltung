using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Stammdaten;

// The shape of a seed file: whole Mandanten with their master data, written by hand as JSON.
// Records refer to each other by keys that only mean something inside the file.

/// <summary>A record with a key other records of the same Mandant can refer to.</summary>
public sealed record SeedItem<TData>(string? Key, TData? Data);

public sealed record SeedAnteil(string? Person, decimal? SharePercent);

public sealed record SeedVerteilung(DateOnly? ValidFrom, IReadOnlyList<SeedAnteil>? Anteile);

public sealed record SeedPartner(string? DefaultKategorie, GeschaeftspartnerData? Data);

public sealed record SeedAnlage(string? Key, string? Standort, TechnischeAnlageData? Data);

public sealed record SeedZaehlpunkt(string? Standort, string? Anlage, ZaehlpunktData? Data);

public sealed record SeedMandant(
    string? Name,
    MandantType? Type,
    IReadOnlyList<string>? Users,
    MandantStammdatenData? Stammdaten,
    IReadOnlyList<SeedItem<PersonData>>? Personen,
    IReadOnlyList<SeedVerteilung>? Verteilungen,
    IReadOnlyList<SteuerprofilData>? Steuerprofile,
    IReadOnlyList<BankkontoData>? Bankkonten,
    IReadOnlyList<SeedItem<KategorieData>>? Kategorien,
    IReadOnlyList<SeedPartner>? Geschaeftspartner,
    IReadOnlyList<SeedItem<StandortData>>? Standorte,
    IReadOnlyList<SeedAnlage>? Anlagen,
    IReadOnlyList<SeedZaehlpunkt>? Zaehlpunkte);

public sealed record SeedFile(IReadOnlyList<SeedMandant>? Mandanten);

public enum ImportOutcome
{
    /// <summary>Created with all its master data (in a trial run: would be created).</summary>
    Created,

    /// <summary>A Mandant with this name exists already and was left untouched.</summary>
    Skipped,

    /// <summary>Has errors; because of them nothing of the whole file was stored.</summary>
    Invalid,
}

/// <summary>Where in the file something is wrong, for example "personen[1].lastName".</summary>
public sealed record ImportError(string Path, FieldErrorCode Code, int? Limit = null);

public sealed record ImportedMandant(
    string Name,
    ImportOutcome Outcome,
    int Records,
    IReadOnlyList<string> AssignedUsers,
    IReadOnlyList<string> UnknownUsers,
    IReadOnlyList<ImportError> Errors);

/// <summary>What an import did, or in a trial run would do. With any error nothing at all is stored.</summary>
public sealed record ImportReport(bool TrialRun, bool Stored, IReadOnlyList<ImportedMandant> Mandanten);

/// <summary>
/// Brings whole Mandanten with their master data into the system at once, from a file an
/// administrator uploads. It only ever creates new Mandanten: an existing one is never read
/// or changed, so the import gives an administrator no way into existing data.
/// </summary>
public interface IStammdatenImport
{
    /// <param name="trialRun">Check and report only; store nothing.</param>
    Task<ImportReport> ImportAsync(SeedFile file, bool trialRun, CancellationToken cancellationToken);
}
