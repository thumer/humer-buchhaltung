using System.Globalization;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Uebernahme;

/// <param name="Unklar">The text names a year or number that belongs to no month or quarter it names, so the period may be wider.</param>
internal sealed record Zeitraum(DateOnly Von, DateOnly Bis, bool Unklar = false)
{
    public bool MehrereMonate => Von.Year != Bis.Year || Von.Month != Bis.Month;
}

/// <summary>
/// The period a credit note pays for, as the text of a row names it: "Dez 23", "März 24",
/// "Okto-Dez23", "Jän - März 2024", "Qu324" (third quarter 2024). A month without a year takes the
/// year of the month after it in the same text, otherwise the latest such month not after the
/// payment date.
/// </summary>
internal static partial class Leistungszeitraum
{
    private static readonly (string Prefix, int Month)[] Months =
    [
        ("jän", 1), ("jan", 1), ("feb", 2), ("mär", 3), ("mar", 3), ("mrz", 3), ("apr", 4), ("mai", 5), ("jun", 6),
        ("jul", 7), ("aug", 8), ("sep", 9), ("okt", 10), ("nov", 11), ("dez", 12),
    ];

    public static Zeitraum? From(string? text, DateOnly paidOn)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // "LieferungApril" is two words run together.
        var spaced = CamelBoundary().Replace(text, " ");
        var found = new List<(int Start, int Length, int Month, int? Year, int Span)>();
        foreach (Match match in QuarterPattern().Matches(spaced))
        {
            var quarter = int.Parse(match.Groups["q"].Value, CultureInfo.InvariantCulture);
            found.Add((match.Index, match.Length, (quarter * 3) - 2, Year(match.Groups["y"]), 3));
        }

        foreach (Match match in MonthPattern().Matches(spaced))
        {
            if (found.Any(other => match.Index < other.Start + other.Length && other.Start < match.Index + match.Length))
            {
                continue;
            }

            found.Add((match.Index, match.Length, MonthOf(match.Groups["m"].Value), Year(match.Groups["y"]), 1));
        }

        if (found.Count == 0)
        {
            return null;
        }

        found.Sort((left, right) => left.Start.CompareTo(right.Start));
        var months = new List<(DateOnly First, DateOnly Last)>();
        for (var index = 0; index < found.Count; index++)
        {
            var (_, _, month, year, span) = found[index];
            year ??= YearFromLater(found, index) ?? (month <= paidOn.Month ? paidOn.Year : paidOn.Year - 1);
            var first = new DateOnly(year.Value, month, 1);
            months.Add((first, first.AddMonths(span).AddDays(-1)));
        }

        var rest = spaced;
        foreach (var (start, length, _, _, _) in found.OrderByDescending(item => item.Start))
        {
            rest = rest.Remove(start, length);
        }

        return new Zeitraum(months.Min(month => month.First), months.Max(month => month.Last), LooseNumber().IsMatch(rest));
    }

    private static int? YearFromLater(List<(int Start, int Length, int Month, int? Year, int Span)> found, int index)
    {
        for (var later = index + 1; later < found.Count; later++)
        {
            if (found[later].Year is { } year)
            {
                // "Nov - Feb 26": a month after the later one belongs to the year before.
                return found[index].Month <= found[later].Month ? year : year - 1;
            }
        }

        return null;
    }

    private static int MonthOf(string word)
    {
        var lower = word.ToLowerInvariant().Replace("ae", "ä", StringComparison.Ordinal);
        return Months.First(entry => lower.StartsWith(entry.Prefix, StringComparison.Ordinal)).Month;
    }

    private static int? Year(Group group)
    {
        if (!group.Success)
        {
            return null;
        }

        var value = int.Parse(group.Value, CultureInfo.InvariantCulture);
        return value < 100 ? 2000 + value : value;
    }

    [GeneratedRegex(@"(?<=\p{Ll})(?=\p{Lu})")]
    private static partial Regex CamelBoundary();

    [GeneratedRegex(
        @"(?<!\p{L})(?<m>jänner|jän|januar|jan|februar|feb|märz|maerz|mär|mrz|april|apr|mai|juni|jun|juli|jul|august|aug|september|sept|sep|oktober|okto|okt|november|nov|dezember|dez)\.?(?!\p{L})\s*(?<y>\d{4}|\d{2})?(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthPattern();

    [GeneratedRegex(
        @"(?<!\p{L})(?:qu(?:artal)?\.?\s*(?<q>[1-4])|q(?<q>[1-4])|(?<q>[1-4])\s*\.\s*quartal)\s*[./]?\s*(?<y>\d{4}|\d{2})?(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuarterPattern();

    [GeneratedRegex(@"(?<!\d)\d{2,4}(?!\d)")]
    private static partial Regex LooseNumber();
}
