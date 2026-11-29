namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Geringwertige Wirtschaftsgüter (§ 13 EStG): rule data of a year that the depreciation itself
/// does not need. How a plan is calculated (Halbjahresregel, year of an Abgang) is decided by
/// <see cref="Anlagen.Abschreibungsregeln"/>, which <see cref="Jahresregelwerk.Abschreibung"/> hands out.
/// </summary>
public sealed record GeringwertigeWirtschaftsgueter
{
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
}
