using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Uebernahmen;

namespace HumerBuchhaltung.Application.Uebernahmen;

/// <summary>
/// What is wrong in a transfer file. <see cref="Ort"/> says where for a person („1. Quartal,
/// Tabelle1!7“; null for the file as a whole), <see cref="Feld"/> which field.
/// </summary>
public sealed record UebernahmeFehler(string? Ort, string Feld, FieldErrorCode Code, int? Limit = null);

/// <summary>
/// The rules of a takeover that need nothing but the file: the strict check of its shape, the form
/// of a partner name for matching, and the fingerprint that recognises a row again.
/// </summary>
public static class UebernahmeRegeln
{
    /// <summary>Checks the file strictly: format, version, a year with a rule set, every row and every amount. Empty when it is fine.</summary>
    public static IReadOnlyList<UebernahmeFehler> Pruefen(UebernahmeDatei? datei)
    {
        var fehler = new List<UebernahmeFehler>();
        if (datei is null)
        {
            fehler.Add(new UebernahmeFehler(null, "datei", FieldErrorCode.Required));
            return fehler;
        }

        if (datei.Format != UebernahmeDatei.FormatName)
        {
            fehler.Add(new UebernahmeFehler(null, "format", FieldErrorCode.InvalidValue));
            return fehler;
        }

        if (datei.FormatVersion != UebernahmeDatei.FormatVersionAktuell)
        {
            fehler.Add(new UebernahmeFehler(null, "formatVersion", FieldErrorCode.InvalidValue));
            return fehler;
        }

        if (datei.Jahr is not { } jahr || !Regelwerke.Exists(jahr))
        {
            fehler.Add(new UebernahmeFehler(null, "jahr", FieldErrorCode.NoRegelwerk));
            return fehler;
        }

        var quartale = datei.Quartale ?? [];
        if (quartale.Count == 0)
        {
            fehler.Add(new UebernahmeFehler(null, "quartale", FieldErrorCode.Required));
            return fehler;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var quartaleGesehen = new HashSet<int>();
        var zeilen = 0;
        foreach (var quartal in quartale)
        {
            if (quartal?.Quartal is not { } nummer || nummer is < 1 or > 4 || !quartaleGesehen.Add(nummer))
            {
                fehler.Add(new UebernahmeFehler(null, "quartal", FieldErrorCode.InvalidValue));
                continue;
            }

            foreach (var buchung in quartal.Buchungen ?? [])
            {
                zeilen++;
                PruefeZeile(jahr, nummer, buchung, regelwerk, keys, fehler);
            }

            var summen = (quartal.Kontrollsummen ?? []).Select(summe => summe?.Wert)
                .Concat([quartal.Berechnet?.EinnahmenNetto, quartal.Berechnet?.AusgabenNetto, quartal.Berechnet?.Vorsteuer]);
            foreach (var summe in (quartal.Kontrollsummen ?? []).Where(summe => summe?.Wert is null))
            {
                fehler.Add(new UebernahmeFehler(QuartalLabel(nummer), "kontrollsumme", FieldErrorCode.Required));
            }

            if (summen.Any(wert => wert is { } betrag && Math.Abs(betrag) >= Checker.MaxMoney))
            {
                fehler.Add(new UebernahmeFehler(QuartalLabel(nummer), "kontrollsumme", FieldErrorCode.OutOfRange));
            }
            else if (summen.Any(wert => wert is { } betrag && betrag != decimal.Round(betrag, 2)))
            {
                fehler.Add(new UebernahmeFehler(QuartalLabel(nummer), "kontrollsumme", FieldErrorCode.NotWholeCents));
            }
        }

        if (zeilen > MaxZeilen)
        {
            fehler.Add(new UebernahmeFehler(null, "buchungen", FieldErrorCode.TooMany, MaxZeilen));
        }

        return fehler;
    }

    /// <summary>The most rows of a file: what the Eingang takes in one hand-in.</summary>
    public const int MaxZeilen = 2000;

    /// <summary>„1. Quartal“.</summary>
    public static string QuartalLabel(int quartal) => string.Create(CultureInfo.InvariantCulture, $"{quartal}. Quartal");

    /// <summary>„1. Quartal, Tabelle1!7“: where a row stands, for a person.</summary>
    public static string Ort(int quartal, UebernahmeDateiBuchung buchung) =>
        buchung?.Quelle is { Blatt: { } blatt, Zeile: { } zeile }
            ? string.Create(CultureInfo.InvariantCulture, $"{QuartalLabel(quartal)}, {blatt}!{zeile}")
            : $"{QuartalLabel(quartal)}, {buchung?.Key}";

    /// <summary>
    /// The form of a name used to match it with a Geschäftspartner, the same as the tool's: lower case,
    /// umlauts and ß written out, punctuation and repeated spaces removed.
    /// </summary>
    public static string Normalisieren(string? name)
    {
        var builder = new StringBuilder();
        var space = false;
        foreach (var character in (name ?? string.Empty).Trim().ToLower(CultureInfo.InvariantCulture))
        {
            var replacement = character switch
            {
                'ä' => "ae",
                'ö' => "oe",
                'ü' => "ue",
                'ß' => "ss",
                _ when char.IsLetterOrDigit(character) => character.ToString(),
                '&' or '+' => character.ToString(),
                _ => null,
            };

            if (replacement is null)
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(replacement);
        }

        return builder.ToString();
    }

    /// <summary>
    /// A fingerprint of what a row says (dates, partner, a Belegnummer of its own, texts, amounts, tax keys). Left out is
    /// what depends on its place in the workbook (key, row, the substitute Belegnummer „… Z7“) and the notes, which change
    /// with other rows: the same row moved by a deleted row above keeps its fingerprint, a corrected row gets another one.
    /// </summary>
    public static string Fingerabdruck(UebernahmeDateiBuchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        var text = new StringBuilder();
        void Add(object? value) => text.Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\u001f');
        Add(buchung.Art);
        Add(buchung.Abschnitt);
        Add(buchung.Anlage);
        Add(buchung.Partner?.Name);
        Add(buchung.Belegnummer);
        Add(buchung.Belegdatum?.ToString("O", CultureInfo.InvariantCulture));
        Add(buchung.Leistungsdatum?.ToString("O", CultureInfo.InvariantCulture));
        Add(buchung.Zahlungsdatum?.ToString("O", CultureInfo.InvariantCulture));
        Add(buchung.Notiz);
        foreach (var position in buchung.Positionen ?? [])
        {
            Add(position?.Bezeichnung);
            Add(position?.Steuerschluessel);
            Add(position?.Netto?.ToString("0.00", CultureInfo.InvariantCulture));
            Add(position?.Umsatzsteuer?.ToString("0.00", CultureInfo.InvariantCulture));
            Add(position?.Brutto?.ToString("0.00", CultureInfo.InvariantCulture));
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void PruefeZeile(int jahr, int quartal, UebernahmeDateiBuchung? buchung, Jahresregelwerk regelwerk, HashSet<string> keys, List<UebernahmeFehler> fehler)
    {
        if (buchung is null)
        {
            fehler.Add(new UebernahmeFehler(QuartalLabel(quartal), "buchung", FieldErrorCode.Required));
            return;
        }

        var ort = Ort(quartal, buchung);
        void Add(string feld, FieldErrorCode code, int? limit = null) => fehler.Add(new UebernahmeFehler(ort, feld, code, limit));

        if (string.IsNullOrWhiteSpace(buchung.Key))
        {
            Add("key", FieldErrorCode.Required);
        }
        else if (buchung.Key.Length > UebernahmeZeile.KeyMaxLength)
        {
            Add("key", FieldErrorCode.TooLong, UebernahmeZeile.KeyMaxLength);
        }
        else if (!keys.Add(buchung.Key))
        {
            Add("key", FieldErrorCode.Duplicate);
        }

        if (buchung.Abschnitt is null)
        {
            Add("abschnitt", FieldErrorCode.Required);
        }

        if (buchung.Art is null)
        {
            Add("art", FieldErrorCode.Required);
        }
        else if (buchung.Abschnitt is UebernahmeAbschnitt.Einnahmen && buchung.Art != BuchungArt.Einnahme
            || buchung.Abschnitt is UebernahmeAbschnitt.Ausgaben && buchung.Art != BuchungArt.Ausgabe)
        {
            Add("art", FieldErrorCode.Inconsistent);
        }

        if (buchung.Zahlungsdatum is not { } zahlung)
        {
            Add("zahlungsdatum", FieldErrorCode.Required);
        }
        else if (zahlung.Year < jahr - 1 || zahlung.Year > jahr + 1)
        {
            Add("zahlungsdatum", FieldErrorCode.OutOfRange);
        }

        if (buchung.Belegdatum is null)
        {
            Add("belegdatum", FieldErrorCode.Required);
        }

        if (buchung.Abschnitt == UebernahmeAbschnitt.Eigenleistung)
        {
            // Never handed in: what else it says does not matter.
            return;
        }

        if (string.IsNullOrWhiteSpace(buchung.Partner?.Name))
        {
            Add("partner", FieldErrorCode.Required);
        }
        else if (buchung.Partner.Name.Trim().Length > Limits.Name)
        {
            Add("partner", FieldErrorCode.TooLong, Limits.Name);
        }

        var nummer = (buchung.Belegnummer ?? buchung.BelegnummerVorschlag)?.Trim();
        if (string.IsNullOrEmpty(nummer))
        {
            Add("belegnummer", FieldErrorCode.Required);
        }
        else if (nummer.Length > Limits.Number)
        {
            Add("belegnummer", FieldErrorCode.TooLong, Limits.Number);
        }

        var positionen = buchung.Positionen ?? [];
        if (positionen.Count == 0)
        {
            Add("positionen", FieldErrorCode.Required);
        }
        else if (positionen.Count > Buchung.MaxPositionen)
        {
            Add("positionen", FieldErrorCode.TooMany, Buchung.MaxPositionen);
        }

        var kind = buchung.Art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        foreach (var position in positionen)
        {
            if (position is null)
            {
                Add("positionen", FieldErrorCode.Required);
                continue;
            }

            if (position.Bezeichnung is { Length: > Limits.Text })
            {
                Add("bezeichnung", FieldErrorCode.TooLong, Limits.Text);
            }

            if (position.Netto is not { } netto || position.Umsatzsteuer is not { } ust || position.Brutto is not { } brutto)
            {
                Add("betrag", FieldErrorCode.Required);
            }
            else if (Math.Abs(netto) >= Checker.MaxMoney || Math.Abs(ust) >= Checker.MaxMoney || Math.Abs(brutto) >= Checker.MaxMoney)
            {
                Add("betrag", FieldErrorCode.OutOfRange);
            }
            else if (netto != decimal.Round(netto, 2) || ust != decimal.Round(ust, 2) || brutto != decimal.Round(brutto, 2))
            {
                Add("betrag", FieldErrorCode.NotWholeCents);
            }
            else if (netto + ust != brutto)
            {
                Add("betrag", FieldErrorCode.AmountsDoNotAddUp);
            }

            if (string.IsNullOrWhiteSpace(position.Steuerschluessel))
            {
                Add("steuerschluessel", FieldErrorCode.Required);
            }
            else if (buchung.Art is not null && !regelwerk.SteuerschluesselFor(kind).Any(key => key.Code == position.Steuerschluessel))
            {
                Add("steuerschluessel", FieldErrorCode.NotInRegelwerk);
            }
        }
    }
}
