using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Application.Uebernahmen;

// The transfer file as the takeover tool writes it (docs/UEBERNAHME.md, tools/HumerBuchhaltung.Uebernahme).
// Every field is optional here, so that a broken file is answered with what is wrong instead of a
// failed read; UebernahmeDateiPruefung checks it strictly. Fields the application does not use
// (recognised rows, empty rows, the tool's own notes on totals) are left out and ignored.

public sealed record UebernahmeDatei(
    string? Format,
    int? FormatVersion,
    int? Jahr,
    string? Werkzeug,
    string? Datumsrolle,
    IReadOnlyList<UebernahmeDateiQuartal>? Quartale)
{
    public const string FormatName = "humer-buchhaltung/uebernahme";
    public const int FormatVersionAktuell = 1;

    /// <summary>The largest file accepted, as the person picks it.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;
}

public sealed record UebernahmeDateiQuartal(
    int? Quartal,
    UebernahmeDateiQuelle? Quelle,
    IReadOnlyList<UebernahmeDateiBuchung>? Buchungen,
    IReadOnlyList<UebernahmeDateiKontrollsumme>? Kontrollsummen,
    UebernahmeDateiSummen? Berechnet,
    IReadOnlyList<UebernahmeDateiNichtZugeordnet>? NichtZugeordnet,
    IReadOnlyList<UebernahmeDateiHinweis>? Hinweise);

public sealed record UebernahmeDateiQuelle(string? Datei, string? Sha256);

public sealed record UebernahmeDateiZeile(string? Blatt, int? Zeile)
{
    public override string ToString() => $"{Blatt}!{Zeile}";
}

public enum UebernahmeAbschnitt
{
    Einnahmen,
    Ausgaben,

    /// <summary>Work of the partners themselves: never handed in, own working time is no expense.</summary>
    Eigenleistung,
}

public sealed record UebernahmeDateiBuchung(
    string? Key,
    UebernahmeDateiZeile? Quelle,
    UebernahmeAbschnitt? Abschnitt,
    string? Anlage,
    BuchungArt? Art,
    UebernahmeDateiPartner? Partner,
    string? Belegnummer,
    string? BelegnummerVorschlag,
    DateOnly? Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    string? Notiz,
    IReadOnlyList<UebernahmeDateiPosition>? Positionen,
    UebernahmeDateiStorno? Storno,
    IReadOnlyList<UebernahmeDateiHinweis>? Hinweise);

public sealed record UebernahmeDateiPartner(string? Name, string? Normalisiert);

public sealed record UebernahmeDateiPosition(string? Bezeichnung, string? Steuerschluessel, decimal? Netto, decimal? Umsatzsteuer, decimal? Brutto);

/// <summary>Links between rows by their keys: the cancelled row, its Storno and the row issued again.</summary>
public sealed record UebernahmeDateiStorno(string? StornoVon, string? StorniertDurch, string? Ersetzt, string? ErsetztDurch);

public enum UebernahmeStufe
{
    Info,
    Pruefen,
}

public sealed record UebernahmeDateiHinweis(string? Code, UebernahmeStufe? Stufe, string? Text, IReadOnlyList<string>? Bezug);

/// <param name="Bedeutung">EinnahmenNetto, AusgabenNetto, Vorsteuer, Eigenleistung or Unbekannt.</param>
/// <param name="Art">Quartalssumme or Zwischensumme; only quarter totals are compared.</param>
public sealed record UebernahmeDateiKontrollsumme(
    UebernahmeDateiZeile? Quelle,
    string? Zelle,
    string? Bezeichnung,
    string? Bedeutung,
    string? Art,
    decimal? Wert);

/// <summary>The tool's sums of the rows of the workbook.</summary>
public sealed record UebernahmeDateiSummen(decimal? EinnahmenNetto, decimal? AusgabenNetto, decimal? Vorsteuer);

public sealed record UebernahmeDateiNichtZugeordnet(UebernahmeDateiZeile? Quelle, string? Grund, string? Text, IReadOnlyDictionary<string, string>? Zellen);
