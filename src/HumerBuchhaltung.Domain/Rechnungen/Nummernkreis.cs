using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Rechnungen;

/// <summary>
/// How the invoice numbers of a Mandant look: a pattern with the year and the running number of that year, the running
/// number with at least <see cref="Mindeststellen"/> digits. „{Jahr}-{Nummer}“ with three digits gives „2027-001“;
/// „{Jahr}{Nummer}“ with two gives „202701“, the year directly followed by the number. The running number starts at 1 in
/// every year and has no gaps (§ 11 Abs. 1 Z 3 lit. h UStG asks for „eine fortlaufende Nummer mit einer oder mehreren
/// Zahlenreihen“; the year is the Zahlenreihe). Literal text may stand around the placeholders – letters and the separators
/// „-“, „/“, „.“, „_“ and blank, never digits, so that a number can always be read back unambiguously.
/// </summary>
public sealed partial class Nummernkreis
{
    public const string Jahr = "{Jahr}";
    public const string Nummer = "{Nummer}";
    public const string StandardMuster = "{Jahr}-{Nummer}";
    public const int StandardMindeststellen = 3;
    public const int MusterMaxLength = 30;
    public const int MaxMindeststellen = 6;

    /// <summary>The highest running number of a year; far beyond what a small business writes.</summary>
    public const int MaxLaufendeNummer = 999_999;

    private readonly Regex _leser;

    public Nummernkreis(string muster, int mindeststellen)
    {
        if (Pruefen("muster", muster, mindeststellen).Count > 0)
        {
            throw new ArgumentException($"'{muster}' with {mindeststellen} digits is no valid pattern of invoice numbers; check it with Pruefen first.", nameof(muster));
        }

        Muster = muster.Trim();
        Mindeststellen = mindeststellen;
        var regex = new StringBuilder("^");
        foreach (var (literal, platzhalter) in Teile(Muster))
        {
            regex.Append(Regex.Escape(literal));
            regex.Append(platzhalter switch
            {
                Jahr => "(?<jahr>[0-9]{4})",
                Nummer => "(?<nummer>[0-9]+)",
                _ => string.Empty,
            });
        }

        _leser = new Regex(regex.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    public static Nummernkreis Standard { get; } = new(StandardMuster, StandardMindeststellen);

    public string Muster { get; }

    public int Mindeststellen { get; }

    /// <summary>Whether a pattern with this many digits can be used; the errors name <paramref name="feld"/> and „mindeststellen“.</summary>
    public static IReadOnlyList<FieldError> Pruefen(string feld, string? muster, int? mindeststellen)
    {
        var check = new Checker();
        if (mindeststellen is not { } stellen || stellen < 1 || stellen > MaxMindeststellen)
        {
            check.Add("mindeststellen", FieldErrorCode.OutOfRange);
        }

        var text = Checker.Clean(muster);
        if (text is null)
        {
            return check.Add(feld, FieldErrorCode.Required).Errors;
        }

        if (text.Length > MusterMaxLength)
        {
            return check.Add(feld, FieldErrorCode.TooLong, MusterMaxLength).Errors;
        }

        var teile = Teile(text).ToList();
        var jahre = teile.Count(teil => teil.Platzhalter == Jahr);
        var nummern = teile.Count(teil => teil.Platzhalter == Nummer);
        var unbekannt = teile.Any(teil => teil.Platzhalter is { } platzhalter && platzhalter is not (Jahr or Nummer));
        if (jahre != 1 || nummern != 1 || unbekannt || teile.Any(teil => !Literal().IsMatch(teil.Literal)))
        {
            check.Add(feld, FieldErrorCode.InvalidValue);
        }

        return check.Errors;
    }

    /// <summary>The number of running number <paramref name="laufend"/> in <paramref name="jahr"/>.</summary>
    public string Formatieren(int jahr, int laufend)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jahr, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jahr, 2100);
        ArgumentOutOfRangeException.ThrowIfLessThan(laufend, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(laufend, MaxLaufendeNummer);
        return Muster
            .Replace(Jahr, jahr.ToString("D4", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(Nummer, laufend.ToString("D" + Mindeststellen.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads a number back: its year and running number, when <paramref name="nummer"/> is exactly what this pattern writes
    /// for them. A number written outside the application in another form gives false; it then occupies no running number.
    /// </summary>
    public bool TryLesen(string? nummer, out int jahr, out int laufend)
    {
        jahr = 0;
        laufend = 0;
        var text = Checker.Clean(nummer);
        if (text is null || _leser.Match(text) is not { Success: true } match)
        {
            return false;
        }

        if (!int.TryParse(match.Groups["jahr"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var j)
            || !int.TryParse(match.Groups["nummer"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            || j is < 2000 or > 2100 || n is < 1 or > MaxLaufendeNummer
            || Formatieren(j, n) != text)
        {
            return false;
        }

        jahr = j;
        laufend = n;
        return true;
    }

    /// <summary>The next running number of a year: one above the highest taken, or 1.</summary>
    public static int Naechste(IEnumerable<int> vergeben)
    {
        ArgumentNullException.ThrowIfNull(vergeben);
        var hoechste = vergeben.DefaultIfEmpty(0).Max();
        return hoechste >= MaxLaufendeNummer
            ? throw new InvalidOperationException("The number range of the year is exhausted.")
            : hoechste + 1;
    }

    private static IEnumerable<(string Literal, string? Platzhalter)> Teile(string muster)
    {
        var rest = muster;
        while (rest.Length > 0)
        {
            var start = rest.IndexOf('{', StringComparison.Ordinal);
            if (start < 0)
            {
                yield return (rest, null);
                yield break;
            }

            var ende = rest.IndexOf('}', start);
            if (ende < 0)
            {
                // An opening brace without its end is literal text, which the check refuses.
                yield return (rest, null);
                yield break;
            }

            yield return (rest[..start], rest[start..(ende + 1)]);
            rest = rest[(ende + 1)..];
        }
    }

    [GeneratedRegex("^[A-Za-z/._ \\-]*$")]
    private static partial Regex Literal();
}
