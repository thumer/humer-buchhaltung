using System.Globalization;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>Buchungen in the shape the screens read, for the Buchungsliste and the Eingang alike.</summary>
internal static class BuchungViews
{
    public static BuchungVerweis Verweis(Buchung buchung, BuchungPerioden perioden) =>
        new(buchung.Id, buchung.Belegnummer, perioden.Stichtag(buchung).Tag);

    /// <summary>
    /// The shape the screens read, oldest first: names of partner and Kategorien, Belege, the
    /// Storno pair (also across years) and whether a reported period locks the Buchung.
    /// </summary>
    public static async Task<List<BuchungView>> ToViewsAsync(
        AppDbContext context,
        IReadOnlyList<Buchung> buchungen,
        BuchungPerioden perioden,
        CancellationToken cancellationToken)
    {
        var ids = buchungen.Select(buchung => buchung.Id).ToList();
        var partnerIds = buchungen.Select(buchung => buchung.GeschaeftspartnerId).Distinct().ToList();
        var partnerNamen = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(partner => partnerIds.Contains(partner.Id))
            .ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);
        var kategorieNamen = await context.Set<Kategorie>().AsNoTracking()
            .ToDictionaryAsync(kategorie => kategorie.Id, kategorie => kategorie.Name, cancellationToken);
        var belege = (await context.Set<Beleg>().AsNoTracking()
                .Where(beleg => beleg.BuchungId != null && ids.Contains(beleg.BuchungId.Value))
                .Select(beleg => new { BuchungId = beleg.BuchungId!.Value, beleg.Id, beleg.EingegangenAm })
                .ToListAsync(cancellationToken))
            .ToLookup(beleg => beleg.BuchungId);

        // With the Positionen: their keys decide the Stichtag the references show (BuchungPerioden.Stichtag).
        var buchungenSet = context.Set<Buchung>().AsNoTracking();
        var stornos = (await buchungenSet.Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value)).ToListAsync(cancellationToken))
            .ToDictionary(storno => storno.StornoVonId!.Value);
        var originalIds = buchungen.Where(buchung => buchung.StornoVonId is not null).Select(buchung => buchung.StornoVonId!.Value).Distinct().ToList();
        var originale = await buchungenSet.Where(original => originalIds.Contains(original.Id)).ToDictionaryAsync(original => original.Id, cancellationToken);

        // A Vorschlag is shown as confirming it would book it: an Ausgabe of a reported period caught up in the open one.
        var stichtage = buchungen.ToDictionary(buchung => buchung.Id, perioden.StichtagWieBestaetigt);
        var jahresuebernahmen = await Jahresuebernahmen.FuerBuchungenAsync(context, ids, cancellationToken);
        var rechnungen = await Rechnungsbuchungen.FuerBuchungenAsync(context, ids, cancellationToken);
        var bankzeilen = await Bank.BuchungBankzeilen.FuerBuchungenAsync(context, ids, cancellationToken);

        return
        [
            .. buchungen
                .Select(buchung =>
                {
                    var stichtag = stichtage[buchung.Id];
                    var meldung = perioden.GemeldetIn(stichtag);
                    return new BuchungView(
                        buchung.Id,
                        buchung.Art,
                        buchung.Status,
                        buchung.GeschaeftspartnerId,
                        partnerNamen.GetValueOrDefault(buchung.GeschaeftspartnerId, string.Empty),
                        buchung.Belegnummer,
                        buchung.Belegdatum,
                        buchung.Leistungsdatum,
                        buchung.Zahlungsdatum,
                        buchung.Zahlungsweg,
                        buchung.TechnischeAnlageId,
                        buchung.Begruendung,
                        buchung.Herkunft,
                        stichtag.Tag,
                        stichtag.Vorlaeufig,
                        buchung.IsLocked || meldung is not null,
                        meldung?.Bezeichnung,
                        [.. belege[buchung.Id].OrderBy(beleg => beleg.EingegangenAm).Select(beleg => beleg.Id)],
                        buchung.StornoVonId,
                        buchung.StornoVonId is { } originalId && originale.TryGetValue(originalId, out var original) ? Verweis(original, perioden) : null,
                        stornos.TryGetValue(buchung.Id, out var storno) ? Verweis(storno, perioden) : null,
                        buchung.ConfirmedAt,
                        buchung.Version,
                        [
                            .. buchung.Positionen.Select(position => new BuchungPositionView(
                                position.Nr,
                                position.Bezeichnung,
                                position.KategorieId,
                                kategorieNamen.GetValueOrDefault(position.KategorieId, string.Empty),
                                position.Steuerschluessel,
                                position.Netto,
                                position.Umsatzsteuer,
                                position.Brutto,
                                position.PrivatanteilProzent)),
                        ],
                        jahresuebernahmen.GetValueOrDefault(buchung.Id),
                        stichtag.NachgeholtAb is { } ab ? perioden.ZeitraumOf(ab)?.Label : null,
                        stichtag.Nachgeholt ? perioden.ZeitraumOf(stichtag.Tag)?.Label : null,
                        buchung.EaJahr,
                        stichtag.Vorlaeufig ? null : stichtag.PeriodenTag,
                        stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag)?.Kennung,
                        rechnungen.GetValueOrDefault(buchung.Id))
                    {
                        Bankzeilen = [.. bankzeilen[buchung.Id]],
                    };
                })
                .OrderBy(view => view.Stichtag)
                .ThenBy(view => view.Belegnummer, StringComparer.Create(CultureInfo.GetCultureInfo("de-AT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase))
                .ThenBy(view => view.StornoVonId is null ? 0 : 1),
        ];
    }
}
