using System.Globalization;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// Comparing Belegnummern as a person does: a document says „0000123456“, the bank statement says „123456“, a form was
/// typed with a blank or a dash. Leading zeros of a group of digits, blanks, separators and upper or lower case make no
/// difference. Nothing here changes a stored number; it is only for finding what belongs together.
/// </summary>
public static partial class Belegnummern
{
    /// <summary>A number counts only with this many characters and a digit, so that „1“ or „Juni“ never match by chance.</summary>
    public const int MinLaenge = 4;

    /// <summary>A number found only at the start of a longer group of digits counts from this length on.</summary>
    private const int MinLaengeAmAnfang = 6;

    /// <summary>
    /// What a Buchung made from a bank line is called when the line names no document: „Bank“ and the day of the line. It
    /// says that there is no number of a Beleg, so it is never compared or looked for as one
    /// (<see cref="IsBankPlaceholder"/>).
    /// </summary>
    public static string BankPlaceholder(DateOnly day) => $"Bank {day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>Whether this stands for „no number“ (<see cref="BankPlaceholder"/>): two such Buchungen of one day are not one document.</summary>
    public static bool IsBankPlaceholder(string? belegnummer) => belegnummer is not null && BankUndTag().IsMatch(belegnummer.Trim());

    /// <summary>
    /// The number as it is compared: letters and digits only, upper case, each group of digits without its leading zeros
    /// („RE-2026/0042“ becomes „RE202642“, „0000123456“ becomes „123456“). Empty for nothing and for
    /// <see cref="BankPlaceholder"/>.
    /// </summary>
    public static string Vergleichsform(string? belegnummer) =>
        string.IsNullOrWhiteSpace(belegnummer) || IsBankPlaceholder(belegnummer) ? string.Empty : Normalform(belegnummer);

    private static string Normalform(string text)
    {
        var ohneNullen = FuehrendeNullen().Replace(text, string.Empty);
        return NichtAlphanumerisch().Replace(ohneNullen, string.Empty).ToUpperInvariant();
    }

    /// <summary>Whether both name the same document. Two missing numbers are not the same.</summary>
    public static bool Gleich(string? eine, string? andere)
    {
        var links = Vergleichsform(eine);
        return links.Length > 0 && string.Equals(links, Vergleichsform(andere), StringComparison.Ordinal);
    }

    /// <summary>Whether the number is long and distinctive enough to be looked for in a text.</summary>
    public static bool Suchbar(string? belegnummer)
    {
        var nummer = Vergleichsform(belegnummer);
        return nummer.Length >= MinLaenge && nummer.Any(char.IsAsciiDigit);
    }

    /// <summary>
    /// Whether the number stands in a free text such as the text of a bank line. A number of digits only has to be a whole
    /// group of digits of the text, or – from six digits on – its start, because a bank often prints the date right after
    /// the number and a blank in between gets lost. A number with letters is looked for without separators.
    /// </summary>
    public static bool ImText(string? belegnummer, string? text)
    {
        if (!Suchbar(belegnummer) || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var nummer = Vergleichsform(belegnummer);
        if (!nummer.All(char.IsAsciiDigit))
        {
            return Normalform(text).Contains(nummer, StringComparison.Ordinal);
        }

        if (Ziffernfolgen().Matches(text).Any(folge => OhneNullen(folge.Value) == nummer))
        {
            return true;
        }

        // A blank inside the number, or none between the number and what follows it.
        var zusammengezogen = LeerZwischenZiffern().Replace(text, string.Empty);
        return nummer.Length >= MinLaengeAmAnfang
            && Ziffernfolgen().Matches(zusammengezogen).Any(folge => OhneNullen(folge.Value).StartsWith(nummer, StringComparison.Ordinal));
    }

    private static string OhneNullen(string ziffern)
    {
        var ohne = ziffern.TrimStart('0');
        return ohne.Length == 0 ? "0" : ohne;
    }

    [GeneratedRegex(@"^Bank [0-9]{2}\.[0-9]{2}\.[0-9]{4}$")]
    private static partial Regex BankUndTag();

    [GeneratedRegex("(?<![0-9])0+(?=[0-9])")]
    private static partial Regex FuehrendeNullen();

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NichtAlphanumerisch();

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Ziffernfolgen();

    [GeneratedRegex(@"(?<=[0-9])\s+(?=[0-9])")]
    private static partial Regex LeerZwischenZiffern();
}
