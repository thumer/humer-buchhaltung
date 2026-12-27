using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Belege;

/// <summary>
/// The Stammdaten of a Geschäftspartner the Mandant does not have yet, as read off a Beleg. Only a proposal: a person creates
/// the partner. <see cref="Country"/> is empty where the document does not say it, because it decides how Umsatzsteuer is treated.
/// </summary>
public sealed record PartnerVorschlag(
    string Name,
    string? Uid,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    IReadOnlyList<string> Ibans);

/// <summary>
/// Turns name, UID, address and IBAN as printed into the fields of a Geschäftspartner. Pure: no database, no service. What
/// does not pass the checks of the Stammdaten, or cannot be told apart, is left out rather than guessed.
/// </summary>
public static partial class PartnerVorschlagRegeln
{
    private static readonly Dictionary<string, string> Laender = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Österreich"] = "AT",
        ["Oesterreich"] = "AT",
        ["Austria"] = "AT",
        ["Deutschland"] = "DE",
        ["Germany"] = "DE",
        ["Schweiz"] = "CH",
        ["Switzerland"] = "CH",
        ["Suisse"] = "CH",
        ["Liechtenstein"] = "LI",
        ["Italien"] = "IT",
        ["Italia"] = "IT",
        ["Italy"] = "IT",
        ["Tschechien"] = "CZ",
        ["Czech Republic"] = "CZ",
        ["Czechia"] = "CZ",
        ["Slowakei"] = "SK",
        ["Slovakia"] = "SK",
        ["Slowenien"] = "SI",
        ["Slovenia"] = "SI",
        ["Ungarn"] = "HU",
        ["Hungary"] = "HU",
        ["Polen"] = "PL",
        ["Poland"] = "PL",
        ["Niederlande"] = "NL",
        ["Netherlands"] = "NL",
        ["The Netherlands"] = "NL",
        ["Nederland"] = "NL",
        ["Belgien"] = "BE",
        ["Belgium"] = "BE",
        ["Luxemburg"] = "LU",
        ["Luxembourg"] = "LU",
        ["Frankreich"] = "FR",
        ["France"] = "FR",
        ["Spanien"] = "ES",
        ["Spain"] = "ES",
        ["España"] = "ES",
        ["Dänemark"] = "DK",
        ["Denmark"] = "DK",
        ["Schweden"] = "SE",
        ["Sweden"] = "SE",
        ["Irland"] = "IE",
        ["Ireland"] = "IE",
        ["Vereinigtes Königreich"] = "GB",
        ["United Kingdom"] = "GB",
        ["Großbritannien"] = "GB",
        ["USA"] = "US",
        ["United States"] = "US",
        ["Vereinigte Staaten"] = "US",
        ["China"] = "CN",
    };

    /// <summary>The countries whose letters may stand before a UID or, as „D-01067“, before a postal code.</summary>
    private static readonly HashSet<string> Kuerzel = new(StringComparer.Ordinal)
    {
        "AT", "BE", "BG", "CH", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GB", "GR", "HR", "HU", "IE", "IT", "LI", "LT", "LU", "LV", "MT", "NL", "PL",
        "PT", "RO", "SE", "SI", "SK",
    };

    /// <summary>The proposal, or null without a usable name.</summary>
    public static PartnerVorschlag? Aus(string? name, string? uid, string? anschrift, string? iban)
    {
        var sauber = EineZeile(name);
        if (sauber is null || sauber.Length > Limits.Text)
        {
            return null;
        }

        var kompakteUid = BelegerkennungRegeln.KompakteUid(uid);
        if (new Checker().Uid("uid", kompakteUid).Errors.Count > 0)
        {
            kompakteUid = null;
        }

        var kompakteIban = Checker.Compact(iban);
        if (new Checker().Iban("ibans", kompakteIban).Errors.Count > 0)
        {
            kompakteIban = null;
        }

        var (strasse, plz, ort, land) = Anschrift(anschrift, sauber);
        return new PartnerVorschlag(
            sauber,
            kompakteUid,
            strasse is { Length: <= Limits.Text } ? strasse : null,
            plz,
            ort is { Length: <= Limits.Name } ? ort : null,
            land ?? LandAus(kompakteUid, plz),
            kompakteIban is null ? [] : [kompakteIban]);
    }

    /// <summary>
    /// The proposal from what a result kept before 27.12.2026 still says of the partner („Muster GmbH, UID DE…“): name and UID
    /// and with it the country, never an address. Null without a name.
    /// </summary>
    public static PartnerVorschlag? AusGelesen(string? gelesen)
    {
        const string VorUid = "UID ";
        if (string.IsNullOrWhiteSpace(gelesen) || gelesen.StartsWith(VorUid, StringComparison.Ordinal))
        {
            return null;
        }

        var trennung = gelesen.LastIndexOf(", " + VorUid, StringComparison.Ordinal);
        return trennung < 0 ? Aus(gelesen, null, null, null) : Aus(gelesen[..trennung], gelesen[(trennung + 2 + VorUid.Length)..], null, null);
    }

    /// <summary>
    /// „Beispielstraße 5, 01067 Musterstadt, Deutschland“ in its parts. Without a postal code nothing tells street and town
    /// apart: then only the country is taken.
    /// </summary>
    private static (string? Strasse, string? Plz, string? Ort, string? Land) Anschrift(string? anschrift, string name)
    {
        var teile = (anschrift ?? string.Empty)
            .Split(['\n', '\r', ',', ';', '|', '·', '•'], StringSplitOptions.RemoveEmptyEntries)
            .Select(EineZeile)
            .Where(teil => teil is not null && !string.Equals(teil, name, StringComparison.OrdinalIgnoreCase))
            .Select(teil => teil!)
            .ToList();

        string? land = null;
        for (var index = teile.Count - 1; index >= 0 && land is null; index--)
        {
            if (Laender.TryGetValue(teile[index], out var ganzer))
            {
                land = ganzer;
                teile.RemoveAt(index);
            }
            else if (Laender.Keys.FirstOrDefault(key => teile[index].EndsWith(" " + key, StringComparison.OrdinalIgnoreCase)) is { } amEnde)
            {
                land = Laender[amEnde];
                teile[index] = teile[index][..^(amEnde.Length + 1)].TrimEnd();
            }
        }

        // From the end: the town stands after the street, and a house number of four digits must not be taken for a postal code.
        for (var index = teile.Count - 1; index >= 0; index--)
        {
            if (PlzUndOrt().Match(teile[index]) is not { Success: true } treffer)
            {
                continue;
            }

            var kuerzel = treffer.Groups["land"].Value switch { "A" => "AT", "D" => "DE", var andere => andere };
            var davor = teile[index][..treffer.Index].Trim();
            var strasse = string.Join(", ", teile.Take(index).Append(davor).Where(teil => teil.Length > 0));
            return (strasse.Length == 0 ? null : strasse, treffer.Groups["plz"].Value, treffer.Groups["ort"].Value.Trim(), land ?? (Kuerzel.Contains(kuerzel) ? kuerzel : null));
        }

        return (null, null, null, land);
    }

    /// <summary>
    /// The country where the address names none: that of the UID, unless an Austrian UID stands beside a postal code Austria
    /// does not have (a firm from abroad registered here); without a UID nothing.
    /// </summary>
    private static string? LandAus(string? uid, string? plz)
    {
        if (uid is null)
        {
            return null;
        }

        var land = uid[..2] == "EL" ? "GR" : uid[..2];
        return !Kuerzel.Contains(land) || (land == "AT" && plz is { Length: not 4 }) ? null : land;
    }

    private static string? EineZeile(string? text) => Checker.Clean(Leerraum().Replace(text ?? string.Empty, " "));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Leerraum();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:(?<land>[A-Z]{1,2})[-– ]\s?)?(?<plz>\d{4,5})\s+(?<ort>\p{L}[^\d]*)$")]
    private static partial Regex PlzUndOrt();
}
