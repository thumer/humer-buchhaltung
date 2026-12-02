namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// The fixed rules of the Prüflauf in the order of the screen within a severity: sums, periods, duplicates, Belege, regular
/// Buchungen, taxes, units, partners, the evaluation of the year. Further sources of hints (an assistant's review) deliver
/// <see cref="Pruefhinweis"/>e of the same form beside these.
/// </summary>
public static class Pruefregeln
{
    public static IReadOnlyList<IPruefregel> Alle { get; } =
    [
        new SummePositionRegel(),
        new UmsatzsteuerRechnerischRegel(),
        new UvaAbweichungRegel(),
        new DatumJahrRegel(),
        new DatumAbstandRegel(),
        new LeistungsdatumRegel(),
        new ZeitraumFalschRegel(),
        new ZahlungNachgetragenRegel(),
        new JahreswechselRegel(),
        new DubletteBelegnummerRegel(),
        new DubletteBetragRegel(),
        new BelegDoppeltRegel(),
        new BelegFehltRegel(),
        new BelegWartetRegel(),
        new VorlageFehltRegel(),
        new SteuerschluesselPartnerRegel(),
        new SteuerschluesselAuslandRegel(),
        new KleinunternehmerMitUmsatzsteuerRegel(),
        new BetragFaktorRegel(),
        new PreisJeKwhRegel(),
        new PartnerAehnlichRegel(),
        new PartnerBelegRegel(),
        new KategorieOhneZeileRegel(),
        new GwgAlsAusgabeRegel(),
        new AnschaffungAlsAusgabeRegel(),
        new AnlageOhneAbschreibungRegel(),
        new GrenzeRegel(),
    ];

    /// <summary>
    /// The title of a rule for the screen, of a kind of conjecture of the review by the language model as well; the code itself
    /// for one this version does not know.
    /// </summary>
    public static string Titel(string code) => Alle.FirstOrDefault(regel => regel.Code == code)?.Titel ?? PruefDurchsichtRegeln.Titel(code) ?? code;

    /// <summary>
    /// Every hint of every rule, each key once: by severity, then in the order of the rules, then by text. The same input
    /// gives the same list.
    /// </summary>
    public static IReadOnlyList<Pruefhinweis> Pruefe(PruefGrundlagen grundlagen)
    {
        ArgumentNullException.ThrowIfNull(grundlagen);
        return Ordnen(Alle.SelectMany(regel => regel.Pruefe(grundlagen)));
    }

    /// <summary>Each key once (the first wins), by severity, rule and text.</summary>
    public static IReadOnlyList<Pruefhinweis> Ordnen(IEnumerable<Pruefhinweis> hinweise)
    {
        ArgumentNullException.ThrowIfNull(hinweise);
        var reihenfolge = Alle.Select((regel, index) => (regel.Code, index)).ToDictionary(entry => entry.Code, entry => entry.index, StringComparer.Ordinal);
        return
        [
            .. hinweise
                .DistinctBy(hinweis => hinweis.Schluessel, StringComparer.Ordinal)
                .OrderBy(hinweis => hinweis.Schwere)
                .ThenBy(hinweis => reihenfolge.GetValueOrDefault(hinweis.Regel, int.MaxValue))
                .ThenBy(hinweis => hinweis.Text, StringComparer.Ordinal)
                .ThenBy(hinweis => hinweis.Schluessel, StringComparer.Ordinal),
        ];
    }
}
