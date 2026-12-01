using System.Globalization;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// How exported files write amounts, dates and recurring words: as the application shows them
/// (1.234,56 € and 29.11.2026), whatever the culture of the server is.
/// </summary>
internal static class ExportText
{
    /// <summary>Excel's number format for amounts; Excel shows it with the separators of the reader's language.</summary>
    public const string ExcelBetrag = "#,##0.00";

    public const string ExcelDatum = "dd.mm.yyyy";

    public const string ExcelZeitpunkt = "dd.mm.yyyy hh:mm";

    private static readonly NumberFormatInfo Austrian = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NegativeSign = "-",
    };

    public static string Betrag(decimal value) => value.ToString("#,##0.00", Austrian);

    public static string Euro(decimal value) => $"{Betrag(value)} €";

    public static string Prozent(decimal value) => $"{value.ToString("0.##", Austrian)} %";

    public static string Datum(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Datum(DateOnly? value) => value is { } day ? Datum(day) : string.Empty;

    public static string Zeitpunkt(DateTimeOffset value) => value.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>„Guthaben 1.234,56 €“ or „Zahllast 0,00 €“.</summary>
    public static string Ergebnis(UvaErgebnisView ergebnis) => $"{ergebnis.Art} {Euro(ergebnis.Betrag)}";

    public static string Art(BuchungArt art) => art == BuchungArt.Einnahme ? "Einnahme" : "Ausgabe";

    public static string Status(BuchungStatus status) => status switch
    {
        BuchungStatus.Vorschlag => "Vorschlag, nicht bestätigt",
        BuchungStatus.Geprueft => "Geprüft",
        BuchungStatus.Gemeldet => "Gemeldet",
        BuchungStatus.Festgeschrieben => "Festgeschrieben",
        _ => status.ToString(),
    };

    /// <summary>What a person should know about an item of the Einnahmen-Ausgaben-Rechnung, in one line.</summary>
    public static string Hinweise(bool storno, decimal netto, decimal? privatanteil, IEnumerable<PostenHinweis> hinweise)
    {
        var texte = new List<string>();
        if (storno)
        {
            texte.Add("Storno");
        }

        if (privatanteil is { } prozent and > 0m)
        {
            texte.Add($"abzüglich {Prozent(prozent)} Privatanteil, lt. Beleg {Betrag(netto)}");
        }

        texte.AddRange(hinweise.Select(Hinweis));
        return string.Join("; ", texte);
    }

    public static string Hinweis(PostenHinweis hinweis) => hinweis switch
    {
        PostenHinweis.FuenfzehnTageRegel => "15-Tage-Regel: dem Jahr zugeordnet, zu dem es gehört",
        PostenHinweis.AnschaffungAlsAusgabe => "Anschaffung eines Wirtschaftsguts als Ausgabe gebucht – bitte prüfen",
        PostenHinweis.UeberGwgGrenze => "über der Grenze für geringwertige Wirtschaftsgüter – bitte prüfen",
        PostenHinweis.AnschaffungskostenWeichenAb => "Anschaffungskosten weichen von der Buchung ab – bitte prüfen",
        PostenHinweis.ErloesNichtGebucht => "Erlös aus dem Abgang ist nicht gebucht – bitte prüfen",
        PostenHinweis.OhneVorsteuerabzug => "brutto angesetzt: keine Vorsteuer als Kleinunternehmer",
        _ => hinweis.ToString(),
    };

    /// <summary>
    /// The heading of the amount column of the Einnahmen-Ausgaben-Rechnung: „Netto“ while the Vorsteuer is deducted, else
    /// „Betrag“, since a Kleinunternehmer's Ausgaben count with their Umsatzsteuer.
    /// </summary>
    public static string BetragSpalte(Vorsteuerabzug vorsteuerabzug) => vorsteuerabzug == Vorsteuerabzug.Ja ? "Netto" : "Betrag";

    /// <summary>The sentence that says how the Ausgaben count, where it is not the usual net amount; null otherwise.</summary>
    public static string? AusgabenBasis(Vorsteuerabzug vorsteuerabzug) => vorsteuerabzug switch
    {
        Vorsteuerabzug.Nein => "Als Kleinunternehmer zählen Ausgaben mit der Umsatzsteuer (brutto), weil keine Vorsteuer abgezogen wird.",
        Vorsteuerabzug.Teilweise => "Ausgaben, die als Kleinunternehmer bezahlt wurden, zählen mit der Umsatzsteuer (brutto), weil dafür keine Vorsteuer abgezogen wird; die übrigen ohne Umsatzsteuer (netto).",
        _ => null,
    };

    public static string Grund(NichtZugeordnetGrund grund) => grund switch
    {
        NichtZugeordnetGrund.KeineZeile => "Die Kategorie nennt für dieses Jahr keine Zeile.",
        NichtZugeordnetGrund.ZeileNichtImRegelwerk => "Die Kategorie nennt eine Zeile, die das Regelwerk des Jahres nicht hat.",
        NichtZugeordnetGrund.ZeilePasstNichtZurArt => "Die Zeile passt nicht zur Art der Buchung.",
        NichtZugeordnetGrund.NichtAnsetzbar => "Die Kategorie wird in diesen Büchern nicht angesetzt.",
        _ => grund.ToString(),
    };

    /// <summary>„Gemeldet am 12.05.2026“, „Berichtigt am 28.11.2026“, „Noch nicht gemeldet“, with „läuft noch“ for a running period.</summary>
    public static string Stand(UvaZeitraumView zeitraum) =>
        (zeitraum.Status, zeitraum.Gemeldet) switch
        {
            (UvaZeitraumStatus.Berichtigt, { } meldung) => $"Berichtigt am {Datum(meldung.GemeldetAm)}",
            (UvaZeitraumStatus.Gemeldet, { } meldung) => $"Gemeldet am {Datum(meldung.GemeldetAm)}",
            _ => zeitraum.Lage == UvaLage.Laufend ? "Noch nicht gemeldet, der Zeitraum läuft noch" : "Noch nicht gemeldet",
        };

    /// <summary>„1 Beleg“, „3 Belege“.</summary>
    public static string Anzahl(int count, string eins, string mehrere) => count == 1 ? $"1 {eins}" : $"{count} {mehrere}";

    /// <summary>What the register says beside a line: last year, fully depreciated, left, bought in the year, taken over differently.</summary>
    public static string AnlageHinweis(AnlagenverzeichnisEintrag eintrag)
    {
        var texte = new List<string>();
        switch (eintrag.Zeile.Verlauf)
        {
            case AnlageVerlauf.EndetImJahr:
                texte.Add("letztes Jahr der Abschreibung");
                break;
            case AnlageVerlauf.Abgeschrieben:
                texte.Add("voll abgeschrieben");
                break;
            case AnlageVerlauf.ScheidetAus:
                texte.Add(eintrag.AbgangDatum is { } datum ? $"Abgang am {Datum(datum)}" : "Abgang im Jahr");
                break;
            default:
                if (eintrag.Zeile.Zugang > 0m)
                {
                    texte.Add("im Jahr angeschafft");
                }

                break;
        }

        if (eintrag.Abweichung)
        {
            texte.Add("übernommener Buchwert weicht vom berechneten ab");
        }

        if (eintrag.Zeile.Rekonstruiert)
        {
            texte.Add("Jahr vor der Übernahme, nur zur Anzeige berechnet");
        }

        return string.Join("; ", texte);
    }

    /// <summary>The name of the sheet of a period: „UVA 1. Quartal“, „UVA Jänner“ (at most 31 characters).</summary>
    public static string UvaBlatt(UvaZeitraumView zeitraum) =>
        zeitraum.Art == UvaZeitraum.Quartal
            ? $"UVA {zeitraum.Nummer}. Quartal"
            : $"UVA {zeitraum.Bezeichnung.Split(' ')[0]}";
}
