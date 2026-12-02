using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HumerBuchhaltung.Domain.Bank;

/// <summary>
/// The fingerprint of a bank line, to recognise it in a later file: SHA-256 over Buchungsdatum, Valuta, amount, currency,
/// text (blanks collapsed) and the bank's time stamp, and the running number of that same content within the file. Two
/// truly equal lines of one day get #1 and #2 and both stay; the same statement imported twice, or a later one that repeats
/// earlier lines, finds every line again and adds none. The account is not part of it: fingerprints count per account.
/// </summary>
public static class Bankfingerabdruck
{
    /// <summary>64 hexadecimal digits.</summary>
    public const int Length = 64;

    /// <summary>The fingerprints of <paramref name="zeilen"/>, in their order.</summary>
    public static IReadOnlyList<string> Berechnen(IReadOnlyList<Bankzeile> zeilen)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        var gezaehlt = new Dictionary<string, int>(StringComparer.Ordinal);
        var ergebnis = new List<string>(zeilen.Count);
        foreach (var zeile in zeilen)
        {
            var inhalt = Inhalt(zeile);
            var nummer = gezaehlt[inhalt] = gezaehlt.GetValueOrDefault(inhalt) + 1;
            var bytes = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{inhalt}|#{nummer}"));
            ergebnis.Add(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }

        return ergebnis;
    }

    private static string Inhalt(Bankzeile zeile) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{zeile.Buchungsdatum:yyyy-MM-dd}|{zeile.Valuta:yyyy-MM-dd}|{zeile.Betrag:0.00}|{zeile.Waehrung}|{Buchungstext.Normalisieren(zeile.Text)}|{zeile.BankZeitstempel}");
}

/// <summary>What the duplicate check says about a line of a new file.</summary>
public enum Dublettenstand
{
    /// <summary>Not stored yet: imported.</summary>
    Neu,

    /// <summary>The same line is stored already (same fingerprint): never imported again.</summary>
    SchonVorhanden,

    /// <summary>
    /// Not the same fingerprint, but a stored line of the account has the same day and amount and no line of this file is it
    /// exactly: possibly the same booking read another way (PDF after CSV, a time stamp the bank changed). Imported only when a
    /// person says so.
    /// </summary>
    Fraglich,
}

/// <summary>A line stored already, as far as the check needs it.</summary>
public sealed record GespeicherteBankzeile(Guid Id, string Fingerabdruck, DateOnly Buchungsdatum, decimal Betrag, string Text);

/// <summary>The verdict on the line at <see cref="Index"/> of the file; <see cref="VorhandeneId"/> is the stored line it is, or may be.</summary>
public sealed record Dublettenbefund(int Index, string Fingerabdruck, Dublettenstand Stand, Guid? VorhandeneId);

/// <summary>Sorts the lines of a new file into new, known and questionable (<see cref="Dublettenstand"/>).</summary>
public static class Dublettenpruefung
{
    public static IReadOnlyList<Dublettenbefund> Pruefen(IReadOnlyList<Bankzeile> zeilen, IReadOnlyList<GespeicherteBankzeile> gespeichert)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        ArgumentNullException.ThrowIfNull(gespeichert);
        var fingerabdruecke = Bankfingerabdruck.Berechnen(zeilen);
        var bekannt = gespeichert.ToDictionary(zeile => zeile.Fingerabdruck, StringComparer.Ordinal);
        var verbraucht = new HashSet<Guid>();
        var befunde = new Dublettenbefund?[zeilen.Count];
        for (var index = 0; index < zeilen.Count; index++)
        {
            if (bekannt.TryGetValue(fingerabdruecke[index], out var vorhanden))
            {
                befunde[index] = new Dublettenbefund(index, fingerabdruecke[index], Dublettenstand.SchonVorhanden, vorhanden.Id);
                verbraucht.Add(vorhanden.Id);
            }
        }

        // Per day and amount: the stored lines no line of the file is exactly, against the lines of the file that are none of
        // the stored ones. As many of those as there are such stored lines are questionable, the most similar first.
        var restGespeichert = gespeichert
            .Where(zeile => !verbraucht.Contains(zeile.Id))
            .GroupBy(zeile => (zeile.Buchungsdatum, zeile.Betrag))
            .ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.ToList());
        var offen = Enumerable.Range(0, zeilen.Count)
            .Where(index => befunde[index] is null)
            .GroupBy(index => (zeilen[index].Buchungsdatum, zeilen[index].Betrag));
        foreach (var gruppe in offen)
        {
            var kandidaten = restGespeichert.GetValueOrDefault(gruppe.Key) ?? [];
            foreach (var index in gruppe.OrderByDescending(index => kandidaten.Any(zeile => GleicherText(zeile.Text, zeilen[index].Text))).ThenBy(index => index))
            {
                var passend = kandidaten.FirstOrDefault(zeile => GleicherText(zeile.Text, zeilen[index].Text)) ?? kandidaten.FirstOrDefault();
                if (passend is null)
                {
                    befunde[index] = new Dublettenbefund(index, fingerabdruecke[index], Dublettenstand.Neu, null);
                    continue;
                }

                kandidaten.Remove(passend);
                befunde[index] = new Dublettenbefund(index, fingerabdruecke[index], Dublettenstand.Fraglich, passend.Id);
            }
        }

        return [.. befunde.Select(befund => befund!)];
    }

    private static bool GleicherText(string links, string rechts) =>
        string.Equals(Buchungstext.Vergleichsform(links), Buchungstext.Vergleichsform(rechts), StringComparison.Ordinal);
}
