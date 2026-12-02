using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>
/// Reads the CSV export of Raiffeisen „Mein ELBA“ (docs/BANKIMPORT.md). Without a header, one booking per line, six columns
/// separated by semicolons: Buchungsdatum (dd.MM.yyyy); the text in quotation marks; Valuta (dd.MM.yyyy); the amount with a
/// decimal comma, negative for money going out; the currency; the bank's time stamp (dd.MM.yyyy HH:mm:ss:fff). The bank
/// writes UTF-8 with a byte order mark; Windows-1252 is read as well, in case a program in between saved it so.
/// </summary>
/// <remarks>
/// Strict: a file that does not fit in every line is refused as a whole, with the line and what was expected – never read
/// halfway. A text may contain doubled quotation marks, semicolons and line breaks inside its quotation marks. Empty lines
/// are skipped; a first line of column titles is skipped too, in case the export is set up with one.
/// </remarks>
public static partial class ElbaCsv
{
    private const int Spalten = 6;
    private const char Trenner = ';';
    private const char Anfuehrung = '"';

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Reads the file from its bytes. The result has either every line or the reasons it was refused.</summary>
    public static Bankauszug Lesen(ReadOnlySpan<byte> inhalt)
    {
        if (inhalt.IsEmpty)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Csv, [new BankauszugFehler(LesefehlerGrund.Leer)]);
        }

        var text = Dekodieren(inhalt);
        if (text is null || EnthaeltSteuerzeichen(text))
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Csv, [new BankauszugFehler(LesefehlerGrund.KeinText)]);
        }

        var (saetze, offenAb) = Zerlegen(text);
        if (offenAb is { } zeile)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Csv, [new BankauszugFehler(LesefehlerGrund.OffenesAnfuehrungszeichen, zeile)]);
        }

        saetze.RemoveAll(satz => satz.Felder.Count == 1 && string.IsNullOrWhiteSpace(satz.Felder[0]));
        if (saetze.Count > 0 && IstKopfzeile(saetze[0].Felder))
        {
            saetze.RemoveAt(0);
        }

        if (saetze.Count == 0)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Csv, [new BankauszugFehler(LesefehlerGrund.Leer)]);
        }

        if (saetze.Count > Bankauszug.MaxZeilen)
        {
            return Bankauszug.Abgelehnt(BankauszugArt.Csv, [new BankauszugFehler(LesefehlerGrund.ZuVieleZeilen, Gefunden: saetze.Count)]);
        }

        var zeilen = new List<Bankzeile>(saetze.Count);
        var fehler = new List<BankauszugFehler>();
        foreach (var satz in saetze)
        {
            if (Zeile(satz) is { } gelesen)
            {
                zeilen.Add(gelesen);
            }
            else
            {
                fehler.Add(Fehler(satz));
                if (fehler.Count == Bankauszug.MaxFehler)
                {
                    break;
                }
            }
        }

        return fehler.Count > 0
            ? Bankauszug.Abgelehnt(BankauszugArt.Csv, fehler)
            : new Bankauszug(BankauszugArt.Csv, null, zeilen, null, []);
    }

    /// <summary>
    /// The text of the file: UTF-8 (with or without byte order mark) when the bytes are valid UTF-8, otherwise Windows-1252.
    /// Null when neither fits.
    /// </summary>
    public static string? Dekodieren(ReadOnlySpan<byte> inhalt)
    {
        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (inhalt.StartsWith(bom))
        {
            inhalt = inhalt[bom.Length..];
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(inhalt);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252(inhalt);
        }
    }

    private sealed record Satz(int Zeile, List<string> Felder);

    private static Bankzeile? Zeile(Satz satz)
    {
        var felder = satz.Felder;
        if (felder.Count != Spalten
            || Datum(felder[0]) is not { } buchungsdatum
            || !OptionalesDatum(felder[2], out var valuta)
            || Betrag(felder[3]) is not { } betrag
            || felder[4].Trim() != "EUR"
            || !Zeitstempel(felder[5], out var zeitstempel))
        {
            return null;
        }

        var text = Buchungstext.Normalisieren(felder[1]);
        return text.Length > Buchungstext.MaxLength
            ? null
            : new Bankzeile(buchungsdatum, valuta, betrag, "EUR", text, zeitstempel, Buchungstext.Zerlegen(text));
    }

    /// <summary>The first thing wrong with a line that was not taken.</summary>
    private static BankauszugFehler Fehler(Satz satz)
    {
        var felder = satz.Felder;
        if (felder.Count != Spalten)
        {
            return new BankauszugFehler(LesefehlerGrund.Spaltenzahl, satz.Zeile, Gefunden: felder.Count);
        }

        if (Datum(felder[0]) is null)
        {
            return new BankauszugFehler(LesefehlerGrund.Buchungsdatum, satz.Zeile);
        }

        if (!OptionalesDatum(felder[2], out _))
        {
            return new BankauszugFehler(LesefehlerGrund.Valuta, satz.Zeile);
        }

        if (Betrag(felder[3]) is null)
        {
            return new BankauszugFehler(LesefehlerGrund.Betrag, satz.Zeile);
        }

        if (felder[4].Trim() != "EUR")
        {
            return new BankauszugFehler(LesefehlerGrund.Waehrung, satz.Zeile);
        }

        return !Zeitstempel(felder[5], out _)
            ? new BankauszugFehler(LesefehlerGrund.Zeitstempel, satz.Zeile)
            : new BankauszugFehler(LesefehlerGrund.TextZuLang, satz.Zeile);
    }

    /// <summary>A day as dd.MM.yyyy, nothing else.</summary>
    public static DateOnly? Datum(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), "dd.MM.yyyy", Invariant, DateTimeStyles.None, out var tag) ? tag : null;

    /// <summary>
    /// An amount with decimal comma and exactly two decimals, optionally with dots between thousands and a sign:
    /// „-1.234,56“, „1234,56“, „+7,00“. Null for anything else.
    /// </summary>
    public static decimal? Betrag(string? text)
    {
        var wert = text?.Trim() ?? string.Empty;
        var match = BetragPattern().Match(wert);
        if (!match.Success)
        {
            return null;
        }

        var ganz = match.Groups["ganz"].Value.Replace(".", string.Empty, StringComparison.Ordinal);

        // Far beyond any bank line and what the books hold (Checker.MaxMoney): refused like an amount of wrong form.
        if (ganz.TrimStart('0').Length > 11)
        {
            return null;
        }

        var betrag = decimal.Parse($"{ganz}.{match.Groups["cent"].Value}", NumberStyles.AllowDecimalPoint, Invariant);
        if (betrag >= Stammdaten.Checker.MaxMoney)
        {
            return null;
        }

        return match.Groups["vorzeichen"].Value == "-" ? -betrag : betrag;
    }

    private static bool OptionalesDatum(string text, out DateOnly? tag)
    {
        tag = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        tag = Datum(text);
        return tag is not null;
    }

    private static bool Zeitstempel(string text, out string? zeitstempel)
    {
        zeitstempel = null;
        var wert = text.Trim();
        if (wert.Length == 0)
        {
            return true;
        }

        if (!DateTime.TryParseExact(wert, "dd.MM.yyyy HH:mm:ss:fff", Invariant, DateTimeStyles.None, out _))
        {
            return false;
        }

        zeitstempel = wert;
        return true;
    }

    /// <summary>Column titles instead of a booking: the first column holds no day but words.</summary>
    private static bool IstKopfzeile(List<string> felder) =>
        felder.Count == Spalten && Datum(felder[0]) is null && KopfPattern().IsMatch(felder[0].Trim()) && Betrag(felder[3]) is null;

    /// <summary>Splits the text into records by the rules of CSV; returns the line where an unclosed quotation mark started.</summary>
    private static (List<Satz> Saetze, int? OffenAb) Zerlegen(string text)
    {
        var saetze = new List<Satz>();
        var felder = new List<string>();
        var feld = new StringBuilder();
        var zeile = 1;
        var satzBeginn = 1;
        var inAnfuehrung = false;
        var anfuehrungAb = 0;
        var position = 0;
        while (position < text.Length)
        {
            var zeichen = text[position];
            if (inAnfuehrung)
            {
                if (zeichen == Anfuehrung)
                {
                    if (position + 1 < text.Length && text[position + 1] == Anfuehrung)
                    {
                        feld.Append(Anfuehrung);
                        position += 2;
                        continue;
                    }

                    inAnfuehrung = false;
                }
                else
                {
                    if (zeichen == '\n')
                    {
                        zeile++;
                    }

                    // A line break inside a text is a blank of that text.
                    feld.Append(zeichen is '\r' or '\n' ? ' ' : zeichen);
                }

                position++;
                continue;
            }

            switch (zeichen)
            {
                case Anfuehrung when feld.ToString().Trim().Length == 0:
                    feld.Clear();
                    inAnfuehrung = true;
                    anfuehrungAb = zeile;
                    break;
                case Trenner:
                    felder.Add(feld.ToString());
                    feld.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    felder.Add(feld.ToString());
                    feld.Clear();
                    saetze.Add(new Satz(satzBeginn, felder));
                    felder = [];
                    zeile++;
                    satzBeginn = zeile;
                    break;
                default:
                    feld.Append(zeichen);
                    break;
            }

            position++;
        }

        if (inAnfuehrung)
        {
            return (saetze, anfuehrungAb);
        }

        if (feld.Length > 0 || felder.Count > 0)
        {
            felder.Add(feld.ToString());
            saetze.Add(new Satz(satzBeginn, felder));
        }

        return (saetze, null);
    }

    /// <summary>Control characters other than tab and line breaks mean the file is no text export.</summary>
    private static bool EnthaeltSteuerzeichen(string text)
    {
        foreach (var zeichen in text)
        {
            if (char.IsControl(zeichen) && zeichen is not ('\t' or '\r' or '\n'))
            {
                return true;
            }

            if (zeichen == '�')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Windows-1252: Latin-1 with printable characters in 0x80–0x9F; the five gaps stay control characters.</summary>
    private static string Windows1252(ReadOnlySpan<byte> inhalt)
    {
        ReadOnlySpan<char> c1 =
        [
            '€', '\u0081', '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', '\u008D', 'Ž', '\u008F',
            '\u0090', '‘', '’', '“', '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', '\u009D', 'ž', 'Ÿ',
        ];
        var builder = new StringBuilder(inhalt.Length);
        foreach (var b in inhalt)
        {
            builder.Append(b is >= 0x80 and <= 0x9F ? c1[b - 0x80] : (char)b);
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"^(?<vorzeichen>[+-]?)(?<ganz>\d{1,3}(?:\.\d{3})+|\d+),(?<cent>\d{2})$")]
    private static partial Regex BetragPattern();

    [GeneratedRegex(@"^[\p{L} .\-/]+$")]
    private static partial Regex KopfPattern();
}
