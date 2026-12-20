using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Uva;

/// <remarks>
/// Every figure comes from the rule set (<see cref="Jahresregelwerk.CalculateUva"/>) applied to the
/// Buchungen whose Stichtag falls into the period (<see cref="BuchungPerioden"/>); this service only
/// chooses the Buchungen, hands their positions in and names the items behind each figure. A report
/// stores the figures as they were (<see cref="UvaMeldung"/>) and marks its Buchungen Gemeldet in the
/// same save. A report is never changed; a Berichtigung is a report of its own that refers to the one it
/// corrects. The Buchungen stay changeable until their year is closed: the page shows what was reported, what
/// the books give now and the difference (docs/AENDERN-STATT-STORNO.md).
/// </remarks>
internal sealed class UvaService(AppDbContext context, MandantScope scope, IActorProvider actors, TimeProvider time, IBuchungService buchungen) : IUvaService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<UvaJahr?> ListAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var heute = BuchungenQuery.Today(time);
        var zeitraeume = perioden.ZeitraeumeOf(jahr);
        if (zeitraeume.Count == 0)
        {
            return new UvaJahr(jahr, heute, Regelwerke.Exists(jahr), []);
        }

        var daten = await LoadAsync(zeitraeume[0].Von, zeitraeume[^1].Bis, perioden, tracked: false, cancellationToken);
        var namen = await NamenAsync(perioden.Meldungen, cancellationToken);
        var gefuehrtAb = jahr < heute.Year ? await BuchungenQuery.GefuehrtAbAsync(context, perioden, zeitraeume[^1].Bis, cancellationToken) : null;
        var views = new List<UvaZeitraumView>();
        var vergleiche = new List<UvaMeldungsvergleich>();
        foreach (var zeitraum in zeitraeume)
        {
            var berechnung = Berechne(zeitraum, daten);
            var kette = perioden.KetteOf(zeitraum);
            views.Add(ZeitraumView(zeitraum, berechnung, kette, heute, namen, gefuehrtAb));
            if (kette.Count > 0 && berechnung.Auswertung is { } auswertung)
            {
                vergleiche.Add(UvaVergleich.Vergleichen(kette[^1], auswertung));
            }
        }

        // The year as the reports of its periods together, against the books now: what the annual declaration has to carry.
        return new UvaJahr(jahr, heute, Regelwerke.Exists(jahr), views)
        {
            Vergleich = vergleiche.Count == 0 ? null : VergleichView(UvaVergleich.Summe(vergleiche), jahr),
            NichtGemeldet = [.. views.Where(view => view.Status == UvaZeitraumStatus.Offen && !view.VorDerAnwendung).Select(view => view.Kennung)],
        };
    }

    /// <summary>Reported against the books in the shape the screens read, with the labels of the form of <paramref name="jahr"/>.</summary>
    private static UvaVergleichView VergleichView(UvaMeldungsvergleich vergleich, int jahr)
    {
        var formular = Regelwerke.ForJahr(jahr).Uva;
        return new UvaVergleichView(
            [
                .. vergleich.Kennzahlen.Select(kennzahl => new UvaVergleichKennzahl(
                    kennzahl.Kennzahl,
                    formular.TryGet(kennzahl.Kennzahl, out var definition) ? definition.Label : $"Kennzahl {kennzahl.Kennzahl}",
                    kennzahl.Gemeldet,
                    kennzahl.LautBuechern,
                    kennzahl.Differenz,
                    kennzahl.GemeldetSteuer,
                    kennzahl.LautBuechernSteuer,
                    kennzahl.SteuerDifferenz)),
            ],
            new UvaVergleichErgebnis(
                vergleich.Ergebnis.Gemeldet,
                vergleich.Ergebnis.LautBuechern,
                vergleich.Ergebnis.Differenz,
                UvaErgebnisView.From(UvaErgebnis.FromKennzahl095(vergleich.Ergebnis.Gemeldet)),
                UvaErgebnisView.From(UvaErgebnis.FromKennzahl095(vergleich.Ergebnis.LautBuechern))),
            vergleich.HatUnterschied);
    }

    public async Task<UvaStand> StandAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var heute = BuchungenQuery.Today(time);

        // The previous year too, its last period is due in the new year; but only from the first period these
        // books cover, by the one rule for periods (a report, or a Buchung that counts in it). A credit of
        // December paid in January does not make the old year one of these books.
        var vorjahr = heute.Year - 1;
        var gefuehrtAb = await BuchungenQuery.GefuehrtAbAsync(context, perioden, new DateOnly(vorjahr, 12, 31), cancellationToken);
        var offen = new[] { vorjahr, heute.Year }
            .SelectMany(perioden.ZeitraeumeOf)
            .Where(zeitraum => !BuchungPerioden.VorDerAnwendung(zeitraum, heute, gefuehrtAb))
            .Where(zeitraum => zeitraum.Von <= heute && perioden.KetteOf(zeitraum).Count == 0)
            .OrderBy(zeitraum => zeitraum.Faelligkeit)
            .ThenBy(zeitraum => zeitraum.Von)
            .Select(zeitraum => new UvaOffenerZeitraum(zeitraum.Kennung, zeitraum.Label, zeitraum.Von, zeitraum.Bis, zeitraum.Faelligkeit))
            .ToList();

        if (perioden.ZeitraeumeOf(heute.Year).FirstOrDefault(zeitraum => zeitraum.Contains(heute)) is not { } laufend)
        {
            return new UvaStand(heute, offen, null);
        }

        // Only the Buchungen of the running period, without names and Belege: the result needs no more.
        var liste = await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), laufend.Von, laufend.Bis).ToListAsync(cancellationToken);
        var daten = new Daten(liste, liste.ToDictionary(buchung => buchung.Id, perioden.Stichtag), new Dictionary<Guid, string>(), new Dictionary<Guid, string>(), new HashSet<Guid>(), [], await OriginalJahreAsync(liste, perioden, cancellationToken), perioden);
        var kette = perioden.KetteOf(laufend);
        return new UvaStand(heute, offen, ZeitraumView(laufend, Berechne(laufend, daten), kette, heute, await NamenAsync(kette, cancellationToken)));
    }

    public async Task<UvaAuswertungView?> GetAsync(string kennung, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        return Resolve(kennung, perioden) is { } zeitraum ? await AuswertungAsync(zeitraum, perioden, cancellationToken) : null;
    }

    public async Task<UvaResult> MeldenAsync(string kennung, UvaMeldenEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (Resolve(kennung, perioden) is not { } zeitraum)
        {
            return UvaResult.Failed(UvaFailure.NotFound);
        }

        var heute = BuchungenQuery.Today(time);
        var refusal = !Regelwerke.Exists(zeitraum.Jahr) ? UvaFailure.KeinRegelwerk
            : perioden.KetteOf(zeitraum).Count > 0 ? UvaFailure.AlreadyReported
            : LageOf(zeitraum, heute) == UvaLage.Kommend ? UvaFailure.NotBegun
            : !zeitraum.IstMeldbar(heute) ? UvaFailure.Running
            : (UvaFailure?)null;
        if (refusal is { } failure)
        {
            return UvaResult.Failed(failure);
        }

        if (CheckGemeldetAm(eingabe.GemeldetAm, heute, zeitraum.MeldbarAb, UvaEingabeFehler.VorZeitraumende) is { } error)
        {
            return UvaResult.Invalid(error);
        }

        // Vorschläge that would fall into the period once confirmed are missing from the figures; reporting now would leave
        // them for a Berichtigung. Only when the person says so explicitly.
        if (!eingabe.TrotzOffenerVorschlaege)
        {
            var daten = await LoadAsync(zeitraum.Von, zeitraum.Bis, perioden, tracked: false, cancellationToken);
            var offen = NochOffen(zeitraum, Berechne(zeitraum, daten)).Vorschlaege;
            if (offen > 0)
            {
                return UvaResult.Failed(UvaFailure.OffeneVorschlaege) with { OffeneVorschlaege = offen };
            }
        }

        var saved = await ReportAsync(zeitraum, eingabe.GemeldetAm!.Value, perioden, berichtigt: null, Confirm(), cancellationToken);
        return saved ?? UvaResult.Ok((await AuswertungAsync(zeitraum, await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))!);
    }

    public async Task<UvaResult> BerichtigenAsync(string kennung, UvaBerichtigungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (Resolve(kennung, perioden) is not { } zeitraum)
        {
            return UvaResult.Failed(UvaFailure.NotFound);
        }

        if (!Regelwerke.Exists(zeitraum.Jahr))
        {
            return UvaResult.Failed(UvaFailure.KeinRegelwerk);
        }

        var kette = perioden.KetteOf(zeitraum);
        if (kette.Count == 0)
        {
            return UvaResult.Failed(UvaFailure.NotReported);
        }

        if (CheckGemeldetAm(eingabe.GemeldetAm, BuchungenQuery.Today(time), kette[^1].GemeldetAm, UvaEingabeFehler.VorLetzterMeldung) is { } error)
        {
            return UvaResult.Invalid(error);
        }

        var saved = await ReportAsync(zeitraum, eingabe.GemeldetAm!.Value, perioden, kette[^1], Confirm(), cancellationToken);
        return saved ?? UvaResult.Ok((await AuswertungAsync(zeitraum, await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))!);
    }

    public async Task<BuchungResult?> NachtragAsync(string kennung, BuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (Resolve(kennung, perioden) is not { } zeitraum)
        {
            return null;
        }

        return perioden.KetteOf(zeitraum).Count == 0
            ? BuchungResult.Failed(BuchungFailure.NotPossible)
            : await buchungen.CreateNachtragAsync(eingabe, zeitraum, cancellationToken);
    }

    /// <summary>
    /// Reports a period as the person <paramref name="recorded"/> says: the figures calculated now
    /// from the Buchungen of the period, those Buchungen marked Gemeldet with it (with what the report read of each,
    /// <see cref="BuchungPerioden.Stand"/>), in one save. With <paramref name="berichtigt"/> it is a Berichtigung of that
    /// report, refused when nothing differs. Returns null on success, otherwise the refusal. The demo data report this way too.
    /// </summary>
    internal async Task<UvaResult?> ReportAsync(
        Voranmeldungszeitraum zeitraum,
        DateOnly gemeldetAm,
        BuchungPerioden perioden,
        UvaMeldung? berichtigt,
        Confirmation recorded,
        CancellationToken cancellationToken)
    {
        var daten = await LoadAsync(zeitraum.Von, zeitraum.Bis, perioden, tracked: true, cancellationToken);
        var berechnung = Berechne(zeitraum, daten);
        var auswertung = berechnung.Auswertung!;
        var snapshot = UvaVergleich.Snapshot(auswertung);
        var regelwerk = RegelwerkName(zeitraum.Jahr);
        UvaMeldung meldung;
        if (berichtigt is null)
        {
            meldung = UvaMeldung.Create(
                Guid.CreateVersion7(), MandantId, zeitraum.Jahr, UvaVergleich.ArtOf(zeitraum), zeitraum.Nummer, gemeldetAm, snapshot, auswertung.Ergebnis.SignedAmount, regelwerk, recorded);
        }
        else
        {
            if (UvaVergleich.Compare(berichtigt, auswertung).Count == 0)
            {
                return UvaResult.Failed(UvaFailure.NothingToCorrect);
            }

            meldung = UvaMeldung.Berichtigung(Guid.CreateVersion7(), berichtigt, gemeldetAm, snapshot, auswertung.Ergebnis.SignedAmount, regelwerk, recorded);
        }

        context.Add(meldung);
        // Every Buchung the report contains is marked with it – also one reported before (a Berichtigung, or moved here from
        // another period) – together with what the report read of it. A Buchung that feeds no Kennzahl is part of no figure
        // of the report, so the report does not mark it.
        foreach (var buchung in berechnung.ImZeitraum.Where(buchung => buchung.IsConfirmedAndOpen && !berechnung.Daten.Stichtage[buchung.Id].OhneUva))
        {
            buchung.MarkGemeldet(meldung.Id, perioden.Stand(buchung));
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UvaResult.Failed(UvaFailure.Concurrent);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Someone else reported or corrected the period a moment earlier.
            return UvaResult.Failed(berichtigt is null ? UvaFailure.AlreadyReported : UvaFailure.Concurrent);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }

        return null;
    }

    /// <summary>The identification stored with a report: which rule set calculated the figures.</summary>
    internal static string RegelwerkName(int jahr) => $"Regelwerk {jahr}";

    private static UvaFieldError? CheckGemeldetAm(DateOnly? gemeldetAm, DateOnly heute, DateOnly fruehestens, UvaEingabeFehler zuFrueh) =>
        gemeldetAm switch
        {
            null => new UvaFieldError("gemeldetAm", UvaEingabeFehler.Fehlt),
            { } day when day > heute => new UvaFieldError("gemeldetAm", UvaEingabeFehler.InDerZukunft, heute),
            { } day when day < fruehestens => new UvaFieldError("gemeldetAm", zuFrueh, fruehestens),
            _ => null,
        };

    private static Voranmeldungszeitraum? Resolve(string kennung, BuchungPerioden perioden) =>
        Voranmeldungszeitraum.TryParse(kennung, out var zeitraum) && perioden.ZeitraeumeOf(zeitraum.Jahr).Contains(zeitraum) ? zeitraum : null;

    private static UvaLage LageOf(Voranmeldungszeitraum zeitraum, DateOnly heute) =>
        heute < zeitraum.Von ? UvaLage.Kommend : heute <= zeitraum.Bis ? UvaLage.Laufend : UvaLage.Abgeschlossen;

    /// <summary>The signed-in person marks what was reported: no report without a person.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A UVA is marked as reported by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }

    private async Task<UvaAuswertungView> AuswertungAsync(Voranmeldungszeitraum zeitraum, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var daten = await LoadAsync(zeitraum.Von, zeitraum.Bis, perioden, tracked: false, cancellationToken);
        var berechnung = Berechne(zeitraum, daten);
        var kette = perioden.KetteOf(zeitraum);
        var namen = await NamenAsync(kette, cancellationToken);
        var heute = BuchungenQuery.Today(time);
        var gefuehrtAb = zeitraum.Jahr < heute.Year ? await BuchungenQuery.GefuehrtAbAsync(context, perioden, zeitraum.Bis, cancellationToken) : null;
        var view = ZeitraumView(zeitraum, berechnung, kette, heute, namen, gefuehrtAb);
        var gemeldeteIds = kette.Select(meldung => meldung.Id).ToHashSet();
        var meldungJe = berechnung.ImZeitraum.ToDictionary(buchung => buchung.Id, buchung => buchung.MeldungId);
        bool Gemeldet(Guid buchungId) => meldungJe.GetValueOrDefault(buchungId) is { } id && gemeldeteIds.Contains(id);

        List<UvaKennzahlView> kennzahlen = berechnung.Auswertung is { } auswertung
            ? [.. auswertung.Kennzahlen.Select(wert => KennzahlView(wert.Kennzahl, wert.Amount, wert.Steuer, Posten(berechnung, wert.Posten), Posten(berechnung, wert.SteuerPosten)) with { RechnerischBetrag = wert.RechnerischBetrag, RechnerischSteuer = wert.RechnerischSteuer })]
            : [];

        var gemeldet = new List<UvaKennzahlView>();
        var abweichungen = new List<UvaAbweichungView>();
        var nachtraege = new List<UvaPostenView>();
        if (kette.Count > 0 && berechnung.Auswertung is { } heuteAuswertung)
        {
            var formular = Regelwerke.ForJahr(zeitraum.Jahr).Uva;
            var heuteJe = kennzahlen.ToDictionary(kennzahl => kennzahl.Nummer, StringComparer.Ordinal);
            foreach (var wert in kette[^1].Kennzahlen)
            {
                var kennzahl = formular.TryGet(wert.Kennzahl, out var found) ? found : null;
                var heuteWert = heuteJe.GetValueOrDefault(wert.Kennzahl);
                List<UvaPostenView> posten = [.. (heuteWert?.Posten ?? []).Where(posten => Gemeldet(posten.BuchungId))];
                List<UvaPostenView> steuerPosten = [.. (heuteWert?.SteuerPosten ?? []).Where(posten => Gemeldet(posten.BuchungId))];

                // Reported other than its reported items add up to: a negative total reported by the rules for it (NegativeBetraege).
                var aufNull = kennzahl?.Role is UvaKennzahlRole.Bemessungsgrundlage or UvaKennzahlRole.BemessungsgrundlageMitSteuer or UvaKennzahlRole.Vorsteuer
                    && posten.Sum(entry => entry.Betrag) != wert.Betrag;
                gemeldet.Add(new UvaKennzahlView(
                    wert.Kennzahl,
                    kennzahl?.Role ?? UvaKennzahlRole.Bemessungsgrundlage,
                    kennzahl?.Label ?? $"Kennzahl {wert.Kennzahl}",
                    kennzahl?.Explanation ?? string.Empty,
                    wert.Betrag,
                    wert.Steuer,
                    posten,
                    steuerPosten,
                    aufNull ? posten.Sum(entry => entry.Betrag) : null,
                    aufNull && wert.Steuer is not null ? steuerPosten.Sum(entry => entry.Betrag) : null));
            }

            foreach (var abweichung in UvaVergleich.Compare(kette[^1], heuteAuswertung))
            {
                var heuteWert = heuteJe.GetValueOrDefault(abweichung.Kennzahl);
                abweichungen.Add(new UvaAbweichungView(
                    abweichung.Kennzahl,
                    formular.TryGet(abweichung.Kennzahl, out var kennzahl) ? kennzahl.Label : $"Kennzahl {abweichung.Kennzahl}",
                    abweichung.Gemeldet,
                    abweichung.Heute,
                    abweichung.Differenz,
                    abweichung.GemeldetSteuer,
                    abweichung.HeuteSteuer,
                    abweichung.SteuerDifferenz,
                    [.. (heuteWert?.Posten ?? []).Concat(heuteWert?.SteuerPosten ?? []).Where(posten => !Gemeldet(posten.BuchungId))]));
            }

            nachtraege.AddRange(Brutto(berechnung, berechnung.ImZeitraum.Where(buchung =>
                (buchung.MeldungId is not { } id || !gemeldeteIds.Contains(id)) && !berechnung.Daten.Stichtage[buchung.Id].OhneUva)));
        }

        UvaVergleichView? vergleich = null;
        List<UvaBuchungAbweichung> abweichende = [];
        if (kette.Count > 0 && berechnung.Auswertung is { } laut)
        {
            vergleich = VergleichView(UvaVergleich.Vergleichen(kette[^1], laut), zeitraum.Jahr);
            abweichende = await AbweichendeAsync(berechnung, gemeldeteIds, cancellationToken);
        }

        return new UvaAuswertungView(
            view,
            perioden.VersteuerungsartOn(zeitraum.Von),
            berechnung.Auswertung is null ? null : RegelwerkName(zeitraum.Jahr),
            kennzahlen,
            view.Ergebnis,
            [.. kette.Select(meldung => MeldungView(meldung, namen))],
            gemeldet,
            abweichungen,
            nachtraege,
            NochOffen(zeitraum, berechnung),
            [.. RegelwerkAuskunft.Vorlaeufig(zeitraum.Jahr, RegelwerkBereich.Uva).Select(punkt => punkt.Text)],
            UvaHinweise.Fuer(kennzahlen))
        {
            Vergleich = vergleich,
            Abweichende = abweichende,
        };
    }

    /// <summary>
    /// The Buchungen behind a difference to the reports of a period (<paramref name="gemeldeteIds"/>): those that count in it
    /// and differ from what the report read (<see cref="BuchungViews.UvaOf"/>), and those the report contained that count
    /// elsewhere now. Ordered by their day, then Belegnummer.
    /// </summary>
    private async Task<List<UvaBuchungAbweichung>> AbweichendeAsync(Berechnung berechnung, IReadOnlySet<Guid> gemeldeteIds, CancellationToken cancellationToken)
    {
        var daten = berechnung.Daten;
        var liste = new List<(Buchung Buchung, BuchungStichtag Stichtag, UvaAbweichungsgrund Grund, string? JetztIn)>();
        foreach (var buchung in berechnung.ImZeitraum)
        {
            var stichtag = daten.Stichtage[buchung.Id];
            if (BuchungViews.UvaOf(buchung, stichtag, daten.Perioden) is { WeichtAb: true })
            {
                var enthalten = buchung.MeldungId is { } id && gemeldeteIds.Contains(id);
                liste.Add((buchung, stichtag, enthalten ? UvaAbweichungsgrund.Geaendert : UvaAbweichungsgrund.NichtGemeldet, null));
            }
        }

        // Contained in a report of this period, counting elsewhere now (or nowhere yet: unpaid again under Istbesteuerung).
        var hier = berechnung.ImZeitraum.Select(buchung => buchung.Id).ToHashSet();
        var ids = gemeldeteIds.ToList();
        var weg = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.MeldungId != null && ids.Contains(buchung.MeldungId.Value) && buchung.Status == BuchungStatus.Gemeldet)
            .ToListAsync(cancellationToken);
        var partnerIds = weg.Select(buchung => buchung.GeschaeftspartnerId).Where(id => !daten.PartnerNamen.ContainsKey(id)).Distinct().ToList();
        var weitereNamen = partnerIds.Count == 0
            ? []
            : await context.Set<Geschaeftspartner>().AsNoTracking().Where(partner => partnerIds.Contains(partner.Id)).ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);
        foreach (var buchung in weg.Where(buchung => !hier.Contains(buchung.Id)))
        {
            var stichtag = daten.Perioden.Stichtag(buchung);
            var jetzt = stichtag.Vorlaeufig ? null : daten.Perioden.ZeitraumOf(stichtag.PeriodenTag)?.Label;
            liste.Add((buchung, stichtag, UvaAbweichungsgrund.Verschoben, jetzt));
        }

        return
        [
            .. liste
                .OrderBy(entry => entry.Stichtag.Tag)
                .ThenBy(entry => entry.Buchung.Belegnummer, StringComparer.Ordinal)
                .Select(entry => new UvaBuchungAbweichung(
                    entry.Buchung.Id,
                    entry.Buchung.Belegnummer,
                    daten.PartnerNamen.GetValueOrDefault(entry.Buchung.GeschaeftspartnerId) ?? weitereNamen.GetValueOrDefault(entry.Buchung.GeschaeftspartnerId, string.Empty),
                    entry.Stichtag.Tag,
                    entry.Grund,
                    entry.JetztIn)),
        ];
    }

    private static UvaNochOffen NochOffen(Voranmeldungszeitraum zeitraum, Berechnung berechnung)
    {
        var daten = berechnung.Daten;
        // A Vorschlag counts where its dates put it once confirmed; an unpaid one (Istbesteuerung) in no period yet, so
        // nowhere – its Belegdatum only stands in.
        var vorschlaege = daten.Buchungen.Count(buchung => buchung.Status == BuchungStatus.Vorschlag
                && !daten.Stichtage[buchung.Id].Vorlaeufig
                && zeitraum.Contains(daten.Stichtage[buchung.Id].PeriodenTag));
        var belege = daten.OffeneBelege.Count(eingang => zeitraum.Contains(eingang));
        var ohneBeleg = berechnung.ImZeitraum.Where(buchung => !daten.MitBeleg.Contains(buchung.Id));
        var unbezahlt = daten.Buchungen.Where(buchung =>
            buchung.Status != BuchungStatus.Vorschlag && daten.Stichtage[buchung.Id].Vorlaeufig && zeitraum.Contains(buchung.Belegdatum));
        return new UvaNochOffen(vorschlaege, belege, Brutto(berechnung, ohneBeleg), Brutto(berechnung, unbezahlt));
    }

    private static UvaZeitraumView ZeitraumView(
        Voranmeldungszeitraum zeitraum,
        Berechnung berechnung,
        IReadOnlyList<UvaMeldung> kette,
        DateOnly heute,
        IReadOnlyDictionary<Guid, string> namen,
        DateOnly? gefuehrtAb = null) =>
        new UvaZeitraumView(
            zeitraum.Kennung,
            zeitraum.Art,
            zeitraum.Nummer,
            zeitraum.Label,
            zeitraum.Von,
            zeitraum.Bis,
            zeitraum.Faelligkeit,
            LageOf(zeitraum, heute),
            kette.Count switch { 0 => UvaZeitraumStatus.Offen, 1 => UvaZeitraumStatus.Gemeldet, _ => UvaZeitraumStatus.Berichtigt },
            kette.Count == 0 ? null : MeldungView(kette[^1], namen),
            berechnung.Auswertung is { } auswertung ? UvaErgebnisView.From(auswertung.Ergebnis) : null,
            kette.Count > 0 && berechnung.Auswertung is { } aktuell && UvaVergleich.Compare(kette[^1], aktuell).Count > 0,
            zeitraum.MeldbarAb,
            kette.Count == 0 && BuchungPerioden.VorDerAnwendung(zeitraum, heute, gefuehrtAb))
        {
            Differenz = kette.Count > 0 && berechnung.Auswertung is { } laut ? laut.Ergebnis.SignedAmount - kette[^1].Ergebnis : null,
        };

    private static UvaMeldungView MeldungView(UvaMeldung meldung, IReadOnlyDictionary<Guid, string> namen) =>
        new(
            meldung.Id,
            meldung.IsBerichtigung,
            meldung.GemeldetAm,
            meldung.RecordedAt,
            namen.GetValueOrDefault(meldung.RecordedBy, string.Empty),
            UvaErgebnisView.From(UvaErgebnis.FromKennzahl095(meldung.Ergebnis)),
            meldung.Regelwerk,
            [.. meldung.Kennzahlen.Select(wert => new UvaGemeldeterWert(wert.Kennzahl, wert.Betrag, wert.Steuer))]);

    private static UvaKennzahlView KennzahlView(UvaKennzahl kennzahl, decimal betrag, decimal? steuer, IReadOnlyList<UvaPostenView> posten, IReadOnlyList<UvaPostenView> steuerPosten) =>
        new(kennzahl.Nummer, kennzahl.Role, kennzahl.Label, kennzahl.Explanation, betrag, steuer, posten, steuerPosten);

    /// <summary>The items behind a figure, in the order of their Buchungen (by Stichtag, then Belegnummer).</summary>
    private static List<UvaPostenView> Posten(Berechnung berechnung, IEnumerable<UvaPosten> posten) =>
        [
            .. posten
                .Select(entry => (Entry: berechnung.Positionen[entry.PositionId], entry.Amount))
                .Select(item => PostenView(berechnung.Daten, item.Entry.Buchung, item.Entry.Position, item.Amount))
                .OrderBy(view => view.Datum)
                .ThenBy(view => view.Belegnummer, StringComparer.Ordinal)
                .ThenBy(view => view.PositionNr),
        ];

    /// <summary>Every position of the Buchungen with its gross amount as on the Beleg; Ausgaben negative, as in the Buchungsliste.</summary>
    private static List<UvaPostenView> Brutto(Berechnung berechnung, IEnumerable<Buchung> buchungenListe) =>
        [
            .. buchungenListe
                .OrderBy(buchung => berechnung.Daten.Stichtage[buchung.Id].Tag)
                .ThenBy(buchung => buchung.Belegnummer, StringComparer.Ordinal)
                .SelectMany(buchung => buchung.Positionen.Select(position =>
                    PostenView(berechnung.Daten, buchung, position, buchung.Art == BuchungArt.Ausgabe ? -position.Brutto : position.Brutto))),
        ];

    private static UvaPostenView PostenView(Daten daten, Buchung buchung, BuchungPosition position, decimal betrag)
    {
        var stichtag = daten.Stichtage[buchung.Id];
        return new(
            buchung.Id,
            position.Nr,
            stichtag.Tag,
            buchung.Belegnummer,
            daten.PartnerNamen.GetValueOrDefault(buchung.GeschaeftspartnerId, string.Empty),
            position.Bezeichnung ?? daten.KategorieNamen.GetValueOrDefault(position.KategorieId, string.Empty),
            betrag,
            stichtag.Nachgeholt ? daten.Perioden.ZeitraumOf(stichtag.Tag)?.Label : null);
    }

    /// <summary>
    /// The Buchungen whose Stichtag falls into the period, and the figures the rule set calculates from
    /// their positions. Vorschläge count nowhere, unpaid Buchungen (Istbesteuerung) not yet; a Storno
    /// counts in the period of its own dates, its original in its own, and reads its keys as its original's year did. An
    /// Ausgabe caught up from a reported period counts in the period it was caught up in.
    /// </summary>
    private static Berechnung Berechne(Voranmeldungszeitraum zeitraum, Daten daten)
    {
        var imZeitraum = daten.Buchungen
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .Where(buchung => daten.Stichtage[buchung.Id] is { Vorlaeufig: false } stichtag && zeitraum.Contains(stichtag.PeriodenTag))
            .ToList();
        var positionen = new Dictionary<Guid, (Buchung Buchung, BuchungPosition Position)>();
        foreach (var buchung in imZeitraum)
        {
            foreach (var position in buchung.Positionen)
            {
                positionen[Guid.NewGuid()] = (buchung, position);
            }
        }

        var auswertung = Regelwerke.Exists(zeitraum.Jahr)
            ? Regelwerke.ForJahr(zeitraum.Jahr).CalculateUva(positionen.Select(entry =>
                new UvaPosition(
                    entry.Key,
                    entry.Value.Position.Steuerschluessel,
                    entry.Value.Position.Netto,
                    entry.Value.Position.Umsatzsteuer,
                    entry.Value.Position.PrivatanteilProzent ?? 0m,
                    daten.OriginalJahre.TryGetValue(entry.Value.Buchung.Id, out var originalJahr) ? originalJahr : null,
                    daten.Perioden.OhneVorsteuerabzug(entry.Value.Buchung))))
            : null;
        return new Berechnung(daten, imZeitraum, positionen, auswertung);
    }

    /// <summary>Everything about the Buchungen that may fall between two days, read once.</summary>
    private async Task<Daten> LoadAsync(DateOnly von, DateOnly bis, BuchungPerioden perioden, bool tracked, CancellationToken cancellationToken)
    {
        var set = context.Set<Buchung>();
        var query = BuchungenQuery.Kandidaten(tracked ? set : set.AsNoTracking(), von, bis);
        var liste = await query.ToListAsync(cancellationToken);
        var ids = liste.Select(buchung => buchung.Id).ToList();
        var partnerIds = liste.Select(buchung => buchung.GeschaeftspartnerId).Distinct().ToList();
        var partnerNamen = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(partner => partnerIds.Contains(partner.Id))
            .ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);
        var kategorieNamen = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, kategorie => kategorie.Name, cancellationToken);
        var mitBeleg = (await context.Set<Beleg>().AsNoTracking()
                .Where(beleg => beleg.BuchungId != null && ids.Contains(beleg.BuchungId.Value))
                .Select(beleg => beleg.BuchungId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();

        // Belege waiting for the Belegprüfung, by the day they came in (Austrian time).
        var offen = await context.Set<Beleg>().AsNoTracking()
            .Wartend(context)
            .Select(beleg => beleg.EingegangenAm)
            .ToListAsync(cancellationToken);

        return new Daten(
            liste,
            liste.ToDictionary(buchung => buchung.Id, perioden.StichtagWieBestaetigt),
            partnerNamen,
            kategorieNamen,
            mitBeleg,
            [.. offen.Select(moment => DateOnly.FromDateTime(BuchungenQuery.InAustria(moment).DateTime))],
            await OriginalJahreAsync(liste, perioden, cancellationToken),
            perioden);
    }

    /// <summary>For each Storno among the Buchungen: the year of the rule set its original was booked with.</summary>
    private async Task<Dictionary<Guid, int>> OriginalJahreAsync(IReadOnlyList<Buchung> liste, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var originalIds = liste.Where(buchung => buchung.StornoVonId is not null).Select(buchung => buchung.StornoVonId!.Value).Distinct().ToList();
        if (originalIds.Count == 0)
        {
            return [];
        }

        // With the Positionen: their keys decide the Stichtag (BuchungPerioden.Stichtag).
        var originale = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => originalIds.Contains(buchung.Id))
            .ToDictionaryAsync(buchung => buchung.Id, cancellationToken);
        return liste
            .Where(buchung => buchung.StornoVonId is { } originalId && originale.ContainsKey(originalId))
            .ToDictionary(buchung => buchung.Id, buchung => perioden.Stichtag(originale[buchung.StornoVonId!.Value]).Tag.Year);
    }

    /// <summary>The names of the people who marked the reports, as they are now.</summary>
    private async Task<Dictionary<Guid, string>> NamenAsync(IEnumerable<UvaMeldung> meldungen, CancellationToken cancellationToken)
    {
        var ids = meldungen.Select(meldung => meldung.RecordedBy).Distinct().ToList();
        return ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);
    }

    private sealed record Daten(
        IReadOnlyList<Buchung> Buchungen,
        IReadOnlyDictionary<Guid, BuchungStichtag> Stichtage,
        IReadOnlyDictionary<Guid, string> PartnerNamen,
        IReadOnlyDictionary<Guid, string> KategorieNamen,
        IReadOnlySet<Guid> MitBeleg,
        IReadOnlyList<DateOnly> OffeneBelege,
        IReadOnlyDictionary<Guid, int> OriginalJahre,
        BuchungPerioden Perioden);

    private sealed record Berechnung(
        Daten Daten,
        IReadOnlyList<Buchung> ImZeitraum,
        IReadOnlyDictionary<Guid, (Buchung Buchung, BuchungPosition Position)> Positionen,
        UvaAuswertung? Auswertung);
}
