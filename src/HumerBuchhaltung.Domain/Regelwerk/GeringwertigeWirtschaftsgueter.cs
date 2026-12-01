namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Geringwertige Wirtschaftsgüter (§ 13 EStG): rule data of a year that the depreciation itself
/// does not need. How a plan is calculated (Halbjahresregel, year of an Abgang) is decided by
/// <see cref="Anlagen.Abschreibungsregeln"/>, which <see cref="Jahresregelwerk.Abschreibung"/> hands out.
/// </summary>
public sealed record GeringwertigeWirtschaftsgueter
{
    /// <summary>The line of the Einnahmen-Ausgaben-Rechnung for purchases up to the limit, expensed in full.</summary>
    public const string Zeile = "GeringwertigeWirtschaftsgueter";

    /// <summary>
    /// The lines into which the purchase of a Wirtschaftsgut is most easily booked: material, maintenance and the line of
    /// the geringwertige Wirtschaftsgüter itself. An expense above the limit there probably belongs into the Anlagenverzeichnis.
    /// </summary>
    public static IReadOnlySet<string> ZeilenMitAnschaffungen { get; } = new HashSet<string>(StringComparer.Ordinal) { "Material", "Instandhaltung", Zeile };

    public GeringwertigeWirtschaftsgueter(decimal grenze)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(grenze);
        Grenze = grenze;
    }

    /// <summary>
    /// Acquisition costs up to this amount (net, when Vorsteuer is deducted) may be expensed in full
    /// in the year of acquisition instead of being depreciated.
    /// </summary>
    public decimal Grenze { get; }

    /// <summary>Whether a Wirtschaftsgut with these acquisition costs may be expensed in full.</summary>
    public bool IsGeringwertig(decimal anschaffungskosten) => anschaffungskosten <= Grenze;

    /// <summary>
    /// Whether an expense of <paramref name="netto"/> in the line <paramref name="zeile"/> looks like the purchase of a
    /// Wirtschaftsgut above the limit: a line in which purchases are booked, and more than the limit (by amount, so a Storno too).
    /// </summary>
    public bool WirktWieAnlagenkauf(string? zeile, decimal netto) =>
        zeile is not null && ZeilenMitAnschaffungen.Contains(zeile) && Math.Abs(netto) > Grenze;
}
