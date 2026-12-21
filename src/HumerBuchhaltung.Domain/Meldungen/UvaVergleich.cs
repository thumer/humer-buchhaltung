using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Meldungen;

/// <summary>
/// A Kennzahl whose figure from today's data differs from the figure reported. A Kennzahl the
/// report or today's form does not have counts as zero there.
/// </summary>
public sealed record UvaKennzahlAbweichung(string Kennzahl, decimal Gemeldet, decimal Heute, decimal? GemeldetSteuer, decimal? HeuteSteuer)
{
    /// <summary>Today minus reported: what a Berichtigung adds to the figure.</summary>
    public decimal Differenz => Heute - Gemeldet;

    /// <summary>The same for the tax column; null where neither side has one.</summary>
    public decimal? SteuerDifferenz => GemeldetSteuer is null && HeuteSteuer is null ? null : (HeuteSteuer ?? 0m) - (GemeldetSteuer ?? 0m);
}

/// <summary>
/// One Kennzahl as reported, as the books give it now (<see cref="LautBuechern"/>, calculated by the rule set), and the
/// difference. A Kennzahl the report or today's form does not have counts as zero there. A difference is no error: it is what
/// a Berichtigung or the annual declaration settles.
/// </summary>
public sealed record UvaKennzahlVergleich(string Kennzahl, decimal Gemeldet, decimal LautBuechern, decimal? GemeldetSteuer, decimal? LautBuechernSteuer)
{
    /// <summary>By the books minus reported.</summary>
    public decimal Differenz => LautBuechern - Gemeldet;

    /// <summary>The same for the tax column; null where neither side has one.</summary>
    public decimal? SteuerDifferenz => GemeldetSteuer is null && LautBuechernSteuer is null ? null : (LautBuechernSteuer ?? 0m) - (GemeldetSteuer ?? 0m);

    public bool HatUnterschied => Differenz != 0m || (SteuerDifferenz ?? 0m) != 0m;
}

/// <summary>Kennzahl 095 as reported and by the books now, both signed (positive Zahllast, negative Guthaben), and the difference.</summary>
public sealed record UvaErgebnisVergleich(decimal Gemeldet, decimal LautBuechern)
{
    /// <summary>By the books minus reported: positive means more to pay (or less credit) than reported.</summary>
    public decimal Differenz => LautBuechern - Gemeldet;
}

/// <summary>
/// A report (or the reports of a year, added up) against the books: every Kennzahl in the order of the form with what was
/// reported, what the books give now and the difference, and the same for Kennzahl 095.
/// </summary>
public sealed record UvaMeldungsvergleich(IReadOnlyList<UvaKennzahlVergleich> Kennzahlen, UvaErgebnisVergleich Ergebnis)
{
    public bool HatUnterschied => Ergebnis.Differenz != 0m || Kennzahlen.Any(kennzahl => kennzahl.HatUnterschied);
}

/// <summary>
/// Between a calculated UVA and the snapshot of a report: what is stored when a period is reported,
/// and where today's data differ from what was reported.
/// </summary>
public static class UvaVergleich
{
    /// <summary>
    /// The snapshot of <paramref name="gemeldet"/> against the books now (<paramref name="heute"/>): every Kennzahl of today's
    /// form in its order, followed by those only the report has, also those without a difference. The reported figures are
    /// read by the same rule as today's (<see cref="NegativeBetraege"/>), so that only a real difference shows.
    /// </summary>
    public static UvaMeldungsvergleich Vergleichen(UvaMeldung gemeldet, UvaAuswertung heute)
    {
        ArgumentNullException.ThrowIfNull(gemeldet);
        ArgumentNullException.ThrowIfNull(heute);
        var today = heute.Kennzahlen.ToDictionary(wert => wert.Nummer, StringComparer.Ordinal);
        var reported = WieHeuteGelesen(gemeldet.Kennzahlen, today);
        var order = heute.Kennzahlen.Select(wert => wert.Nummer)
            .Concat(gemeldet.Kennzahlen.Select(wert => wert.Kennzahl).Where(nummer => !today.ContainsKey(nummer)));
        List<UvaKennzahlVergleich> kennzahlen =
        [
            .. order.Select(nummer =>
            {
                var before = reported.GetValueOrDefault(nummer);
                var now = today.GetValueOrDefault(nummer);
                return new UvaKennzahlVergleich(nummer, before?.Betrag ?? 0m, now?.Amount ?? 0m, before?.Steuer, now?.Steuer);
            }),
        ];
        return new UvaMeldungsvergleich(kennzahlen, new UvaErgebnisVergleich(gemeldet.Ergebnis, heute.Ergebnis.SignedAmount));
    }

    /// <summary>
    /// Several comparisons added up, Kennzahl by Kennzahl (in the order they first appear) and the results: the reported
    /// periods of a year against the books, for what the annual declaration has to carry. The tax column stays null for a
    /// Kennzahl none of them has it for.
    /// </summary>
    public static UvaMeldungsvergleich Summe(IEnumerable<UvaMeldungsvergleich> vergleiche)
    {
        ArgumentNullException.ThrowIfNull(vergleiche);
        var liste = vergleiche.ToList();
        var reihenfolge = new List<string>();
        var summen = new Dictionary<string, UvaKennzahlVergleich>(StringComparer.Ordinal);
        foreach (var kennzahl in liste.SelectMany(vergleich => vergleich.Kennzahlen))
        {
            if (!summen.TryGetValue(kennzahl.Kennzahl, out var bisher))
            {
                reihenfolge.Add(kennzahl.Kennzahl);
                summen[kennzahl.Kennzahl] = kennzahl;
                continue;
            }

            summen[kennzahl.Kennzahl] = new UvaKennzahlVergleich(
                kennzahl.Kennzahl,
                bisher.Gemeldet + kennzahl.Gemeldet,
                bisher.LautBuechern + kennzahl.LautBuechern,
                Plus(bisher.GemeldetSteuer, kennzahl.GemeldetSteuer),
                Plus(bisher.LautBuechernSteuer, kennzahl.LautBuechernSteuer));
        }

        return new UvaMeldungsvergleich(
            [.. reihenfolge.Select(nummer => summen[nummer])],
            new UvaErgebnisVergleich(liste.Sum(vergleich => vergleich.Ergebnis.Gemeldet), liste.Sum(vergleich => vergleich.Ergebnis.LautBuechern)));

        static decimal? Plus(decimal? links, decimal? rechts) => links is null && rechts is null ? null : (links ?? 0m) + (rechts ?? 0m);
    }

    /// <summary>
    /// The figures stored with a report: every Kennzahl of the form in its order, also those at
    /// zero, the tax beside the amount where the form has a tax column, and 095 signed.
    /// </summary>
    public static IReadOnlyList<UvaKennzahlWert> Snapshot(UvaAuswertung auswertung)
    {
        ArgumentNullException.ThrowIfNull(auswertung);
        return [.. auswertung.Kennzahlen.Select(wert => new UvaKennzahlWert(wert.Nummer, wert.Amount, wert.Steuer))];
    }

    /// <summary>
    /// The Kennzahlen whose amount or tax differs, in the order of today's form, followed by those only
    /// the report has. Empty when today's data give exactly what was reported. Both sides are read by the same rule: a report
    /// stored before negative Bemessungsgrundlagen were reported as zero (with their tax in 090) is read that way too, so it
    /// shows no difference that is only the way of writing it.
    /// </summary>
    public static IReadOnlyList<UvaKennzahlAbweichung> Compare(UvaMeldung gemeldet, UvaAuswertung heute) =>
    [
        .. Vergleichen(gemeldet, heute).Kennzahlen
            .Where(kennzahl => kennzahl.HatUnterschied)
            .Select(kennzahl => new UvaKennzahlAbweichung(kennzahl.Kennzahl, kennzahl.Gemeldet, kennzahl.LautBuechern, kennzahl.GemeldetSteuer, kennzahl.LautBuechernSteuer)),
    ];

    /// <summary>
    /// The figures of a report as today's form reads them by the rules for negative totals (<see cref="NegativeBetraege"/>):
    /// figures stored before those rules read as they would be reported now; figures stored with them stay as they are.
    /// </summary>
    private static Dictionary<string, UvaKennzahlWert> WieHeuteGelesen(IReadOnlyList<UvaKennzahlWert> gespeichert, Dictionary<string, Regelwerk.UvaKennzahlWert> today)
    {
        var reported = gespeichert.ToDictionary(wert => wert.Kennzahl, StringComparer.Ordinal);
        var imFormular = today.Values
            .Select(heute => reported.TryGetValue(heute.Nummer, out var wert)
                ? new Regelwerk.UvaKennzahlWert(heute.Kennzahl, wert.Betrag, wert.Steuer, [], [])
                : new Regelwerk.UvaKennzahlWert(heute.Kennzahl, 0m, heute.Kennzahl.HasSteuerColumn ? 0m : null, [], []))
            .ToList();
        foreach (var wert in NegativeBetraege.Anwenden(imFormular))
        {
            reported[wert.Nummer] = new UvaKennzahlWert(wert.Nummer, wert.Amount, wert.Steuer);
        }

        return reported;
    }
    /// <summary>The kind of period a report stores for a Voranmeldungszeitraum.</summary>
    public static MeldezeitraumArt ArtOf(Voranmeldungszeitraum zeitraum)
    {
        ArgumentNullException.ThrowIfNull(zeitraum);
        return zeitraum.Art == UvaZeitraum.Quartal ? MeldezeitraumArt.Quartal : MeldezeitraumArt.Monat;
    }

    /// <summary>The Voranmeldungszeitraum a report is for.</summary>
    public static Voranmeldungszeitraum ZeitraumOf(UvaMeldung meldung)
    {
        ArgumentNullException.ThrowIfNull(meldung);
        return Voranmeldungszeitraum.Create(meldung.Jahr, meldung.ZeitraumArt == MeldezeitraumArt.Quartal ? UvaZeitraum.Quartal : UvaZeitraum.Monat, meldung.Periode);
    }
}
