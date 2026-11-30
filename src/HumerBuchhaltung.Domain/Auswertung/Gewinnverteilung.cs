using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>A part of the year in which one distribution key applies, from and to a day, both included.</summary>
public sealed record VerteilungsAbschnitt(DateOnly Von, DateOnly Bis, int Tage, IReadOnlyList<BeteiligungsAnteil> Anteile);

/// <summary>
/// What one Beteiligter gets of the result: <see cref="Betrag"/> to the cent (before the Grundfreibetrag), the part of the
/// Grundfreibetrag of the business that goes with it, and the share after it.
/// </summary>
public sealed record Gewinnanteil(Guid PersonId, decimal Betrag, decimal Grundfreibetrag)
{
    /// <summary>The share of the result after the Grundfreibetrag.</summary>
    public decimal NachGrundfreibetrag => Betrag - Grundfreibetrag;
}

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
/// <para>
/// <b>Grundfreibetrag</b>: the Grundfreibetrag of the business as a whole (<see cref="GrundfreibetragRegel.Betrag"/>, the
/// highest base applying once for the whole Mandant) is divided by the shares of the profit in the same way, so that the
/// parts add up to it to the cent. Nothing for a loss.
/// </para>
/// </summary>
/// <param name="Abschnitte">The parts of the year with their key, in order; empty when no key is valid in the year.</param>
/// <param name="Anteile">One per person named in any part, in the order given.</param>
/// <param name="Grundfreibetrag">The rule of the Grundfreibetrag, or null when none was given.</param>
/// <param name="GrundfreibetragGesamt">The Grundfreibetrag of the business as a whole; zero without rule or for a loss.</param>
public sealed record Gewinnverteilung(
    int Jahr,
    int TageImJahr,
    IReadOnlyList<VerteilungsAbschnitt> Abschnitte,
    IReadOnlyList<Gewinnanteil> Anteile,
    GrundfreibetragRegel? Grundfreibetrag,
    decimal GrundfreibetragGesamt = 0m)
{
    /// <summary>The days of the year a key applies to.</summary>
    public int TageVerteilt => Abschnitte.Sum(abschnitt => abschnitt.Tage);

    /// <summary>The shares changed during the year: the result is divided by days.</summary>
    public bool Unterjaehrig => Abschnitte.Count > 1;

    public static Gewinnverteilung Berechnen(int jahr, decimal ergebnis, IReadOnlyList<BeteiligungsAnteil> beteiligungen, GrundfreibetragRegel? grundfreibetrag = null)
    {
        ArgumentNullException.ThrowIfNull(beteiligungen);
        var ersterTag = new DateOnly(jahr, 1, 1);
        var letzterTag = new DateOnly(jahr, 12, 31);
        var abschnitte = AbschnitteImJahr(ersterTag, letzterTag, beteiligungen);
        var personen = beteiligungen.Select(anteil => anteil.PersonId).Distinct().Where(person => abschnitte.Any(abschnitt => abschnitt.Anteile.Any(anteil => anteil.PersonId == person))).ToList();
        var tage = abschnitte.Sum(abschnitt => abschnitt.Tage);
        var betraege = Verteilen(
            ergebnis,
            [.. personen.Select(person => abschnitte.Sum(abschnitt => ergebnis * abschnitt.Tage * abschnitt.Anteile.Where(anteil => anteil.PersonId == person).Sum(anteil => anteil.Prozent)) / (100m * tage))]);

        // The Grundfreibetrag of the whole business, divided by the shares of the profit.
        var gesamt = grundfreibetrag?.Betrag(ergebnis) ?? 0m;
        var freibetraege = gesamt == 0m || personen.Count == 0
            ? new decimal[personen.Count]
            : Verteilen(gesamt, [.. betraege.Select(betrag => gesamt * betrag / ergebnis)]);

        return new Gewinnverteilung(
            jahr,
            letzterTag.DayNumber - ersterTag.DayNumber + 1,
            abschnitte,
            [.. personen.Select((person, index) => new Gewinnanteil(person, betraege[index], freibetraege[index]))],
            grundfreibetrag,
            personen.Count == 0 ? 0m : gesamt);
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

    /// <summary>Exact parts of <paramref name="summe"/>, cut to the cent; the cents missing go by the largest remainder, on a tie to the one named first.</summary>
    private static decimal[] Verteilen(decimal summe, decimal[] genau)
    {
        var abgeschnitten = genau.Select(betrag => Math.Truncate(betrag * 100m) / 100m).ToArray();
        var fehlendeCent = (int)((summe - abgeschnitten.Sum()) * 100m);
        if (genau.Length == 0 || fehlendeCent == 0)
        {
            return abgeschnitten;
        }

        var reihenfolge = Enumerable.Range(0, genau.Length)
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
