namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The rules of the Arbeitnehmerveranlagung of one year: the lines of the form L 1 with their Kennzahlen, the
/// Werbungskostenpauschale, Telearbeit and ergonomic furniture, the Veranlagungsfreibetrag, the cases of a
/// Pflichtveranlagung and the deadlines. Immutable; obtained through <see cref="Jahresregelwerk.Veranlagung"/>.
/// </summary>
public sealed class Veranlagungsregeln
{
    private readonly Dictionary<VeranlagungZeile, VeranlagungZeileRegel> _zeilen;

    /// <param name="zeilen">Every line of <see cref="VeranlagungZeile"/> exactly once, in the order of the form.</param>
    /// <param name="werbungskostenpauschale">The yearly Pauschbetrag for Werbungskosten (§ 16 Abs. 3 EStG).</param>
    /// <param name="telearbeit">The Telearbeitspauschale (§ 26 Z 9 EStG); null in a year that has none.</param>
    /// <param name="mobiliar">The rule for ergonomic furniture (§ 16 Abs. 1 Z 7a EStG).</param>
    /// <param name="freibetrag">The Veranlagungsfreibetrag (§ 39 Abs. 5 EStG).</param>
    /// <param name="erklaerungsgrenze">The Einkommen above which a declaration must be filed (§ 42 Abs. 1 Z 3 EStG).</param>
    /// <param name="pflichtveranlagung">The cases of a Pflichtveranlagung of the year with their Fundstelle (§ 41 Abs. 1 EStG).</param>
    /// <param name="fristen">The deadlines (§ 134 Abs. 1 BAO, § 41 Abs. 2 EStG).</param>
    public Veranlagungsregeln(
        IReadOnlyList<VeranlagungZeileRegel> zeilen,
        decimal werbungskostenpauschale,
        TelearbeitRegel? telearbeit,
        MobiliarRegel mobiliar,
        Veranlagungsfreibetrag freibetrag,
        decimal erklaerungsgrenze,
        IReadOnlyList<PflichtveranlagungTatbestand> pflichtveranlagung,
        VeranlagungFristen fristen)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        ArgumentOutOfRangeException.ThrowIfNegative(werbungskostenpauschale);
        ArgumentNullException.ThrowIfNull(mobiliar);
        ArgumentNullException.ThrowIfNull(freibetrag);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(erklaerungsgrenze);
        ArgumentNullException.ThrowIfNull(pflichtveranlagung);
        ArgumentNullException.ThrowIfNull(fristen);

        var doppelt = zeilen.GroupBy(regel => regel.Zeile).FirstOrDefault(gruppe => gruppe.Count() > 1);
        if (doppelt is not null)
        {
            throw new ArgumentException($"The line {doppelt.Key} appears more than once.", nameof(zeilen));
        }

        var fehlend = Enum.GetValues<VeranlagungZeile>().Where(zeile => zeilen.All(regel => regel.Zeile != zeile)).ToList();
        if (fehlend.Count > 0)
        {
            throw new ArgumentException($"The lines {string.Join(", ", fehlend)} have no rule.", nameof(zeilen));
        }

        var falsch = zeilen.FirstOrDefault(regel => regel.AufPauschaleAngerechnet && regel.Gruppe != VeranlagungGruppe.Werbungskosten);
        if (falsch is not null)
        {
            throw new ArgumentException($"Only Werbungskosten count against the Pauschale, not {falsch.Zeile}.", nameof(zeilen));
        }

        if (pflichtveranlagung.GroupBy(tatbestand => tatbestand.Grund).Any(gruppe => gruppe.Count() > 1))
        {
            throw new ArgumentException("A case of the Pflichtveranlagung appears more than once.", nameof(pflichtveranlagung));
        }

        if (telearbeit is null && pflichtveranlagung.Any(tatbestand => tatbestand.Grund == PflichtveranlagungGrund.TelearbeitspauschaleZuHoch))
        {
            throw new ArgumentException("A year without Telearbeitspauschale cannot have it as a case of the Pflichtveranlagung.", nameof(pflichtveranlagung));
        }

        Zeilen = [.. zeilen];
        _zeilen = Zeilen.ToDictionary(regel => regel.Zeile);
        Werbungskostenpauschale = werbungskostenpauschale;
        Telearbeit = telearbeit;
        Mobiliar = mobiliar;
        Freibetrag = freibetrag;
        Erklaerungsgrenze = erklaerungsgrenze;
        Pflichtveranlagung = [.. pflichtveranlagung];
        Fristen = fristen;
    }

    /// <summary>The lines in the order of the form.</summary>
    public IReadOnlyList<VeranlagungZeileRegel> Zeilen { get; }

    /// <summary>
    /// The Werbungskostenpauschale (§ 16 Abs. 3 EStG): granted without proof for Werbungskosten of an active employment.
    /// Werbungskosten of the lines that count against it (<see cref="VeranlagungZeileRegel.AufPauschaleAngerechnet"/>) only
    /// matter as far as they exceed it.
    /// </summary>
    public decimal Werbungskostenpauschale { get; }

    /// <summary>The Telearbeitspauschale of the year (§ 26 Z 9 EStG); null from 2027, when it was abolished.</summary>
    public TelearbeitRegel? Telearbeit { get; }

    public MobiliarRegel Mobiliar { get; }

    public Veranlagungsfreibetrag Freibetrag { get; }

    /// <summary>
    /// The Einkommen above which a person with one of the listed cases of § 41 Abs. 1 EStG must file a declaration by the
    /// deadline (§ 42 Abs. 1 Z 3 EStG); below it the tax office asks for one.
    /// </summary>
    public decimal Erklaerungsgrenze { get; }

    /// <summary>The cases of a Pflichtveranlagung this application can recognise from its data, with the Fundstelle of the year.</summary>
    public IReadOnlyList<PflichtveranlagungTatbestand> Pflichtveranlagung { get; }

    public VeranlagungFristen Fristen { get; }

    /// <summary>The rule of one line.</summary>
    public VeranlagungZeileRegel Zeile(VeranlagungZeile zeile) => _zeilen[zeile];

    /// <summary>The case of a Pflichtveranlagung, if the year has it.</summary>
    public PflichtveranlagungTatbestand? Tatbestand(PflichtveranlagungGrund grund) =>
        Pflichtveranlagung.FirstOrDefault(tatbestand => tatbestand.Grund == grund);
}

/// <summary>
/// The Telearbeitspauschale (§ 26 Z 9 lit. a EStG in the versions of 2025 and 2026; up to 2024 the same rule was called
/// Homeoffice-Pauschale): the employer may pay up to <see cref="BetragJeTag"/> for every Telearbeitstag tax-free, for at most
/// <see cref="HoechstTage"/> days a year. Whatever the employer paid less is deducted as Werbungskosten in the Veranlagung
/// (§ 16 Abs. 1 Z 7a lit. b EStG), without counting against the Pauschale; digital work equipment is reduced by both
/// (§ 16 Abs. 1 Z 7 EStG).
/// </summary>
/// <param name="BetragJeTag">Tax-free amount per Telearbeitstag.</param>
/// <param name="HoechstTage">At most this many days a year count.</param>
public sealed record TelearbeitRegel(decimal BetragJeTag, int HoechstTage)
{
    /// <summary>The words the law and the forms of the year use for the rule (<see cref="TelearbeitBegriffe.Telearbeit"/> from 2025).</summary>
    public TelearbeitBegriffe Begriffe { get; init; } = TelearbeitBegriffe.Telearbeit;

    /// <summary>The largest Pauschale of a year: <see cref="BetragJeTag"/> times <see cref="HoechstTage"/>.</summary>
    public decimal Hoechstbetrag => BetragJeTag * HoechstTage;

    /// <summary>The days that count, at most <see cref="HoechstTage"/>.</summary>
    public int AnrechenbareTage(int telearbeitstage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(telearbeitstage);
        return Math.Min(telearbeitstage, HoechstTage);
    }

    /// <summary>The Pauschale for this many Telearbeitstage: the amount per day for at most <see cref="HoechstTage"/> days.</summary>
    public decimal Pauschale(int telearbeitstage) => BetragJeTag * AnrechenbareTage(telearbeitstage);
}

/// <summary>
/// The German words for working at home as the law and the forms of a year name it, so that every sentence about the year
/// says what its form says: „Homeoffice“ up to 2024 (§ 26 Z 9 EStG in the version of BGBl. I Nr. 108/2022), „Telearbeit“ from
/// 2025 (BGBl. I Nr. 110/2024, first for the Veranlagung 2025 by § 124b Z 453 EStG). The rule itself did not change.
/// </summary>
/// <param name="Name">„Telearbeit“ or „Homeoffice“.</param>
/// <param name="Pauschale">The name of the Pauschale without article: „Telearbeitspauschale“ or „Homeoffice-Pauschale“.</param>
/// <param name="Tage">The days: „Telearbeitstage“ or „Homeoffice-Tage“.</param>
/// <param name="DiePauschale">The Pauschale with its article in the accusative: „die Telearbeitspauschale“, „das Homeoffice-Pauschale“.</param>
/// <param name="ZurPauschale">The Pauschale after „zu“: „zur Telearbeitspauschale“, „zum Homeoffice-Pauschale“.</param>
public sealed record TelearbeitBegriffe(string Name, string Pauschale, string Tage, string DiePauschale, string ZurPauschale)
{
    /// <summary>The words from 2025.</summary>
    public static TelearbeitBegriffe Telearbeit { get; } = new("Telearbeit", "Telearbeitspauschale", "Telearbeitstage", "die Telearbeitspauschale", "zur Telearbeitspauschale");

    /// <summary>The words up to 2024.</summary>
    public static TelearbeitBegriffe Homeoffice { get; } = new("Homeoffice", "Homeoffice-Pauschale", "Homeoffice-Tage", "das Homeoffice-Pauschale", "zum Homeoffice-Pauschale");
}

/// <summary>
/// Ergonomically suitable furniture for working at home (§ 16 Abs. 1 Z 7a lit. a EStG): deductible up to
/// <see cref="Hoechstbetrag"/> a year, in full in the year of the expense without depreciation; what exceeds the maximum is
/// deducted in the following years, again within the maximum, the oldest amounts first.
/// </summary>
/// <param name="Hoechstbetrag">The yearly maximum.</param>
/// <param name="MindestTelearbeitstage">
/// The Telearbeitstage of the year needed for any deduction (26 Homeoffice-Tage in 2024, 26 Telearbeitstage in 2025 and 2026); null when no number of days is required (2027).
/// </param>
/// <param name="VereinbarungErforderlich">
/// Whether work in the home must be agreed with the employer instead (from 2027: „auf Grund einer Vereinbarung mit dem
/// Arbeitgeber“).
/// </param>
public sealed record MobiliarRegel(decimal Hoechstbetrag, int? MindestTelearbeitstage, bool VereinbarungErforderlich);

/// <summary>
/// The Veranlagungsfreibetrag (§ 39 Abs. 5 EStG): income without Lohnsteuer of up to <see cref="Betrag"/> stays free of tax in
/// the Veranlagung of a person with wages. Above it the allowance shrinks by what the income exceeds it, so that nothing is left
/// at twice the amount (<see cref="Grenze"/>). Income from capital at a special rate (§ 27a Abs. 1 EStG) does not count.
/// </summary>
public sealed record Veranlagungsfreibetrag(decimal Betrag)
{
    /// <summary>From this income on no allowance is left: twice <see cref="Betrag"/>.</summary>
    public decimal Grenze => Betrag * 2;

    /// <summary>
    /// The allowance for <paramref name="einkuenfte"/>: all of a positive income up to <see cref="Betrag"/>; above it
    /// <see cref="Betrag"/> less what the income exceeds it, never below zero; nothing for a loss.
    /// </summary>
    public decimal Abzug(decimal einkuenfte) =>
        einkuenfte <= 0m ? 0m
        : einkuenfte <= Betrag ? einkuenfte
        : Math.Max(0m, Betrag - (einkuenfte - Betrag));
}

/// <summary>A case of a Pflichtveranlagung (§ 41 Abs. 1 EStG) that the application recognises from the data it has.</summary>
public enum PflichtveranlagungGrund
{
    /// <summary>Other income of more than the Veranlagungsfreibetrag (§ 41 Abs. 1 Z 1 EStG).</summary>
    Nebeneinkuenfte,

    /// <summary>At least for a time two or more incomes with Lohnsteuer that were taxed separately (§ 41 Abs. 1 Z 2 EStG).</summary>
    MehrereBezuegeGleichzeitig,

    /// <summary>
    /// Payments under § 69 Abs. 2, 3, 5, 6, 7, 8 or 9 EStG such as Krankengeld or Insolvenz-Entgelt (§ 41 Abs. 1 Z 3 EStG in the
    /// versions of 2024 and 2025, Z 10 from 2026).
    /// </summary>
    BezuegeNach69,

    /// <summary>
    /// The Telearbeitspauschale (up to 2024 the Homeoffice-Pauschale) was paid tax-free in an amount not due (§ 41 Abs. 1 Z 13
    /// EStG in the versions of 2024 and 2025, Z 12 lit. f in 2026; repealed for 2027).
    /// </summary>
    TelearbeitspauschaleZuHoch,
}

/// <summary>A case of a Pflichtveranlagung in the law of one year.</summary>
/// <param name="Fundstelle">Where the law says it in that year, for example „§ 41 Abs. 1 Z 10 EStG“.</param>
/// <param name="ErklaerungspflichtUeberGrenze">
/// Whether § 42 Abs. 1 Z 3 EStG lists the case: then a declaration is due by the deadline when the Einkommen exceeds
/// <see cref="Veranlagungsregeln.Erklaerungsgrenze"/>; otherwise the tax office assesses ex officio.
/// </param>
public sealed record PflichtveranlagungTatbestand(PflichtveranlagungGrund Grund, string Fundstelle, bool ErklaerungspflichtUeberGrenze);

/// <summary>
/// The deadlines of a Veranlagung: the declaration of a year is due by the end of April of the following year, by the end of
/// June when filed electronically (§ 134 Abs. 1 BAO); an application without duty may be filed within
/// <see cref="AntragsfristJahre"/> years after the end of the year (§ 41 Abs. 2 EStG). A deadline ending on a weekend, a public
/// holiday, Karfreitag or 24 December ends on the next working day (§ 108 Abs. 3 BAO, <see cref="Feiertage.Fristende"/>).
/// </summary>
public sealed record VeranlagungFristen(int AntragsfristJahre)
{
    /// <summary>The last day to file the declaration of <paramref name="jahr"/> on paper.</summary>
    public DateOnly AbgabePapier(int jahr) => Feiertage.Fristende(new DateOnly(jahr + 1, 4, 30));

    /// <summary>The last day to file the declaration of <paramref name="jahr"/> through FinanzOnline.</summary>
    public DateOnly AbgabeElektronisch(int jahr) => Feiertage.Fristende(new DateOnly(jahr + 1, 6, 30));

    /// <summary>The last day of an Antragsveranlagung of <paramref name="jahr"/>: 31 December, <see cref="AntragsfristJahre"/> years later.</summary>
    public DateOnly AntragBis(int jahr) => Feiertage.Fristende(new DateOnly(jahr + AntragsfristJahre, 12, 31));
}
