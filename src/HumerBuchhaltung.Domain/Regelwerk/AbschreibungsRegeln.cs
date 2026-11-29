namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// Parameters of the Abschreibung that depend on the year. The arithmetic of a plan belongs to the
/// Anlagen; the Halbjahresregel itself is the same in every year (<see cref="Halbjahresregel"/>).
/// </summary>
public sealed record AbschreibungsRegeln
{
    public AbschreibungsRegeln(decimal geringwertigeWirtschaftsgueterGrenze)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(geringwertigeWirtschaftsgueterGrenze);
        GeringwertigeWirtschaftsgueterGrenze = geringwertigeWirtschaftsgueterGrenze;
    }

    /// <summary>
    /// Geringwertige Wirtschaftsgüter (§ 13 EStG): acquisition costs up to this amount (net, when Vorsteuer is
    /// deducted) may be expensed in full in the year of acquisition instead of being depreciated.
    /// </summary>
    public decimal GeringwertigeWirtschaftsgueterGrenze { get; }

    /// <summary>Whether a Wirtschaftsgut with these acquisition costs may be expensed in full.</summary>
    public bool IsGeringwertig(decimal anschaffungskosten) =>
        anschaffungskosten <= GeringwertigeWirtschaftsgueterGrenze;
}
