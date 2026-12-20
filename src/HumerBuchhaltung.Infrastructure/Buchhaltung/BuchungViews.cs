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
        var kategorien = await context.Set<Kategorie>().AsNoTracking()
            .Select(kategorie => new { kategorie.Id, kategorie.Name, kategorie.RegelmaessigWiederkehrend })
            .ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken);
        var kategorieNamen = kategorien.ToDictionary(entry => entry.Key, entry => entry.Value.Name);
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

        // Where each one counts (Zaehlauskunft): whether its Kategorien are regelmäßig wiederkehrend, and whether a person keeps a
        // payment around the turn of the year in the year of payment („bewusst so“ on the Prüfhinweis).
        bool AlleWiederkehrend(Buchung buchung) =>
            buchung.Positionen.Count > 0 && buchung.Positionen.All(position => kategorien.TryGetValue(position.KategorieId, out var kategorie) && kategorie.RegelmaessigWiederkehrend);
        var umstaende = await ZaehlUmstaendeAsync(context, buchungen, perioden, AlleWiederkehrend, abgeschlossen, cancellationToken);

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
                        Zaehlt = buchung.Status == BuchungStatus.Vorschlag
                            ? null
                            : perioden.Zaehlt(buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum, stichtag, buchung.Positionen.Select(position => position.Steuerschluessel), umstaende[buchung.Id]),
                    };
                })
                .OrderBy(view => view.Stichtag)
                .ThenBy(view => view.Belegnummer, StringComparer.Create(CultureInfo.GetCultureInfo("de-AT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase))
                .ThenBy(view => view.StornoVonId is null ? 0 : 1),
        ];
    }

    /// <summary>
    /// What <see cref="BuchungPerioden.Zaehlt"/> needs beyond the dates, for each Buchung: the kind of Mandant only when it has
    /// no Steuerprofil, the decisions „bewusst so“ only for Buchungen around a turn of the year. A year may still be decided
    /// about while it is not closed and has a rule set; a festgeschriebene Buchung not at all.
    /// </summary>
    public static async Task<Dictionary<Guid, ZaehlUmstaende>> ZaehlUmstaendeAsync(
        AppDbContext context,
        IReadOnlyList<Buchung> buchungen,
        BuchungPerioden perioden,
        Func<Buchung, bool> alleWiederkehrend,
        IReadOnlySet<int> abgeschlossen,
        CancellationToken cancellationToken)
    {
        var betrieb = perioden.HatSteuerprofil || buchungen.Count == 0 || await BetriebOhneSteuerprofilAsync(context, buchungen[0].MandantId, cancellationToken);
        var amJahreswechsel = buchungen
            .Where(buchung => !buchung.IsStorno && Domain.Regelwerk.Periodenzuordnung.JahreswechselJahr(buchung.Zahlungsdatum, buchung.Leistungsdatum) is not null)
            .ToDictionary(buchung => Domain.Pruefung.JahreswechselRegel.SchluesselFuer(buchung.Id), buchung => buchung.Id);
        var schluessel = amJahreswechsel.Keys.ToList();
        var bewusst = schluessel.Count == 0
            ? []
            : (await context.Set<Domain.Pruefung.Pruefentscheidung>().AsNoTracking()
                .Where(entscheidung => schluessel.Contains(entscheidung.Schluessel))
                .Select(entscheidung => entscheidung.Schluessel)
                .ToListAsync(cancellationToken))
                .Select(key => amJahreswechsel[key])
                .ToHashSet();

        bool Entscheidbar(int jahr) => !abgeschlossen.Contains(jahr) && Domain.Regelwerk.Regelwerke.Exists(jahr);
        return buchungen.DistinctBy(buchung => buchung.Id).ToDictionary(
            buchung => buchung.Id,
            buchung => new ZaehlUmstaende(
                betrieb,
                buchung.EaJahr,
                buchung.IsStorno,
                alleWiederkehrend(buchung),
                bewusst.Contains(buchung.Id),
                buchung.Status == BuchungStatus.Festgeschrieben ? _ => false : Entscheidbar));
    }

    /// <summary>For a Mandant without any Steuerprofil: everything but a Privatperson runs a business (<c>src/app/bereiche.ts</c>).</summary>
    public static async Task<bool> BetriebOhneSteuerprofilAsync(AppDbContext context, Guid mandantId, CancellationToken cancellationToken) =>
        await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == mandantId).Select(mandant => mandant.Type).SingleOrDefaultAsync(cancellationToken)
            is not Domain.Mandanten.MandantType.Privatperson;
}
