using System.Globalization;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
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
    /// Where a Buchung counts in the UVA and how that relates to the report it was last part of (<see cref="BuchungUva"/>);
    /// null for a Vorschlag. One rule for the Buchung view and the UVA page.
    /// </summary>
    public static BuchungUva? UvaOf(Buchung buchung, BuchungStichtag stichtag, BuchungPerioden perioden)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(stichtag);
        ArgumentNullException.ThrowIfNull(perioden);
        if (buchung.Status == BuchungStatus.Vorschlag)
        {
            return null;
        }

        var zeitraum = stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag);
        var kette = zeitraum is null || stichtag.OhneUva ? [] : perioden.KetteOf(zeitraum);
        var enthalten = buchung.MeldungId is { } meldungId ? perioden.Meldungen.FirstOrDefault(meldung => meldung.Id == meldungId) : null;
        var enthaltenIn = enthalten is null ? null : UvaVergleich.ZeitraumOf(enthalten);
        var weichtAb = !stichtag.OhneUva && buchung.Status switch
        {
            BuchungStatus.Gemeldet => enthaltenIn is null
                || enthaltenIn != zeitraum
                || buchung.WeichtVonMeldungAb(perioden.Stand(buchung), enthalten!.RecordedAt),
            BuchungStatus.Geprueft => kette.Count > 0,
            _ => false,
        };
        return new BuchungUva(
            zeitraum?.Kennung,
            zeitraum?.Label,
            zeitraum?.Jahr,
            kette.Count > 0,
            kette.Count > 0 ? kette[^1].GemeldetAm : null,
            enthaltenIn?.Kennung,
            enthaltenIn?.Label,
            weichtAb,
            stichtag.OhneUva);
    }

    /// <summary>
    /// The shape the screens read, oldest first: names of partner and Kategorien, Belege, the Storno pair (also across years),
    /// where it counts in the UVA, and whether it can be changed here – and if not, why (<see cref="BuchungView.Sperrgrund"/>).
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

        var stichtage = buchungen.ToDictionary(buchung => buchung.Id, perioden.StichtagWieBestaetigt);
        var jahresuebernahmen = await Jahresuebernahmen.FuerBuchungenAsync(context, ids, cancellationToken);
        var rechnungen = await Rechnungsbuchungen.FuerBuchungenAsync(context, ids, cancellationToken);
        var bankzeilen = await Bank.BuchungBankzeilen.FuerBuchungenAsync(context, ids, cancellationToken);
        var abgeschlossen = await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken);

        return
        [
            .. buchungen
                .Select(buchung =>
                {
                    var stichtag = stichtage[buchung.Id];
                    var meldung = perioden.GemeldetIn(stichtag);

                    // The one lock is a closed year; a Vorschlag counts nowhere, so none keeps it.
                    var abgeschlossenIn = buchung.Status == BuchungStatus.Vorschlag
                        ? null
                        : JahresabschlussRegel.ErstesAbgeschlossenes(JahresabschlussRegel.Jahre(stichtag, perioden, buchung.EaJahr, buchung.Zahlungsdatum), abgeschlossen);
                    var rechnung = rechnungen.GetValueOrDefault(buchung.Id);
                    var uebernahme = jahresuebernahmen.GetValueOrDefault(buchung.Id);
                    var storno = stornos.GetValueOrDefault(buchung.Id);
                    var sperrgrund = (abgeschlossenIn, buchung.Status) switch
                    {
                        ({ } jahr, _) => BuchungTexte.JahrAbgeschlossen(jahr),
                        (_, BuchungStatus.Festgeschrieben) => BuchungTexte.Festgeschrieben,
                        _ when buchung.IsStorno => BuchungTexte.Storno,
                        _ when storno is not null => BuchungTexte.Storniert(perioden.Stichtag(storno).Tag),
                        _ when rechnung is not null => BuchungTexte.AusRechnung(rechnung),
                        _ when uebernahme is not null => BuchungTexte.AusJahresuebernahme(uebernahme),
                        _ => null,
                    };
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
                        sperrgrund is not null,
                        meldung?.Bezeichnung,
                        [.. belege[buchung.Id].OrderBy(beleg => beleg.EingegangenAm).Select(beleg => beleg.Id)],
                        buchung.StornoVonId,
                        buchung.StornoVonId is { } originalId && originale.TryGetValue(originalId, out var original) ? Verweis(original, perioden) : null,
                        storno is null ? null : Verweis(storno, perioden),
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
                        uebernahme,
                        stichtag.NachgeholtAb is { } ab ? perioden.ZeitraumOf(ab)?.Label : null,
                        stichtag.Nachgeholt ? perioden.ZeitraumOf(stichtag.Tag)?.Label : null,
                        buchung.EaJahr,
                        stichtag.Vorlaeufig ? null : stichtag.PeriodenTag,
                        stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag)?.Kennung,
                        rechnung)
                    {
                        Bankzeilen = [.. bankzeilen[buchung.Id]],
                        Sperrgrund = sperrgrund,
                        AbgeschlossenIn = abgeschlossenIn,
                        Uva = UvaOf(buchung, stichtag, perioden),
                    };
                })
                .OrderBy(view => view.Stichtag)
                .ThenBy(view => view.Belegnummer, StringComparer.Create(CultureInfo.GetCultureInfo("de-AT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase))
                .ThenBy(view => view.StornoVonId is null ? 0 : 1),
        ];
    }
}
