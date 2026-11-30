using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>A part of the year in which one distribution key applies, from and to a day, both included.</summary>
public sealed record VerteilungsAbschnitt(DateOnly Von, DateOnly Bis, int Tage, IReadOnlyList<BeteiligungsAnteil> Anteile);

/// <summary>
/// What one Beteiligter gets of the result: <see cref="Betrag"/> to the cent, and the Grundfreibetrag
/// that would go with it (information only; it is not deducted in this statement).
/// </summary>
public sealed record Gewinnanteil(Guid PersonId, decimal Betrag, decimal Grundfreibetrag);

/// <summary>
/// How the result of a year is divided among the Beteiligte.
/// <para>
/// <b>Shares changing during the year</b> are applied by days: each key counts for the days it is valid
/// in the year (both ends included). A distribution valid only from a day after 1 January, with none
/// before it, divides by the days from that day on (a business that starts during the year). As far as
/// known, Austrian practice does not accept a change of the distribution with effect back to the start
/// of the year (Rückwirkungsverbot); without an interim statement, dividing by time is the usual
/// simplification. Steuerberater: confirm, or say when an interim statement is needed.
/// </para>
/// <para>
/// <b>Cents</b>: each share is first cut to the cent towards zero; the cents missing to the result go
/// one each to the Beteiligte with the largest cut-off remainder, on a tie to the one named first (the
/// service names them by their share at the end of the year, largest first, then by name). So the
/// shares always add up to the result to the cent: of 1.234,57 € at 50 : 50 the first gets 617,29 €,
/// the second 617,28 €; of a loss of the same amount the first −617,29 €.
/// </para>
/// </summary>
/// <param name="Abschnitte">The parts of the year with their key, in order; empty when no key is valid in the year.</param>
/// <param name="Anteile">One per person named in any part, in the order given.</param>
/// <param name="Grundfreibetrag">The rule the information on the Grundfreibetrag uses, or null when none is known for the year.</param>
public sealed record Gewinnverteilung(
    int Jahr,
    int TageImJahr,
    IReadOnlyList<VerteilungsAbschnitt> Abschnitte,
    IReadOnlyList<Gewinnanteil> Anteile,
    GrundfreibetragRegel? Grundfreibetrag)
{
    /// <summary>The days of the year a key applies to.</summary>
    public int TageVerteilt => Abschnitte.Sum(abschnitt => abschnitt.Tage);

    /// <summary>The shares changed during the year: the result is divided by days.</summary>
    public bool Unterjaehrig => Abschnitte.Count > 1;

    public static Gewinnverteilung Berechnen(int jahr, decimal ergebnis, IReadOnlyList<BeteiligungsAnteil> beteiligungen)
    {
        ArgumentNullException.ThrowIfNull(beteiligungen);
        var ersterTag = new DateOnly(jahr, 1, 1);
        var letzterTag = new DateOnly(jahr, 12, 31);
        var abschnitte = AbschnitteImJahr(ersterTag, letzterTag, beteiligungen);
        var regel = GrundfreibetragRegel.ForJahr(jahr);
        var personen = beteiligungen.Select(anteil => anteil.PersonId).Distinct().Where(person => abschnitte.Any(abschnitt => abschnitt.Anteile.Any(anteil => anteil.PersonId == person))).ToList();
        var betraege = Verteilen(ergebnis, abschnitte, personen);

        return new Gewinnverteilung(
            jahr,
            letzterTag.DayNumber - ersterTag.DayNumber + 1,
            abschnitte,
            [.. personen.Select((person, index) => new Gewinnanteil(person, betraege[index], regel?.Fuer(ergebnis, betraege[index]) ?? 0m))],
            regel);
    }

    private static List<VerteilungsAbschnitt> AbschnitteImJahr(DateOnly ersterTag, DateOnly letzterTag, IReadOnlyList<BeteiligungsAnteil> beteiligungen)
    {
        var schluessel = beteiligungen
            .GroupBy(anteil => anteil.GueltigAb)
            .OrderBy(group => group.Key)
            .Select(group => (GueltigAb: group.Key, Anteile: (IReadOnlyList<BeteiligungsAnteil>)[.. group]))
            .ToList();
        foreach (var (gueltigAb, anteile) in schluessel)
        {
            if (anteile.Sum(anteil => anteil.Prozent) != 100m || anteile.Any(anteil => anteil.Prozent <= 0m))
            {
                throw new ArgumentException($"The distribution valid from {gueltigAb:yyyy-MM-dd} does not add up to 100 %.", nameof(beteiligungen));
            }
        }

        // The key valid on 1 January, then every key that starts during the year.
        var imJahr = schluessel.Where(entry => entry.GueltigAb > ersterTag && entry.GueltigAb <= letzterTag).ToList();
        var amAnfang = schluessel.LastOrDefault(entry => entry.GueltigAb <= ersterTag);
        if (amAnfang.Anteile is not null)
        {
            imJahr.Insert(0, (ersterTag, amAnfang.Anteile));
        }

        var abschnitte = new List<VerteilungsAbschnitt>();
        for (var index = 0; index < imJahr.Count; index++)
        {
            var von = imJahr[index].GueltigAb;
            var bis = index + 1 < imJahr.Count ? imJahr[index + 1].GueltigAb.AddDays(-1) : letzterTag;
            abschnitte.Add(new VerteilungsAbschnitt(von, bis, bis.DayNumber - von.DayNumber + 1, imJahr[index].Anteile));
        }

        return abschnitte;
    }

    /// <summary>Exact shares by days, cut to the cent; the cents missing go by the largest remainder.</summary>
    private static decimal[] Verteilen(decimal ergebnis, List<VerteilungsAbschnitt> abschnitte, List<Guid> personen)
    {
        var tage = abschnitte.Sum(abschnitt => abschnitt.Tage);
        var genau = personen
            .Select(person => abschnitte.Sum(abschnitt => ergebnis * abschnitt.Tage * abschnitt.Anteile.Where(anteil => anteil.PersonId == person).Sum(anteil => anteil.Prozent)) / (100m * tage))
            .ToArray();
        var abgeschnitten = genau.Select(betrag => Math.Truncate(betrag * 100m) / 100m).ToArray();
        var fehlendeCent = (int)((ergebnis - abgeschnitten.Sum()) * 100m);
        if (personen.Count == 0 || fehlendeCent == 0)
        {
            return abgeschnitten;
        }

        var reihenfolge = Enumerable.Range(0, personen.Count)
            .OrderByDescending(index => Math.Abs(genau[index] - abgeschnitten[index]))
            .ThenBy(index => index)
            .ToList();
        var cent = Math.Sign(fehlendeCent) * 0.01m;
        for (var schritt = 0; schritt < Math.Abs(fehlendeCent); schritt++)
        {
            abgeschnitten[reihenfolge[schritt % reihenfolge.Count]] += cent;
        }

        return abgeschnitten;
    }
}

/// <summary>
/// The Grundfreibetrag of the Gewinnfreibetrag (§ 10 EStG), as information beside the shares: a part of
/// the profit that stays free of income tax without any investment. It is not deducted in this
/// statement, because it belongs to each Beteiligter as a natural person and is claimed in the
/// declaration (for a partnership as part of the shares in the Feststellung), and because its limit
/// applies per person over all their businesses. For a partnership the limit is divided by the shares
/// of the profit. Only years whose figures are known are given; for others there is no information.
/// Steuerberater: confirm the figures of each year and whether the information is wanted.
/// </summary>
/// <param name="Prozent">Share of the profit that is free.</param>
/// <param name="HoechstBemessungsgrundlage">The profit up to which the share applies, for the partnership as a whole.</param>
public sealed record GrundfreibetragRegel(decimal Prozent, decimal HoechstBemessungsgrundlage)
{
    /// <summary>15 % of a profit up to 33.000 € since 2024 (as far as known; Steuerberater: confirm for 2025 and 2026).</summary>
    public static GrundfreibetragRegel? ForJahr(int jahr) => jahr is >= 2024 and <= 2026 ? new GrundfreibetragRegel(15m, 33_000m) : null;

    /// <summary>
    /// The Grundfreibetrag of a share <paramref name="anteil"/> of the profit <paramref name="ergebnis"/>:
    /// the percentage of the share, the share counting at most with its part of the highest base. Zero for a loss.
    /// </summary>
    public decimal Fuer(decimal ergebnis, decimal anteil)
    {
        if (ergebnis <= 0m || anteil <= 0m)
        {
            return 0m;
        }

        var bemessung = ergebnis <= HoechstBemessungsgrundlage ? anteil : anteil * HoechstBemessungsgrundlage / ergebnis;
        return MoneyRounding.ToCents(bemessung * Prozent / 100m);
    }
}
