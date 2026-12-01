namespace HumerBuchhaltung.Domain.Anlagen;

/// <summary>
/// Halbjahresregel (§ 7 Abs. 2 EStG): a Wirtschaftsgut used in a year for not more than six
/// months gets only half the yearly depreciation of that year. This is the one place where that is
/// decided, for the year it is put into operation as well as for the year it leaves.
/// </summary>
/// <remarks>
/// "More than six months" is read literally with both days counted: put into operation on 30.06.
/// it is used 30.06.–31.12., more than six months, so the first year counts in full; on 01.07. it
/// is used exactly six months and counts half. Leaving on 30.06. counts half, on 01.07. in full.
/// </remarks>
public sealed record Halbjahresregel
{
    public Halbjahresregel(int monate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(monate);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(monate, 12);
        Monate = monate;
    }

    /// <summary>Today's rule: up to six months of use in a year count half.</summary>
    public static Halbjahresregel Estg { get; } = new(6);

    /// <summary>No half years: every year with any use counts in full.</summary>
    public static Halbjahresregel Keine { get; } = new(0);

    /// <summary>Use of up to this many months in a year counts only half.</summary>
    public int Monate { get; }

    /// <summary>
    /// Whether a year in which the Wirtschaftsgut is used from <paramref name="nutzungVon"/> to
    /// <paramref name="nutzungBis"/> (both days included) gets only half the yearly amount.
    /// </summary>
    public bool NurHalbeJahresabschreibung(DateOnly nutzungVon, DateOnly nutzungBis) =>
        nutzungBis < nutzungVon.AddMonths(Monate);
}

/// <summary>How much is depreciated in the year a Wirtschaftsgut leaves (Abgang: sale, scrapping).</summary>
public enum AbgangsAbschreibung
{
    /// <summary>
    /// The Halbjahresregel mirrored: used in the year of the Abgang for not more than six months,
    /// half the yearly amount, otherwise the full one. § 7 Abs. 2 EStG speaks of every year of
    /// use, not only of the first; this is the default.
    /// </summary>
    Halbjahresregel,

    /// <summary>The full yearly amount, whatever the day of the Abgang.</summary>
    VolleJahresabschreibung,

    /// <summary>One twelfth of the yearly amount for every month begun up to the Abgang (pro rata temporis as in the UGB).</summary>
    Monatsgenau,
}

/// <summary>
/// The decisions a depreciation plan depends on. <see cref="Standard"/> is today's rule. Which
/// rules apply in a year is said by the rule set of that year (<c>Jahresregelwerk.Abschreibung</c>);
/// this type is the one implementation of them.
/// </summary>
public sealed record Abschreibungsregeln(Halbjahresregel Halbjahresregel, AbgangsAbschreibung Abgang)
{
    public static Abschreibungsregeln Standard { get; } = new(Halbjahresregel.Estg, AbgangsAbschreibung.Halbjahresregel);
}
