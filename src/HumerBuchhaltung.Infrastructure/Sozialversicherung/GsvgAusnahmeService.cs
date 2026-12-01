using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Sozialversicherung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Sozialversicherung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Sozialversicherung;

/// <remarks>
/// Calculates nothing itself: the income is the result of the Einnahmen-Ausgaben-Rechnung after the Grundfreibetrag
/// (<see cref="IEinnahmenAusgabenService"/>), the turnover that of the Kleinunternehmer counter
/// (<see cref="IRechnungService.KleinunternehmerAsync(int, bool, CancellationToken)"/>), the comparison the Fachkern's
/// (<see cref="GsvgAusnahmeRechner"/>). Both are read only when a period of the exemption touches the year.
/// </remarks>
internal sealed class GsvgAusnahmeService(
    AppDbContext context,
    MandantScope scope,
    IEinnahmenAusgabenService einnahmenAusgaben,
    IRechnungService rechnungen) : IGsvgAusnahmeService
{
    public async Task<GsvgAusnahmeView?> GetAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        if (!Regelwerke.Exists(jahr) || Regelwerke.ForJahr(jahr).GsvgAusnahme is not { } grenzen)
        {
            return null;
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var vorlaeufig = regelwerk.VorlaeufigFuer(RegelwerkBereich.Sozialversicherung).Select(punkt => punkt.Text).ToList();
        var zeitraeume = (await context.Set<GsvgAusnahme>().AsNoTracking().ToListAsync(cancellationToken))
            .Where(ausnahme => ausnahme.GiltIm(jahr))
            .OrderBy(ausnahme => ausnahme.Von)
            .ToList();
        if (zeitraeume.Count == 0)
        {
            return new GsvgAusnahmeView(jahr, false, null, null, null, null, null, null, GsvgAusnahmeTexte.Umfang, vorlaeufig);
        }

        var ea = await einnahmenAusgaben.GetAsync(jahr, cancellationToken);
        var zaehler = await rechnungen.KleinunternehmerAsync(jahr, nurFuerKleinunternehmer: false, cancellationToken);
        var stand = GsvgAusnahmeRechner.Berechnen(jahr, grenzen, ea?.ErgebnisNachGrundfreibetrag ?? 0m, zaehler?.Umsatz ?? 0m);
        var offen = zeitraeume.Any(ausnahme => ausnahme.Bis is null);
        return new GsvgAusnahmeView(
            jahr,
            true,
            zeitraeume[0].Von,
            offen ? null : zeitraeume.Max(ausnahme => ausnahme.Bis),
            View(stand.Einkuenfte),
            View(stand.Umsatz),
            stand.Stufe,
            GsvgAusnahmeTexte.Hinweis(stand),
            GsvgAusnahmeTexte.Umfang,
            vorlaeufig);
    }

    private static GsvgGrenzeView View(GsvgGrenzstand stand) => new(stand.Betrag, stand.Grenze, stand.Warngrenze, stand.BisZurGrenze, stand.Stufe);
}
