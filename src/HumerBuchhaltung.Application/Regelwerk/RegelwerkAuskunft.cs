using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Regelwerk;

/// <summary>A Steuerschlüssel of one year as the pickers show it.</summary>
/// <param name="Code">Stable code stored with a position, for example "VSt20".</param>
/// <param name="Art">Whether it is for an Einnahme or an Ausgabe.</param>
/// <param name="SatzProzent">The rate printed on the Beleg; 0 when the Beleg shows no Umsatzsteuer.</param>
/// <param name="Label">Short German name.</param>
/// <param name="Erklaerung">One German sentence for whoever is unsure.</param>
/// <param name="Vorsteuerabzug">Whether the Umsatzsteuer of such a position is claimed back as Vorsteuer.</param>
/// <param name="NurFuerZeile">The line of the Einnahmen-Ausgaben-Rechnung the key is reserved for; the general pickers leave such a key out.</param>
/// <param name="ErwerbsteuerProzent">For an innergemeinschaftlicher Erwerb the rate of the Erwerbsteuer the Fachkern calculates; else 0.</param>
/// <param name="NurFuerUmsatzsteuer">
/// The Umsatzsteuer status the Steuerprofil must have on the day of the service („Kleinunternehmer“ for „KU“); the pickers
/// offer such a key only to such a Mandant. Null: any.
/// </param>
public sealed record SteuerschluesselInfo(string Code, BuchungArt Art, decimal SatzProzent, string Label, string Erklaerung, bool Vorsteuerabzug, string? NurFuerZeile = null, decimal ErwerbsteuerProzent = 0m, UmsatzsteuerStatus? NurFuerUmsatzsteuer = null);

/// <summary>A line of the Einnahmen-Ausgaben-Rechnung as the pickers of a Kategorie show it.</summary>
/// <param name="Code">Stable code stored with a Kategorie, for example "Erloese".</param>
/// <param name="Art">Whether Kategorien for Einnahmen or for Ausgaben go there.</param>
public sealed record AuswertungszeileInfo(string Code, BuchungArt Art, string Label, string Erklaerung);

/// <summary>A general kind of cost that is not entered at all, with the German hint why.</summary>
public sealed record KostenartInfo(string Code, string Label, string Hinweis);

/// <summary>A value of a rule set carried forward unverified, with the German sentence the application shows (<see cref="VorlaeufigerPunkt"/>).</summary>
public sealed record VorlaeufigInfo(RegelwerkBereich Bereich, string Text);

/// <summary>
/// The rule set of a year as far as the forms need it: the Steuerschlüssel in the order of the pickers,
/// the lines of the Einnahmen-Ausgaben-Rechnung, the kinds of cost that are not entered, and what of it is still
/// provisional (empty when everything is enacted and checked).
/// </summary>
public sealed record RegelwerkInfo(
    int Jahr,
    IReadOnlyList<SteuerschluesselInfo> Steuerschluessel,
    IReadOnlyList<AuswertungszeileInfo> Auswertungszeilen,
    IReadOnlyList<KostenartInfo> NichtAnsetzbareKostenarten,
    IReadOnlyList<VorlaeufigInfo> Vorlaeufig);

/// <summary>The Kilometergeld of a year: euro per kilometre and per passenger and kilometre, and the most kilometres a year.</summary>
public sealed record KilometergeldWerte(decimal EuroJeKm, decimal EuroJeMitfahrerUndKm, int HoechstensKmJeJahr);

/// <summary>The Grundfreibetrag of the Gewinnfreibetrag: its share of the profit, the highest base and the highest amount.</summary>
public sealed record GrundfreibetragWerte(decimal ProzentVomGewinn, decimal HoechsteBemessungsgrundlage, decimal Hoechstbetrag);

/// <summary>The Kleinunternehmer limit of the Umsatzsteuer, gross, and the limit with the tolerance (exceeded: the exemption ends at once).</summary>
public sealed record KleinunternehmerWerte(decimal UmsatzgrenzeBrutto, decimal ToleranzgrenzeBrutto);

/// <summary>The limits of the exemption from the GSVG pension and health insurance: income and turnover of the year.</summary>
public sealed record GsvgWerte(decimal Einkuenfte, decimal Umsatz);

/// <summary>The Telearbeitspauschale of a year, named as the law of the year names it.</summary>
public sealed record TelearbeitWerte(string Bezeichnung, decimal EuroJeTag, int HoechstensTage, decimal Hoechstbetrag);

/// <summary>Ergonomic furniture: the yearly maximum and what it depends on.</summary>
public sealed record MobiliarWerte(decimal HoechstbetragJeJahr, int? MindestTelearbeitstage, bool VereinbarungErforderlich);

/// <summary>A line of the Veranlagung with a yearly maximum, or with a Selbstbehalt the tax office deducts.</summary>
public sealed record VeranlagungZeileGrenze(string? Kennzahl, string Name, decimal? Hoechstbetrag, bool MitSelbstbehalt);

/// <summary>The values and deadlines of the Arbeitnehmerveranlagung of a year.</summary>
/// <param name="Telearbeit">Null in a year without Telearbeitspauschale.</param>
/// <param name="NebeneinkuenfteFreibetrag">Other income up to this amount stays free (Veranlagungsfreibetrag).</param>
/// <param name="NebeneinkuenfteFreibetragEndetBei">From this income on nothing of the allowance is left.</param>
public sealed record VeranlagungWerte(
    decimal Werbungskostenpauschale,
    TelearbeitWerte? Telearbeit,
    MobiliarWerte ErgonomischesMobiliar,
    decimal NebeneinkuenfteFreibetrag,
    decimal NebeneinkuenfteFreibetragEndetBei,
    decimal ErklaerungspflichtAbEinkommenUeber,
    DateOnly PflichterklaerungPapierBis,
    DateOnly PflichterklaerungElektronischBis,
    DateOnly AntragBis,
    IReadOnlyList<VeranlagungZeileGrenze> ZeilenMitGrenze);

/// <summary>
/// The values of the rule set of a year that matter for advice, exactly as the Fachkern calculates with them – nothing the
/// rule set does not have is made up here (<see cref="NichtEnthalten"/> says so). <see cref="Kleinunternehmer"/>,
/// <see cref="GsvgAusnahme"/> and <see cref="Veranlagung"/> are null where the rule set of the year has none.
/// </summary>
public sealed record Beratungswerte(
    int Jahr,
    KilometergeldWerte Kilometergeld,
    decimal GeringwertigeWirtschaftsgueterBis,
    int HalbeAbschreibungBeiNutzungBisMonate,
    GrundfreibetragWerte Grundfreibetrag,
    KleinunternehmerWerte? Kleinunternehmer,
    GsvgWerte? GsvgAusnahme,
    VeranlagungWerte? Veranlagung,
    IReadOnlyList<KostenartInfo> NichtAnsetzbareKostenarten,
    IReadOnlyList<VorlaeufigInfo> Vorlaeufig,
    string NichtEnthalten);

/// <summary>Answers from the rule sets for the forms and the Assistent, so that neither keeps a copy of its own.</summary>
public static class RegelwerkAuskunft
{
    /// <summary>The years that have a rule set, ascending.</summary>
    public static IReadOnlyList<int> Jahre => Regelwerke.Jahre;

    /// <summary>The rule sets of all years, oldest first. They change only with a new release of the program.</summary>
    public static IReadOnlyList<RegelwerkInfo> Alle => [.. Regelwerke.Jahre.Select(jahr => Describe(Regelwerke.ForJahr(jahr)))];

    private static RegelwerkInfo Describe(Jahresregelwerk regelwerk) =>
        new(
            regelwerk.Jahr,
            [
                .. regelwerk.Steuerschluessel.Select(key => new SteuerschluesselInfo(
                    key.Code,
                    Art(key.Kind),
                    key.RatePercent,
                    key.Label,
                    key.Explanation,
                    key.AllowsVorsteuerabzug,
                    key.NurFuerZeile,
                    key.ErwerbsteuerProzent,
                    key.NurFuerUmsatzsteuer)),
            ],
            [.. regelwerk.Gliederung.Zeilen.Select(zeile => new AuswertungszeileInfo(zeile.Code, Art(zeile.Kind), zeile.Label, zeile.Explanation))],
            [.. regelwerk.NichtAnsetzbareKostenarten.Select(kostenart => new KostenartInfo(kostenart.Code, kostenart.Label, kostenart.Hint))],
            Vorlaeufig(regelwerk.Jahr));

    /// <summary>The provisional points of the year, of one part of the application or all; empty for a year without rule set.</summary>
    public static IReadOnlyList<VorlaeufigInfo> Vorlaeufig(int jahr, RegelwerkBereich? bereich = null) =>
        Regelwerke.Exists(jahr)
            ? [.. Regelwerke.ForJahr(jahr).Vorlaeufig.Where(punkt => bereich is null || punkt.Bereich == bereich).Select(punkt => new VorlaeufigInfo(punkt.Bereich, punkt.Text))]
            : [];

    /// <summary>The values of the year that matter for advice; null for a year without rule set.</summary>
    public static Beratungswerte? BeratungswerteFuer(int jahr)
    {
        if (!Regelwerke.Exists(jahr))
        {
            return null;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        return new Beratungswerte(
            jahr,
            new KilometergeldWerte(regelwerk.Kilometergeld.RatePerKm, regelwerk.Kilometergeld.MitfahrerSurchargePerKm, regelwerk.Kilometergeld.MaxKmPerJahr),
            regelwerk.GeringwertigeWirtschaftsgueter.Grenze,
            regelwerk.Abschreibung.Halbjahresregel.Monate,
            new GrundfreibetragWerte(regelwerk.Grundfreibetrag.Prozent, regelwerk.Grundfreibetrag.HoechstBemessungsgrundlage, regelwerk.Grundfreibetrag.Hoechstbetrag),
            regelwerk.Rechnungen.Kleinunternehmer is { } klein ? new KleinunternehmerWerte(klein.Umsatzgrenze, klein.Toleranzgrenze) : null,
            regelwerk.GsvgAusnahme is { } gsvg ? new GsvgWerte(gsvg.Einkuenfte, gsvg.Umsatz) : null,
            regelwerk.Veranlagung is { } veranlagung ? Werte(veranlagung, jahr) : null,
            [.. regelwerk.NichtAnsetzbareKostenarten.Select(kostenart => new KostenartInfo(kostenart.Code, kostenart.Label, kostenart.Hint))],
            Vorlaeufig(jahr),
            "Nicht im Regelwerk der Anwendung: Einkommensteuertarif und Absetzbeträge, investitionsbedingter Gewinnfreibetrag, Basispauschalierung, Beitragssätze der Sozialversicherung.");
    }

    private static VeranlagungWerte Werte(Veranlagungsregeln regeln, int jahr) =>
        new(
            regeln.Werbungskostenpauschale,
            regeln.Telearbeit is { } telearbeit ? new TelearbeitWerte(telearbeit.Begriffe.Pauschale, telearbeit.BetragJeTag, telearbeit.HoechstTage, telearbeit.Hoechstbetrag) : null,
            new MobiliarWerte(regeln.Mobiliar.Hoechstbetrag, regeln.Mobiliar.MindestTelearbeitstage, regeln.Mobiliar.VereinbarungErforderlich),
            regeln.Freibetrag.Betrag,
            regeln.Freibetrag.Grenze,
            regeln.Erklaerungsgrenze,
            regeln.Fristen.AbgabePapier(jahr),
            regeln.Fristen.AbgabeElektronisch(jahr),
            regeln.Fristen.AntragBis(jahr),
            [
                .. regeln.Zeilen
                    .Where(zeile => zeile.Hoechstbetrag is not null || zeile.MitSelbstbehalt)
                    .Select(zeile => new VeranlagungZeileGrenze(zeile.Kennzahl, zeile.Name, zeile.Hoechstbetrag, zeile.MitSelbstbehalt)),
            ]);

    private static BuchungArt Art(KategorieKind kind) => kind == KategorieKind.Einnahme ? BuchungArt.Einnahme : BuchungArt.Ausgabe;
}
