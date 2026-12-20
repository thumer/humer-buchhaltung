using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// Existing Buchungen that may stand for the same business case (requirement C-06), by the one rule
/// <see cref="Geschaeftsfall"/>: possible at least. Stornos and Buchungen cancelled by one are left out, because booking a
/// document anew after a Storno is right; Vorschläge are in, so that the Eingang shows two of the same. Hints, never
/// refusals: saving refuses only what the rule calls likely or sure. Asked for one Buchung being typed
/// (<see cref="BelegService"/>) or for every Vorschlag of the Eingang at once.
/// </summary>
internal static class DuplicateHints
{
    /// <summary>Per query, in the same order, the hints found within the open Mandant, best first.</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<DuplicateHint>>> FindAsync(
        AppDbContext context,
        IReadOnlyList<DuplicateHintQuery> queries,
        CancellationToken cancellationToken)
    {
        var seiten = queries.Select(Seite).ToList();
        var kandidaten = await Geschaeftsfaelle.KandidatenAsync(
            Geschaeftsfaelle.Zaehlende(context, mitVorschlaegen: true),
            seiten.Where(seite => seite.Brutto is not null).Select(seite => seite.Brutto!.Value),
            seiten.Where(seite => seite.GeschaeftspartnerId is not null && !string.IsNullOrEmpty(seite.Belegnummer)).Select(seite => seite.GeschaeftspartnerId!.Value),
            cancellationToken);
        kandidaten = [.. kandidaten.Where(buchung => seiten.Any(seite => Geschaeftsfaelle.Vergleichbar(seite, buchung)))];
        if (kandidaten.Count == 0)
        {
            return [.. queries.Select(_ => (IReadOnlyList<DuplicateHint>)[])];
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var kurzformen = await Geschaeftsfaelle.KurzformenAsync(context, kandidaten, perioden, cancellationToken);
        return
        [
            .. queries.Select((query, index) => (IReadOnlyList<DuplicateHint>)
            [
                .. Geschaeftsfaelle.Vergleichen(seiten[index], kurzformen.Where(kurz => kurz.Id != query.ExceptBuchungId), GeschaeftsfallStaerke.Moeglich)
                    .Take(IBelegService.MaxListSize)
                    .Select(entry => Hint(entry.Buchung, entry.Vergleich)),
            ]),
        ];
    }

    private static GeschaeftsfallSeite Seite(DuplicateHintQuery query) =>
        new(
            query.Art,
            query.Brutto is { } brutto ? MoneyRounding.ToCents(brutto) : null,
            query.GeschaeftspartnerId,
            query.Belegnummer?.Trim(),
            query.Belegdatum,
            query.Zahlungsdatum,
            query.HatBeleg,
            query.HatBankzeile);

    /// <summary>The coarse reasons earlier screens read: the same document by its number, the same amount otherwise.</summary>
    private static DuplicateHint Hint(BuchungKurzform buchung, GeschaeftsfallVergleich vergleich)
    {
        var reasons = new List<DuplicateHintReason>();
        if (vergleich.Gruende.Contains(GeschaeftsfallGrund.GleicheBelegnummer) && vergleich.Gruende.Contains(GeschaeftsfallGrund.GleicherPartner))
        {
            reasons.Add(DuplicateHintReason.SamePartnerAndBelegnummer);
        }

        if (vergleich.Gruende.Contains(GeschaeftsfallGrund.GleicherBetrag))
        {
            reasons.Add(DuplicateHintReason.SameAmountAndDate);
        }

        return new DuplicateHint(
            buchung.Id,
            reasons,
            buchung.Art,
            buchung.Status,
            buchung.GeschaeftspartnerId,
            buchung.Belegnummer,
            buchung.Belegdatum,
            buchung.Brutto,
            vergleich.Staerke,
            DoppelteTexte.Gruende(vergleich.Gruende),
            buchung.PartnerName,
            buchung.Zahlungsdatum,
            buchung.HatBeleg,
            buchung.HatBankzeile);
    }
}
