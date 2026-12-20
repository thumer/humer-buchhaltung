using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// The rule <see cref="Geschaeftsfall"/> applied to the books: the sides it compares, read from Buchungen, their Belege and bank
/// lines, and the Buchungen worth comparing with. The one place every search for the same business case goes through – the
/// stop when entering, the hints, the matches for a Beleg and the possible duplicates of a year.
/// </summary>
internal static class Geschaeftsfaelle
{
    /// <summary>
    /// The Buchungen that count: no Storno, not cancelled by one, and no Vorschlag unless <paramref name="mitVorschlaegen"/>
    /// (a Vorschlag counts nowhere yet; the Eingang shows it among the hints all the same). Within the open Mandant.
    /// </summary>
    public static IQueryable<Buchung> Zaehlende(AppDbContext context, bool mitVorschlaegen = false)
    {
        var buchungen = context.Set<Buchung>();
        var zaehlende = buchungen.AsNoTracking().Where(buchung => buchung.StornoVonId == null && !buchungen.Any(storno => storno.StornoVonId == buchung.Id));
        return mitVorschlaegen ? zaehlende : zaehlende.Where(buchung => buchung.Status != BuchungStatus.Vorschlag);
    }

    /// <summary>
    /// The Buchungen of <paramref name="abfrage"/> worth comparing with sides of <paramref name="betraege"/>: the same gross
    /// amount with either sign, or one of <paramref name="partnerIds"/> (the same document with another amount).
    /// </summary>
    public static async Task<List<Buchung>> KandidatenAsync(
        IQueryable<Buchung> abfrage,
        IEnumerable<decimal> betraege,
        IEnumerable<Guid> partnerIds,
        CancellationToken cancellationToken)
    {
        var beide = betraege.Select(Math.Abs).Where(betrag => betrag != 0m).SelectMany(betrag => new[] { betrag, -betrag }).Distinct().ToList();
        var partner = partnerIds.Distinct().ToList();
        if (beide.Count == 0 && partner.Count == 0)
        {
            return [];
        }

        return await abfrage
            .Where(buchung => beide.Contains(buchung.Positionen.Sum(position => position.Brutto)) || partner.Contains(buchung.GeschaeftspartnerId))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Whether the rule could find anything between <paramref name="seite"/> and the Buchung at all, without its Belege and lines.</summary>
    public static bool Vergleichbar(GeschaeftsfallSeite seite, Buchung buchung)
    {
        var brutto = buchung.Positionen.Sum(position => position.Brutto);
        return (seite.Brutto is { } betrag && betrag != 0m && Math.Abs(betrag) == Math.Abs(brutto))
            || (seite.GeschaeftspartnerId == buchung.GeschaeftspartnerId && Belegnummern.Gleich(seite.Belegnummer, buchung.Belegnummer));
    }

    /// <summary>The short form of Buchungen with their Belege and bank lines, as the Buchungsliste reads them.</summary>
    public static async Task<List<BuchungKurzform>> KurzformenAsync(AppDbContext context, IReadOnlyList<Buchung> buchungen, BuchungPerioden perioden, CancellationToken cancellationToken) =>
        buchungen.Count == 0 ? [] : [.. (await BuchungViews.ToViewsAsync(context, buchungen, perioden, cancellationToken)).Select(Kurzform)];

    public static BuchungKurzform Kurzform(BuchungView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new BuchungKurzform(
            view.Id,
            view.Art,
            view.Status,
            view.Herkunft,
            view.GeschaeftspartnerId,
            view.PartnerName,
            view.Belegnummer,
            view.Belegdatum,
            view.Zahlungsdatum,
            view.Zahlungsweg,
            view.Positionen.Sum(position => position.Brutto),
            view.Stichtag,
            view.Zeitraum,
            view.Gesperrt,
            view.BelegIds,
            view.Bankzeilen,
            view.Rechnung,
            view.Version);
    }

    /// <summary>A Buchung as the rule sees it: its Belege, its bank lines and their texts.</summary>
    public static GeschaeftsfallSeite Seite(BuchungKurzform buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return new GeschaeftsfallSeite(
            buchung.Art,
            buchung.Brutto,
            buchung.GeschaeftspartnerId,
            buchung.Belegnummer,
            buchung.Belegdatum,
            buchung.Zahlungsdatum,
            buchung.HatBeleg,
            buchung.HatBankzeile,
            [.. buchung.Bankzeilen.Select(zeile => zeile.Text)]);
    }

    /// <summary>A Buchung about to be entered or confirmed as the rule sees it; no total while a gross amount is missing.</summary>
    public static GeschaeftsfallSeite Seite(BuchungData data, bool hatBeleg, bool hatBankzeile, IReadOnlyList<string>? bankzeilentexte = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var positionen = data.Positionen ?? [];
        decimal? brutto = positionen.Count > 0 && positionen.All(position => position?.Brutto is not null)
            ? positionen.Sum(position => MoneyRounding.ToCents(position!.Brutto!.Value))
            : null;
        return new GeschaeftsfallSeite(
            data.Art,
            brutto,
            data.GeschaeftspartnerId,
            data.Belegnummer?.Trim(),
            data.Belegdatum,
            data.Zahlungsdatum,
            hatBeleg,
            hatBankzeile,
            bankzeilentexte);
    }

    /// <summary>
    /// The Buchungen of <paramref name="kandidaten"/> the rule takes for the same business case as <paramref name="seite"/>, at
    /// least <paramref name="ab"/>, best first: by points, then the nearer Belegdatum.
    /// </summary>
    public static List<(BuchungKurzform Buchung, GeschaeftsfallVergleich Vergleich)> Vergleichen(
        GeschaeftsfallSeite seite,
        IEnumerable<BuchungKurzform> kandidaten,
        GeschaeftsfallStaerke ab)
    {
        ArgumentNullException.ThrowIfNull(seite);
        return
        [
            .. kandidaten
                .Select(kandidat => (Buchung: kandidat, Vergleich: Geschaeftsfall.Vergleichen(seite, Seite(kandidat))))
                .Where(entry => entry.Vergleich is { } vergleich && vergleich.Staerke >= ab)
                .Select(entry => (entry.Buchung, Vergleich: entry.Vergleich!))
                .OrderByDescending(entry => entry.Vergleich.Punkte)
                .ThenBy(entry => seite.Belegdatum is { } tag ? Math.Abs(tag.DayNumber - entry.Buchung.Belegdatum.DayNumber) : 0)
                .ThenBy(entry => entry.Buchung.Id),
        ];
    }

    public static GeschaeftsfallTreffer Treffer(BuchungKurzform buchung, GeschaeftsfallVergleich vergleich) =>
        new(buchung, vergleich.Staerke, DoppelteTexte.Gruende(vergleich.Gruende));
}
