namespace HumerBuchhaltung.Uebernahme;

internal enum Stufe
{
    /// <summary>Worth knowing; nothing to decide.</summary>
    Info,

    /// <summary>A person looks at it before confirming.</summary>
    Pruefen,
}

/// <summary>Something noticed about a transaction, a total or a quarter. The code is stable; the text is what the application shows.</summary>
/// <param name="Bezug">Other rows or transactions it refers to.</param>
internal sealed record Hinweis(HinweisCode Code, Stufe Stufe, string Text, IReadOnlyList<string>? Bezug = null)
{
    public static Hinweis Of(HinweisCode code, IReadOnlyList<string>? bezug = null)
    {
        var (stufe, text) = Hinweise.Describe(code);
        return new Hinweis(code, stufe, text, bezug);
    }
}

internal enum HinweisCode
{
    DatumAusserhalbQuartal,
    DatumAusText,
    BetragAusText,
    BetragGerundet,
    BetragAusFormel,
    FormelNeuberechnungWeichtAb,
    FormelNichtPruefbar,
    UStPasstZuKeinemSatz,
    SatzspalteWeichtAb,
    SatzOhneUmsatzsteuer,
    UmsatzsteuerFehlt,
    UStCentDifferenz,
    UStBeiEinnahme,
    BruttoWeichtAb,
    PartnerFehlt,
    TextFehlt,
    VerbundeneZelle,
    ZeileAusgeblendet,
    LeistungszeitraumUnklar,
    LeistungszeitraumFehlt,
    StornoErkannt,
    StornoOhneOriginal,
    Neuausstellung,
    NegativerBetrag,
    MoeglichesDuplikat,
    GleicherTagUndPartner,
    Eigenleistung,
    UeberschriftFalsch,
    UeberschriftFehlt,
    BereichUnvollstaendig,
    BereichEnthaeltSumme,
    SummeWeichtAb,
}

/// <summary>Why a row was not taken over.</summary>
internal enum Grund
{
    /// <summary>Before the first heading of a block (income, expenses).</summary>
    AusserhalbAbschnitt,
    OhneDatum,
    OhneBetrag,
    OhneDatumUndBetrag,
    BetragNichtLesbar,
    DatumNichtLesbar,
    UnbekannteZeile,
}

internal static class Hinweise
{
    public static (Stufe Stufe, string Text) Describe(HinweisCode code) => code switch
    {
        HinweisCode.DatumAusserhalbQuartal => (Stufe.Pruefen, "Das Datum liegt nicht im Quartal der Mappe."),
        HinweisCode.DatumAusText => (Stufe.Info, "Das Datum stand als Text in der Zelle und wurde gelesen."),
        HinweisCode.BetragAusText => (Stufe.Info, "Ein Betrag stand als Text in der Zelle und wurde gelesen."),
        HinweisCode.BetragGerundet => (Stufe.Pruefen, "Ein Betrag hatte mehr als zwei Nachkommastellen und wurde auf Cent gerundet."),
        HinweisCode.BetragAusFormel => (Stufe.Info, "Ein Betrag ist in der Mappe eine Formel; übernommen ist ihr gespeichertes Ergebnis."),
        HinweisCode.FormelNeuberechnungWeichtAb => (Stufe.Pruefen, "Die Formel ergibt neu gerechnet einen anderen Wert als in der Mappe gespeichert; übernommen ist der gespeicherte."),
        HinweisCode.FormelNichtPruefbar => (Stufe.Info, "Die Formel ließ sich nicht neu rechnen; übernommen ist der gespeicherte Wert."),
        HinweisCode.UStPasstZuKeinemSatz => (Stufe.Pruefen, "Die Umsatzsteuer passt zu keinem Steuersatz des Jahres (Netto mal Satz weicht um mehr als einen Cent ab)."),
        HinweisCode.SatzspalteWeichtAb => (Stufe.Pruefen, "Der Steuersatz in der Mappe passt nicht zu den Beträgen; vorgeschlagen ist der Satz, der zu den Beträgen passt."),
        HinweisCode.SatzOhneUmsatzsteuer => (Stufe.Pruefen, "In der Mappe steht ein Steuersatz, aber keine Umsatzsteuer; übernommen ohne Vorsteuer."),
        HinweisCode.UmsatzsteuerFehlt => (Stufe.Pruefen, "Die Umsatzsteuer fehlt in der Zeile; übernommen ohne Vorsteuer."),
        HinweisCode.UStCentDifferenz => (Stufe.Info, "Die Umsatzsteuer weicht um einen Cent vom gerechneten Betrag ab; maßgeblich ist der Beleg."),
        HinweisCode.UStBeiEinnahme => (Stufe.Pruefen, "Bei dieser Einnahme steht eine Umsatzsteuer; vorgeschlagen ist der passende Steuersatz statt Übergang der Steuerschuld."),
        HinweisCode.BruttoWeichtAb => (Stufe.Pruefen, "Netto und Umsatzsteuer ergeben nicht den Bruttobetrag der Mappe; übernommen sind Netto und Umsatzsteuer."),
        HinweisCode.PartnerFehlt => (Stufe.Pruefen, "In der Zeile steht kein Geschäftspartner."),
        HinweisCode.TextFehlt => (Stufe.Info, "In der Zeile steht keine Bezeichnung."),
        HinweisCode.VerbundeneZelle => (Stufe.Pruefen, "Die Zeile hat verbundene Zellen; Partner und Bezeichnung stehen womöglich in einer Zelle."),
        HinweisCode.ZeileAusgeblendet => (Stufe.Pruefen, "Die Zeile ist in der Mappe ausgeblendet."),
        HinweisCode.LeistungszeitraumUnklar => (Stufe.Pruefen, "Der Text nennt neben dem erkannten Zeitraum weitere Jahre oder Zahlen; der Leistungszeitraum ist womöglich größer."),
        HinweisCode.LeistungszeitraumFehlt => (Stufe.Info, "Der Text nennt keinen Monat; ein Leistungsdatum fehlt."),
        HinweisCode.StornoErkannt => (Stufe.Info, "Storno einer früheren Zeile: gleicher Partner, gleicher Zeitraum, gleicher Betrag mit umgekehrtem Vorzeichen."),
        HinweisCode.StornoOhneOriginal => (Stufe.Pruefen, "Die Zeile sieht nach einem Storno aus, ein eindeutiges Original wurde nicht gefunden; übernommen als eigene Buchung."),
        HinweisCode.Neuausstellung => (Stufe.Info, "Neu ausgestellt nach einem Storno: gleicher Partner und gleicher Zeitraum wie die stornierte Zeile."),
        HinweisCode.NegativerBetrag => (Stufe.Pruefen, "Negativer Betrag ohne erkennbares Original, etwa eine Gutschrift; übernommen als eigene Buchung."),
        HinweisCode.MoeglichesDuplikat => (Stufe.Pruefen, "Eine andere Zeile hat gleiches Datum, gleichen Partner, gleiche Bezeichnung und gleiche Beträge."),
        HinweisCode.GleicherTagUndPartner => (Stufe.Info, "Weitere Zeilen mit gleichem Tag und Partner; vielleicht ein Beleg mit mehreren Positionen."),
        HinweisCode.Eigenleistung => (Stufe.Pruefen, "Eigenleistung der Beteiligten: keine Ausgabe mit Beleg; gehört zu einer nicht ansetzbaren Kategorie."),
        HinweisCode.UeberschriftFalsch => (Stufe.Pruefen, "Die Überschrift der Mappe nennt ein anderes Quartal oder Jahr; maßgeblich sind Dateiname und Daten."),
        HinweisCode.UeberschriftFehlt => (Stufe.Info, "Die Mappe hat keine erkennbare Überschrift mit Quartal."),
        HinweisCode.BereichUnvollstaendig => (Stufe.Pruefen, "Die Summenformel erfasst nicht alle Zeilen dieser Art."),
        HinweisCode.BereichEnthaeltSumme => (Stufe.Pruefen, "Die Summenformel erfasst auch eine andere Summe."),
        HinweisCode.SummeWeichtAb => (Stufe.Pruefen, "Die Summe der Mappe weicht von der Summe der übernommenen Zeilen ab."),
        _ => throw new ArgumentOutOfRangeException(nameof(code)),
    };

    public static string Describe(Grund grund) => grund switch
    {
        Grund.AusserhalbAbschnitt => "Die Zeile steht vor der ersten Abschnittsüberschrift (Einnahmen, Ausgaben).",
        Grund.OhneDatum => "In der Zeile steht ein Betrag, aber kein Datum.",
        Grund.OhneBetrag => "In der Zeile steht ein Datum, aber kein Betrag.",
        Grund.OhneDatumUndBetrag => "In der Zeile steht Text, aber weder Datum noch Betrag.",
        Grund.BetragNichtLesbar => "Der Betrag lässt sich nicht als Zahl lesen.",
        Grund.DatumNichtLesbar => "Das Datum lässt sich nicht lesen.",
        Grund.UnbekannteZeile => "Die Zeile passt zu keinem bekannten Aufbau.",
        _ => throw new ArgumentOutOfRangeException(nameof(grund)),
    };
}
