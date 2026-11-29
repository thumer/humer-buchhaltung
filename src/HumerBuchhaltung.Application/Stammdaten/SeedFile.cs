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
