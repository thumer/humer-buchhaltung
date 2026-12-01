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
/// Between a calculated UVA and the snapshot of a report: what is stored when a period is reported,
/// and where today's data differ from what was reported.
/// </summary>
public static class UvaVergleich
{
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
    public static IReadOnlyList<UvaKennzahlAbweichung> Compare(UvaMeldung gemeldet, UvaAuswertung heute)
    {
        ArgumentNullException.ThrowIfNull(gemeldet);
        ArgumentNullException.ThrowIfNull(heute);
        var today = heute.Kennzahlen.ToDictionary(wert => wert.Nummer, StringComparer.Ordinal);
        var reported = WieHeuteGelesen(gemeldet.Kennzahlen, today);
        var order = heute.Kennzahlen.Select(wert => wert.Nummer)
            .Concat(gemeldet.Kennzahlen.Select(wert => wert.Kennzahl).Where(nummer => !today.ContainsKey(nummer)));

        var abweichungen = new List<UvaKennzahlAbweichung>();
        foreach (var nummer in order)
        {
            var before = reported.GetValueOrDefault(nummer);
            var now = today.GetValueOrDefault(nummer);
            var abweichung = new UvaKennzahlAbweichung(nummer, before?.Betrag ?? 0m, now?.Amount ?? 0m, before?.Steuer, now?.Steuer);
            if (abweichung.Differenz != 0m || (abweichung.SteuerDifferenz ?? 0m) != 0m)
            {
                abweichungen.Add(abweichung);
            }
        }

        return abweichungen;
    }

    /// <summary>
    /// The figures of a report as today's form reads them: a Bemessungsgrundlage stored negative (before this rule existed)
    /// counts as zero, its tax as part of the correction 090. Reports stored with the rule are unchanged by it.
    /// </summary>
    private static Dictionary<string, UvaKennzahlWert> WieHeuteGelesen(IReadOnlyList<UvaKennzahlWert> gespeichert, Dictionary<string, Regelwerk.UvaKennzahlWert> today)
    {
        var reported = gespeichert.ToDictionary(wert => wert.Kennzahl, StringComparer.Ordinal);
        var berichtigung = today.Values.FirstOrDefault(wert => wert.Kennzahl.Role == UvaKennzahlRole.Berichtigung)?.Nummer;
        if (berichtigung is null)
        {
            return reported;
        }

        var korrektur = 0m;
        foreach (var wert in gespeichert)
        {
            if (wert.Betrag < 0m
                && today.TryGetValue(wert.Kennzahl, out var heute)
                && heute.Kennzahl.Role is UvaKennzahlRole.Bemessungsgrundlage or UvaKennzahlRole.BemessungsgrundlageMitSteuer)
            {
                korrektur += wert.Steuer ?? 0m;
                reported[wert.Kennzahl] = new UvaKennzahlWert(wert.Kennzahl, 0m, wert.Steuer is null ? null : 0m);
            }
        }

        if (korrektur != 0m)
        {
            var bisher = reported.GetValueOrDefault(berichtigung)?.Betrag ?? 0m;
            reported[berichtigung] = new UvaKennzahlWert(berichtigung, bisher + korrektur, null);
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
