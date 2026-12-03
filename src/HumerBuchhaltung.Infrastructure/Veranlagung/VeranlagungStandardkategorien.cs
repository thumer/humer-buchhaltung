using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <summary>
/// The Kategorien an Arbeitnehmerveranlagung usually needs: one per line a person typically pays for, the refunds that
/// usually come back, the Nebeneinkünfte on both sides, and one Kategorie without line for work equipment above the limit
/// for geringwertige Wirtschaftsgüter. Such equipment is entered in the Anlagenverzeichnis with its line and linked to the
/// purchase Buchung; the Buchung itself counts nowhere, so the purchase is not deducted twice.
/// </summary>
internal static class VeranlagungStandardkategorien
{
    /// <summary>The name of the Kategorie of work equipment above the limit; it has no line.</summary>
    public const string AnschaffungArbeitsmittel = "Anschaffung Arbeitsmittel (über der Grenze)";

    public static IReadOnlyList<KategorieData> Alle { get; } =
    [
        Ausgabe("Digitale Arbeitsmittel", VeranlagungZeile.DigitaleArbeitsmittel, "Computer, Tablet, Bildschirm, Software bis zur Grenze für geringwertige Wirtschaftsgüter; teurere über das Anlagenverzeichnis."),
        Ausgabe("Ergonomisches Mobiliar", VeranlagungZeile.ErgonomischesMobiliar, "Bürostuhl, Schreibtisch und Lampe für die Arbeit zu Hause."),
        Ausgabe("Arbeitsmittel", VeranlagungZeile.Arbeitsmittel, "Werkzeug, Arbeitskleidung und anderes, was nur für den Beruf gebraucht wird."),
        Ausgabe("Fachliteratur", VeranlagungZeile.Fachliteratur, null),
        Ausgabe("Reisekosten", VeranlagungZeile.Reisekosten, null),
        Ausgabe("Fortbildung", VeranlagungZeile.Fortbildung, "Kurse, Seminare, Ausbildung und Umschulung."),
        Ausgabe("Gewerkschaft und Berufsverbände", VeranlagungZeile.Berufsverbaende, "Nur, soweit der Arbeitgeber den Beitrag nicht schon abzieht."),
        Ausgabe("Sonstige Werbungskosten", VeranlagungZeile.SonstigeWerbungskosten, null),
        Ausgabe("Kirchenbeitrag", VeranlagungZeile.Kirchenbeitrag, "Wird vom Empfänger an das Finanzamt übermittelt."),
        Ausgabe("Spenden", VeranlagungZeile.Spenden, "An begünstigte Empfänger im Inland; wird vom Empfänger übermittelt."),
        Ausgabe("Steuerberatung", VeranlagungZeile.Steuerberatungskosten, null),
        Ausgabe("Krankheitskosten", VeranlagungZeile.Krankheitskosten, "Arzt, Zahnersatz, Medikamente, Brillen; das Finanzamt zieht einen Selbstbehalt ab."),
        Ausgabe("Sonstige außergewöhnliche Belastungen", VeranlagungZeile.SonstigeAussergewoehnlicheBelastungen, null),
        Einnahme("Erstattung Krankheitskosten", VeranlagungZeile.Krankheitskosten, "Was die Krankenkasse oder eine Versicherung ersetzt; mindert die Krankheitskosten."),
        Einnahme("Erstattung Fortbildung", VeranlagungZeile.Fortbildung, "Was der Arbeitgeber oder das AMS ersetzt; mindert die Fortbildungskosten."),
        Einnahme("Nebeneinkünfte", VeranlagungZeile.Nebeneinkuenfte, "Einkünfte ohne Lohnsteuerabzug, etwa ein Honorar."),
        Ausgabe("Ausgaben zu Nebeneinkünften", VeranlagungZeile.Nebeneinkuenfte, "Was für die Nebeneinkünfte ausgegeben wurde; mindert sie."),
        Ausgabe(AnschaffungArbeitsmittel, null, "Arbeitsmittel über der Grenze für geringwertige Wirtschaftsgüter: im Anlagenverzeichnis mit Zeile erfassen und mit dieser Buchung verknüpfen; die Buchung selbst zählt nicht."),
    ];

    /// <summary>
    /// The Kategorie of the Mandant that stands for <paramref name="standard"/>: one of the same side and line (whatever its
    /// name), or for the Kategorie without line one of the same name; any Kategorie of the same name, so that no name is taken twice.
    /// </summary>
    public static Kategorie? Finden(KategorieData standard, IEnumerable<Kategorie> vorhanden)
    {
        ArgumentNullException.ThrowIfNull(standard);
        var liste = vorhanden.ToList();
        var zeile = VeranlagungZeilen.TryParse(standard.VeranlagungZeile, out var code) ? code : (VeranlagungZeile?)null;
        return liste.FirstOrDefault(kategorie => zeile is not null && kategorie.Kind == standard.Kind && kategorie.VeranlagungZeile == zeile)
            ?? liste.FirstOrDefault(kategorie => string.Equals(kategorie.Name, standard.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static KategorieData Ausgabe(string name, VeranlagungZeile? zeile, string? hinweis) =>
        new(name, KategorieKind.Ausgabe, IsActive: true, SortOrder: 0, Kennzahlen: [], Note: null, Hinweis: hinweis, VeranlagungZeile: zeile?.ToString());

    private static KategorieData Einnahme(string name, VeranlagungZeile zeile, string? hinweis) =>
        new(name, KategorieKind.Einnahme, IsActive: true, SortOrder: 0, Kennzahlen: [], Note: null, Hinweis: hinweis, VeranlagungZeile: zeile.ToString());
}
