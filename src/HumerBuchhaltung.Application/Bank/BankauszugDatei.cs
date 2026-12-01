using System.Text.RegularExpressions;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Bank;

/// <summary>
/// What a statement file may be, decided by its content (<see cref="UploadCheck"/>), never by its name: a PDF by its
/// signature, a CSV as text without signature – whether it is the CSV of ELBA, the reader decides line by line. Pictures and
/// other known kinds are refused. The name is only searched for the IBAN the bank puts into it, to compare with the account;
/// it is neither kept nor logged.
/// </summary>
public static partial class BankauszugDatei
{
    /// <summary>A statement of years has a few hundred KB; 5 MB leaves room and keeps a wrong file from filling memory.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>The kind of statement by the first bytes; null for a file that is neither (a picture, an archive).</summary>
    public static BankauszugArt? Art(ReadOnlySpan<byte> anfang)
    {
        if (anfang.IsEmpty)
        {
            return null;
        }

        return UploadCheck.Detect(anfang) switch
        {
            UploadKind.Pdf => BankauszugArt.Pdf,
            null when !SiehtBinaerAus(anfang) => BankauszugArt.Csv,
            _ => null,
        };
    }

    /// <summary>
    /// The IBAN in the name of the file, as ELBA names its export („meinElba_umsaetze_AT…_…csv“), when it is a valid one;
    /// otherwise null. Compact, upper case.
    /// </summary>
    public static string? IbanAusDateiname(string? dateiname)
    {
        if (string.IsNullOrWhiteSpace(dateiname))
        {
            return null;
        }

        foreach (Match match in IbanImNamen().Matches(dateiname.ToUpperInvariant()))
        {
            if (new Checker().Iban("iban", match.Value).Errors.Count == 0)
            {
                return match.Value;
            }
        }

        return null;
    }

    /// <summary>Whether the IBAN a file names belongs to the account; true when the file names none.</summary>
    public static bool PasstZumKonto(string? dateiIban, string kontoIban) =>
        dateiIban is null || string.Equals(Buchungstext.Kompakt(dateiIban), Buchungstext.Kompakt(kontoIban), StringComparison.Ordinal);

    /// <summary>The last four characters of an IBAN, enough to tell two accounts apart in a sentence.</summary>
    public static string Ende(string iban) => iban.Length <= 4 ? iban : iban[^4..];

    private static bool SiehtBinaerAus(ReadOnlySpan<byte> anfang)
    {
        foreach (var b in anfang)
        {
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{2}\d{2}[A-Z0-9]{11,30}(?![A-Z0-9])")]
    private static partial Regex IbanImNamen();
}
