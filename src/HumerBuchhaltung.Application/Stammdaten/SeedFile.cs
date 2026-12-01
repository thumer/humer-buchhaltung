using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Stammdaten;

// The shape of a seed file: whole Mandanten with their master data, written by hand as JSON.
// Records refer to each other by keys that only mean something inside the file. Everything added
// later is optional, so that a file written before keeps meaning exactly what it meant.

/// <summary>A record with a key other records of the same Mandant can refer to.</summary>
public sealed record SeedItem<TData>(string? Key, TData? Data);

public sealed record SeedAnteil(string? Person, decimal? SharePercent);

public sealed record SeedVerteilung(DateOnly? ValidFrom, IReadOnlyList<SeedAnteil>? Anteile);

/// <param name="DefaultKategorie">Key of the Kategorie suggested for new Buchungen, if any.</param>
/// <param name="Data">The partner as in the form.</param>
/// <param name="Key">Optional; needed only when a Vorlage refers to the partner.</param>
public sealed record SeedPartner(string? DefaultKategorie, GeschaeftspartnerData? Data, string? Key = null);

public sealed record SeedAnlage(string? Key, string? Standort, TechnischeAnlageData? Data);

public sealed record SeedZaehlpunkt(string? Standort, string? Anlage, ZaehlpunktData? Data);

/// <summary>An expected recurring Buchung; partner, Kategorie and (optionally) Anlage by their keys in this file.</summary>
public sealed record SeedVorlage(string? Geschaeftspartner, string? Kategorie, string? Anlage, VorlageData? Data);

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
    IReadOnlyList<SeedZaehlpunkt>? Zaehlpunkte,
    IReadOnlyList<SeedVorlage>? Vorlagen = null,
    IReadOnlyList<GsvgAusnahmeData>? GsvgAusnahmen = null);

public sealed record SeedFile(IReadOnlyList<SeedMandant>? Mandanten);
