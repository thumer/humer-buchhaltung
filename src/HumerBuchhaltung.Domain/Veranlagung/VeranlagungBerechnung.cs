using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Veranlagung;

/// <summary>
/// The Arbeitnehmerveranlagung of one year as an aid for filling in the form L 1: per line what counts and what to enter, with
/// the steps that lead there, the Telearbeit and furniture of the year, the Nebeneinkünfte, whether the Veranlagung is
/// compulsory and by when, and hints. No income tax: the tariff, the Absetzbeträge and the Selbstbehalt come in a later step.
/// </summary>
/// <param name="Zeilen">The lines that have an amount (or a furniture carry-forward), in the order of the form.</param>
/// <param name="Gruppen">The sums per group, in the order of <see cref="VeranlagungGruppe"/>.</param>
/// <param name="Telearbeit">The Telearbeitspauschale of the year; null in a year without one (from 2027).</param>
public sealed record VeranlagungBerechnung(
    int Jahr,
    IReadOnlyList<VeranlagungZeileErgebnis> Zeilen,
    IReadOnlyList<VeranlagungGruppenSumme> Gruppen,
    WerbungskostenErgebnis Werbungskosten,
    TelearbeitErgebnis? Telearbeit,
    MobiliarErgebnis Mobiliar,
    NebeneinkuenfteErgebnis Nebeneinkuenfte,
    PflichtveranlagungErgebnis Pflichtveranlagung,
    LohnzettelSummen Lohnzettel,
    IReadOnlyList<VeranlagungHinweis> Hinweise)
{
    /// <summary>The result of one line, null when it has no amount in the year.</summary>
    public VeranlagungZeileErgebnis? Zeile(VeranlagungZeile zeile) => Zeilen.FirstOrDefault(ergebnis => ergebnis.Zeile == zeile);

    /// <summary>The sum of one group.</summary>
    public VeranlagungGruppenSumme Gruppe(VeranlagungGruppe gruppe) => Gruppen.Single(summe => summe.Gruppe == gruppe);
}

/// <summary>One line of the form in the year.</summary>
/// <param name="Regel">The rule of the line in the year: Kennzahl, name, group, treatment.</param>
/// <param name="Summe">The sum of the steps before the rules of the line: the business shares, each rounded to cents.</param>
/// <param name="Anzusetzen">
/// What counts in the Veranlagung after the rules of the line (reduction for Telearbeit, maximum, carry-forward, never below zero):
/// the deduction this application expects. For <see cref="VeranlagungZeile.Nebeneinkuenfte"/> the income itself.
/// </param>
/// <param name="Einzutragen">
/// What goes into the Kennzahl. Usually <see cref="Anzusetzen"/>; digital work equipment unreduced and furniture with the
/// expenses of the year only, because the tax office reduces and carries forward itself; zero for transmitted lines and for
/// lines of another form.
/// </param>
/// <param name="Herleitung">The steps from the positions to <see cref="Anzusetzen"/>, in order.</param>
public sealed record VeranlagungZeileErgebnis(
    VeranlagungZeileRegel Regel,
    decimal Summe,
    decimal Anzusetzen,
    decimal Einzutragen,
    IReadOnlyList<VeranlagungSchritt> Herleitung)
{
    public VeranlagungZeile Zeile => Regel.Zeile;

    public string? Kennzahl => Regel.Kennzahl;

    public string Name => Regel.Name;

    public VeranlagungGruppe Gruppe => Regel.Gruppe;
}

/// <summary>What a step of a Herleitung does.</summary>
public enum VeranlagungSchrittArt
{
    /// <summary>A position: its business share (gross amount less the Privatanteil), rounded to cents.</summary>
    Position,

    /// <summary>The depreciation of the year of a piece of work equipment, its business share rounded to cents.</summary>
    Abschreibung,

    /// <summary>Work equipment deducted in full in its year: geringwertig or a useful life of one year; business share.</summary>
    Sofortabzug,

    /// <summary>Furniture bought in the year, deducted without depreciation; business share.</summary>
    Mobiliar,

    /// <summary>The sum of the steps before: the <see cref="VeranlagungZeileErgebnis.Summe"/>.</summary>
    Summe,

    /// <summary>Digital work equipment reduced by the Telearbeitspauschale and its difference (2025, 2026); negative.</summary>
    KuerzungTelearbeit,

    /// <summary>What exceeds the yearly maximum of the line; negative. <see cref="VeranlagungSchritt.Ausgangsbetrag"/> is the maximum.</summary>
    Hoechstbetrag,

    /// <summary>Furniture of earlier years taken from the carry-forward; positive. <see cref="VeranlagungSchritt.Ausgangsbetrag"/> is the carry-forward.</summary>
    MobiliarVortrag,

    /// <summary>Furniture not deductible this year because the condition is missing; negative, carried forward.</summary>
    MobiliarOhneVoraussetzung,

    /// <summary>A line whose sum is negative is raised to zero.</summary>
    NichtUnterNull,

    /// <summary>The result: <see cref="VeranlagungZeileErgebnis.Anzusetzen"/>.</summary>
    Anzusetzen,
}

/// <summary>One step of a Herleitung.</summary>
/// <param name="Betrag">What the step adds (negative: takes away), in euros to the cent.</param>
/// <param name="Referenz">The position or piece of equipment it comes from.</param>
/// <param name="Ausgangsbetrag">The amount the step starts from: the gross amount of a position, the depreciation of the year, the maximum.</param>
/// <param name="PrivatanteilProzent">The private share taken off <see cref="Ausgangsbetrag"/>.</param>
/// <param name="Rundung">
/// <see cref="Betrag"/> less the exact value before rounding to cents (commercially, half away from zero); zero when nothing was rounded.
/// </param>
/// <param name="Abschreibung">How the depreciation of the year came about, for <see cref="VeranlagungSchrittArt.Abschreibung"/>.</param>
/// <param name="Tage">The Telearbeitstage the step depends on.</param>
public sealed record VeranlagungSchritt(
    VeranlagungSchrittArt Art,
    decimal Betrag,
    VeranlagungReferenz? Referenz = null,
    decimal? Ausgangsbetrag = null,
    decimal? PrivatanteilProzent = null,
    decimal Rundung = 0m,
    ArbeitsmittelAbschreibung? Abschreibung = null,
    int? Tage = null);

/// <summary>The depreciation of a piece of work equipment in the year, from its plan.</summary>
/// <param name="Jahresbetrag">Cost divided by the useful life, rounded to cents.</param>
/// <param name="HalbesJahr">Whether the year gets half of it (Halbjahresregel, first year or year of an Abgang).</param>
/// <param name="AbschreibungImJahr">The depreciation of the year, before the private share.</param>
/// <param name="BuchwertEnde">The book value at the end of the year.</param>
public sealed record ArbeitsmittelAbschreibung(
    decimal Anschaffungskosten,
    int NutzungsdauerJahre,
    decimal Jahresbetrag,
    bool HalbesJahr,
    decimal AbschreibungImJahr,
    decimal BuchwertEnde);

/// <summary>The sum of one group.</summary>
/// <param name="Betrag">The sum of <see cref="VeranlagungZeileErgebnis.Anzusetzen"/> of its lines.</param>
/// <param name="Einzutragen">The sum of <see cref="VeranlagungZeileErgebnis.Einzutragen"/> of its lines.</param>
public sealed record VeranlagungGruppenSumme(VeranlagungGruppe Gruppe, decimal Betrag, decimal Einzutragen);

/// <summary>The Werbungskosten against the Pauschale (§ 16 Abs. 3 EStG).</summary>
/// <param name="MitAnrechnung">The lines that count against the Pauschale.</param>
/// <param name="OhneAnrechnung">The lines deducted in addition to it (unions, compulsory contributions, furniture).</param>
/// <param name="TelearbeitDifferenz">The difference to the Telearbeitspauschale, deducted automatically in addition.</param>
/// <param name="PauschaleAnwendbar">Whether a Lohnzettel of an active employment exists; a pension alone gets no Pauschale.</param>
/// <param name="Pauschale">The Pauschale granted without proof; zero when not applicable.</param>
/// <param name="UeberDerPauschale">What <see cref="MitAnrechnung"/> adds beyond the Pauschale.</param>
/// <param name="Insgesamt">The Werbungskosten that count: the larger of Pauschale and <see cref="MitAnrechnung"/>, plus the rest.</param>
public sealed record WerbungskostenErgebnis(
    decimal MitAnrechnung,
    decimal OhneAnrechnung,
    decimal TelearbeitDifferenz,
    bool PauschaleAnwendbar,
    decimal Pauschale,
    decimal UeberDerPauschale,
    decimal Insgesamt);

/// <summary>The Telearbeitspauschale of the year (2025, 2026) from the Lohnzettel.</summary>
/// <param name="Telearbeitstage">The days of all Lohnzettel.</param>
/// <param name="AnrechenbareTage">At most the days of the rule.</param>
/// <param name="Pauschale">The Pauschale due: the amount per day times <see cref="AnrechenbareTage"/>.</param>
/// <param name="VomArbeitgeberSteuerfrei">What the employers paid tax-free.</param>
/// <param name="Differenz">What is due beyond that, deducted automatically as Werbungskosten; zero with an Arbeitszimmer.</param>
/// <param name="ZuVielSteuerfrei">What the employers paid tax-free beyond the Pauschale due; taxed in a Pflichtveranlagung.</param>
/// <param name="KuerzungDigitaleArbeitsmittel">What digital work equipment is reduced by: the tax-free part due plus the difference.</param>
public sealed record TelearbeitErgebnis(
    int Telearbeitstage,
    int AnrechenbareTage,
    decimal Pauschale,
    decimal VomArbeitgeberSteuerfrei,
    decimal Differenz,
    decimal ZuVielSteuerfrei,
    decimal KuerzungDigitaleArbeitsmittel);

/// <summary>Ergonomic furniture in the year (§ 16 Abs. 1 Z 7a EStG).</summary>
/// <param name="AufwandDesJahres">The business share of the furniture bought in the year.</param>
/// <param name="VortragAusVorjahren">What earlier years carried forward.</param>
/// <param name="Voraussetzung">Whether the condition of the year is met (26 Telearbeitstage, from 2027 an agreement).</param>
/// <param name="VortragVerwendet">What is deducted from the carry-forward, the oldest amounts first.</param>
/// <param name="AufwandVerwendet">What is deducted of the expenses of the year.</param>
/// <param name="Anzusetzen">The deduction of the year, at most the maximum.</param>
/// <param name="VortragInsFolgejahr">What is left for the following years.</param>
public sealed record MobiliarErgebnis(
    decimal AufwandDesJahres,
    decimal VortragAusVorjahren,
    bool Voraussetzung,
    decimal VortragVerwendet,
    decimal AufwandVerwendet,
    decimal Anzusetzen,
    decimal VortragInsFolgejahr);

/// <summary>The Nebeneinkünfte and the Veranlagungsfreibetrag (§ 39 Abs. 5 EStG).</summary>
/// <param name="Summe">The income besides the wage, a loss negative.</param>
/// <param name="Freibetrag">The Veranlagungsfreibetrag for it.</param>
/// <param name="Steuerpflichtig">What is taxed: <see cref="Summe"/> less <see cref="Freibetrag"/>.</param>
/// <param name="ErklaerungE1">Whether it exceeds the allowance: then it is a Pflichtveranlagung, declared with the form E 1.</param>
public sealed record NebeneinkuenfteErgebnis(decimal Summe, decimal Freibetrag, decimal Steuerpflichtig, bool ErklaerungE1);

/// <summary>Whether the Veranlagung is compulsory and the deadlines of the year.</summary>
/// <param name="Pflicht">Whether a case of § 41 Abs. 1 EStG applies.</param>
/// <param name="Gruende">The cases that apply, with their Fundstelle of the year.</param>
/// <param name="Erklaerungsgrenze">
/// The Einkommen above which a declaration is due by the deadline in the cases that § 42 Abs. 1 Z 3 EStG lists; below it the
/// tax office asks for one.
/// </param>
/// <param name="AbgabePapier">The deadline of a compulsory declaration on paper (end of April, § 134 Abs. 1 BAO).</param>
/// <param name="AbgabeElektronisch">The deadline through FinanzOnline (end of June).</param>
/// <param name="AntragBis">The last day of an Antragsveranlagung without duty (five years, § 41 Abs. 2 EStG).</param>
public sealed record PflichtveranlagungErgebnis(
    bool Pflicht,
    IReadOnlyList<PflichtveranlagungTatbestand> Gruende,
    decimal Erklaerungsgrenze,
    DateOnly AbgabePapier,
    DateOnly AbgabeElektronisch,
    DateOnly AntragBis)
{
    /// <summary>
    /// The deadline to watch: through FinanzOnline when a case applies that § 42 Abs. 1 Z 3 EStG lists (strictly only when the
    /// Einkommen exceeds <see cref="Erklaerungsgrenze"/>), else the end of the Antragsveranlagung; in a case the tax office
    /// assesses ex officio (§ 69 EStG) it does so without a declaration.
    /// </summary>
    public DateOnly Frist => Gruende.Any(grund => grund.ErklaerungspflichtUeberGrenze) ? AbgabeElektronisch : AntragBis;
}

/// <summary>The sums of the Lohnzettel of the year.</summary>
/// <param name="SteuerpflichtigeBezuege">Sum of Kennzahl 245.</param>
/// <param name="AnrechenbareLohnsteuer">Sum of Kennzahl 260.</param>
public sealed record LohnzettelSummen(
    int Anzahl,
    decimal SteuerpflichtigeBezuege,
    decimal AnrechenbareLohnsteuer,
    decimal Pendlerpauschale,
    decimal Pendlereuro);
