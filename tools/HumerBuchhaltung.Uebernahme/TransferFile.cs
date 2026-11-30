using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Uebernahme;

// The shape of the transfer file (docs/UEBERNAHME.md). The application reads it in part 2 of
// S1-11; every Buchung in it becomes a Vorschlag that a person confirms. Fields are German where
// they name a term of the books, like BuchungData; a change of meaning raises FormatVersion.

/// <summary>The whole transfer file: one year, the quarters found for it.</summary>
/// <param name="Datumsrolle">What the one date column of the workbooks is taken for (Zahlungsdatum).</param>
internal sealed record UebernahmeDatei(
    string Format,
    int FormatVersion,
    int Jahr,
    DateTimeOffset ErstelltAm,
    string Werkzeug,
    string Datumsrolle,
    IReadOnlyList<UebernahmeQuartal> Quartale)
{
    public const string FormatName = "humer-buchhaltung/uebernahme";
    public const int CurrentVersion = 1;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // Umlauts stay readable in the file; it is never embedded in a page.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <param name="Zeitraum">The Meldezeitraum, e.g. "2026-Q1".</param>
/// <param name="LeereZeilen">Rows without any content inside the used area of the sheets.</param>
internal sealed record UebernahmeQuartal(
    int Quartal,
    string Zeitraum,
    DateOnly Von,
    DateOnly Bis,
    Quelle Quelle,
    Ueberschrift? Ueberschrift,
    IReadOnlyList<UebernahmeBuchung> Buchungen,
    IReadOnlyList<Kontrollsumme> Kontrollsummen,
    QuartalSummen Berechnet,
    IReadOnlyList<ErkannteZeile> ErkannteZeilen,
    IReadOnlyList<NichtZugeordneteZeile> NichtZugeordnet,
    int LeereZeilen,
    IReadOnlyList<Hinweis> Hinweise);

internal sealed record Quelle(string Datei, string Sha256, IReadOnlyList<string> Blaetter);

/// <summary>The heading of the workbook and the quarter it names; the file name and the dates decide, the heading is only checked.</summary>
internal sealed record Ueberschrift(Zeilenbezug Quelle, string Text, int? Quartal, int? Jahr, bool PasstZurDatei);

/// <summary>A row of a sheet, numbered as Excel shows it.</summary>
internal sealed record Zeilenbezug(string Blatt, int Zeile)
{
    public override string ToString() => $"{Blatt}!{Zeile}";
}

internal enum Abschnitt
{
    Einnahmen,
    Ausgaben,

    /// <summary>Work of the partners themselves, listed in the workbook but no expense with a Beleg.</summary>
    Eigenleistung,
}

/// <summary>
/// A proposed Buchung: maps onto BuchungData without ids. Partner, Kategorie and Anlage are named
/// as in the workbook; the application finds or asks for the records.
/// </summary>
/// <param name="Key">Unique in the file; Storno and duplicate references use it.</param>
/// <param name="Anlage">The heading of the income block the row stands in, e.g. a site.</param>
/// <param name="Belegnummer">Only when the workbook has one; otherwise <paramref name="BelegnummerVorschlag"/> can stand in.</param>
/// <param name="BelegdatumAusZahlungsdatum">The workbook has one date only; it is the Zahlungsdatum and stands in for the Belegdatum.</param>
/// <param name="Leistungszeitraum">The months the row pays for, as its text names them (income only).</param>
/// <param name="Notiz">Further text of the row (Eigenleistung: the calculation).</param>
internal sealed record UebernahmeBuchung(
    string Key,
    Zeilenbezug Quelle,
    Abschnitt Abschnitt,
    string? Anlage,
    BuchungArt Art,
    Partner? Partner,
    string? Belegnummer,
    string BelegnummerVorschlag,
    DateOnly Belegdatum,
    bool BelegdatumAusZahlungsdatum,
    DateOnly? Leistungsdatum,
    Zeitraum? Leistungszeitraum,
    DateOnly? Zahlungsdatum,
    string? Notiz,
    IReadOnlyList<UebernahmePosition> Positionen,
    StornoBezug? Storno,
    IReadOnlyList<Hinweis> Hinweise);

/// <param name="Normalisiert">For matching with a Geschäftspartner (<see cref="PartnerName"/>).</param>
internal sealed record Partner(string Name, string Normalisiert);

/// <param name="Steuerschluessel">The proposed key of the rule set of the year; null when none fits (see the Hinweise).</param>
/// <param name="SatzLautMappe">The rate the workbook states, if it states one.</param>
/// <param name="UmsatzsteuerGerechnet">Netto × rate of the proposed key, as a check; the Umsatzsteuer of the workbook counts.</param>
/// <param name="BruttoLautMappe">Only when the workbook has a gross column.</param>
internal sealed record UebernahmePosition(
    string? Bezeichnung,
    string? Steuerschluessel,
    decimal Netto,
    decimal Umsatzsteuer,
    decimal Brutto,
    decimal? SatzLautMappe,
    decimal? UmsatzsteuerGerechnet,
    decimal? BruttoLautMappe);

/// <summary>Links between a cancelled row, its Storno and the row issued again, by <see cref="UebernahmeBuchung.Key"/>.</summary>
internal sealed record StornoBezug(string? StornoVon, string? StorniertDurch, string? Ersetzt, string? ErsetztDurch);

internal enum Bedeutung
{
    EinnahmenNetto,
    AusgabenNetto,
    Vorsteuer,
    Eigenleistung,

    /// <summary>A total the tool cannot tie to its transactions; shown, not compared.</summary>
    Unbekannt,
}

internal enum Summenart
{
    /// <summary>Stands after every transaction it adds up: compared with the tool's total of the quarter.</summary>
    Quartalssumme,

    /// <summary>Further transactions of the same kind follow: compared with the rows it adds up.</summary>
    Zwischensumme,
}

/// <summary>
/// A total the workbook itself states, with the tool's own figure next to it. <see cref="Stimmt"/>
/// is null when the total cannot be compared (<see cref="Bedeutung.Unbekannt"/>).
/// </summary>
/// <param name="Bezeichnung">The label in the same row, if any.</param>
internal sealed record Kontrollsumme(
    Zeilenbezug Quelle,
    string Zelle,
    string? Bezeichnung,
    string? Formel,
    Bedeutung Bedeutung,
    Summenart Art,
    decimal Wert,
    decimal? Berechnet,
    decimal? Differenz,
    bool? Stimmt,
    IReadOnlyList<Hinweis> Hinweise);

/// <summary>The tool's totals of the quarter, from its transactions alone.</summary>
internal sealed record QuartalSummen(
    int Buchungen,
    int Einnahmen,
    int Ausgaben,
    int Eigenleistungen,
    decimal EinnahmenNetto,
    decimal AusgabenNetto,
    decimal Vorsteuer,
    decimal EigenleistungNetto);

internal enum ZeilenArt
{
    Ueberschrift,
    Abschnitt,
    Kopfzeile,
    Summe,

    /// <summary>A formula without a value of its own, e.g. a sum of empty cells.</summary>
    Hilfsformel,
}

internal sealed record ErkannteZeile(Zeilenbezug Quelle, ZeilenArt Art, string? Text);

/// <summary>A row that is neither a transaction nor recognised: a person decides. <see cref="Zellen"/> holds its contents by cell.</summary>
internal sealed record NichtZugeordneteZeile(Zeilenbezug Quelle, Grund Grund, string Text, IReadOnlyDictionary<string, string> Zellen);
