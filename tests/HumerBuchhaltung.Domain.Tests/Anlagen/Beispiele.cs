using System.Globalization;
using HumerBuchhaltung.Domain.Anlagen;

namespace HumerBuchhaltung.Domain.Tests.Anlagen;

/// <summary>
/// Fictitious Wirtschaftsgüter of a small photovoltaic business, built like a real asset register:
/// a few plants, a battery, costs that do not divide evenly by the useful life.
/// </summary>
internal static class Beispiele
{
    /// <summary>Put into operation in spring, 15 years: full first year.</summary>
    public static AbschreibungInput DachSued(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(18_437.50m, new DateOnly(2019, 4, 14), 15, bestand, abgang);

    /// <summary>Put into operation in November, 15 years: half first year.</summary>
    public static AbschreibungInput Carport(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(9_871.15m, new DateOnly(2020, 11, 20), 15, bestand, abgang);

    /// <summary>Put into operation in September, 13 years.</summary>
    public static AbschreibungInput Scheune(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(12_345.67m, new DateOnly(2021, 9, 3), 13, bestand, abgang);

    /// <summary>A battery put into operation on 1 July, 9 years: exactly six months in the first year, so half.</summary>
    public static AbschreibungInput Speicher(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(7_990.00m, new DateOnly(2023, 7, 1), 9, bestand, abgang);

    /// <summary>Put into operation in October, 20 years.</summary>
    public static AbschreibungInput HalleOst(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(24_613.33m, new DateOnly(2024, 10, 15), 20, bestand, abgang);

    /// <summary>A small inverter fully depreciated long before the books were kept here.</summary>
    public static AbschreibungInput Wechselrichter(Anfangsbestand? bestand = null, DateOnly? abgang = null) =>
        new(1_500.00m, new DateOnly(2010, 2, 1), 5, bestand, abgang);

    public static AbschreibungInput Benannt(string name) => name switch
    {
        nameof(DachSued) => DachSued(),
        nameof(Carport) => Carport(),
        nameof(Scheune) => Scheune(),
        nameof(Speicher) => Speicher(),
        nameof(HalleOst) => HalleOst(),
        nameof(Wechselrichter) => Wechselrichter(),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown example."),
    };

    public static decimal Euro(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>The plan as (year, depreciation, accumulated, book value at the end), for comparing whole plans.</summary>
    public static (int Jahr, decimal Abschreibung, decimal Kumuliert, decimal BuchwertEnde)[] Kurz(Abschreibungsplan plan) =>
        [.. plan.Jahre.Select(jahr => (jahr.Jahr, jahr.Abschreibung, jahr.Kumuliert, jahr.BuchwertEnde))];
}
