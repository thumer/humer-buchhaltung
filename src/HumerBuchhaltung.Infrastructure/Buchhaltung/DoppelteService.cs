using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Bank;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself: a Buchung of another Mandant is never found, neither as
/// the other side of a merge nor as a match. Everything goes through the one rule <see cref="Geschaeftsfall"/>
/// (<see cref="Geschaeftsfaelle"/>).
/// </para>
/// <para>
/// Merging is one save, one transaction: the staying Buchung (its payment where it changes, by the same checks as a change in
/// the Buchungsliste, <see cref="BuchungService.AendernAsync"/>), the Belege laid over, every assignment of a bank line moved
/// as a new assignment, a line whose confirmed Vorschlag was the deleted Buchung turned into an assigned line, and the other
/// Buchung deleted like <see cref="BuchungService.DeleteAsync"/> – no Storno; a report keeps its figures, a reported side
/// shows as a difference on the UVA page. Both versions are
/// checked; the change log records every record of the step. The bank files are not touched: the rows of the bank are changed
/// here directly, under the rules of docs/BANKIMPORT.md (an assignment is created by a person, taken back on the bank page).
/// </para>
/// </remarks>
internal sealed class DoppelteService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    BuchungService buchungen,
    IBelegService belege) : IDoppelteService
{
    private const int ReferenceViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    /// <summary>The days before and after a year whose Buchungen may pair with one counting in it.</summary>
    private const int Rand = 45;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<IReadOnlyList<GeschaeftsfallTreffer>?> PassendeBuchungenAsync(Guid belegId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var beleg = await context.Set<Beleg>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == belegId, cancellationToken);
        if (beleg is null)
        {
            return null;
        }

        if ((await ErkanntJeBeleg.LesenAsync(context, [belegId], cancellationToken)).GetValueOrDefault(belegId) is not { } erkannt)
        {
            return [];
        }

        var seite = Seite(erkannt);
        var kandidaten = (await Geschaeftsfaelle.KandidatenAsync(
                Geschaeftsfaelle.Zaehlende(context),
                seite.Brutto is { } brutto ? [brutto] : [],
                seite.GeschaeftspartnerId is { } partner && seite.Belegnummer is not null ? [partner] : [],
                cancellationToken))
            .Where(buchung => buchung.Id != beleg.BuchungId && Geschaeftsfaelle.Vergleichbar(seite, buchung))
            .ToList();
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var kurzformen = await Geschaeftsfaelle.KurzformenAsync(context, kandidaten, perioden, cancellationToken);

        // Those that still lack their Beleg first: that is where a Beleg is laid.
        return
        [
            .. Geschaeftsfaelle.Vergleichen(seite, kurzformen, GeschaeftsfallStaerke.Moeglich)
                .OrderBy(entry => entry.Buchung.HatBeleg)
                .ThenByDescending(entry => entry.Vergleich.Punkte)
                .Take(IDoppelteService.MaxTreffer)
                .Select(entry => Geschaeftsfaelle.Treffer(entry.Buchung, entry.Vergleich)),
        ];
    }

    public async Task<IReadOnlyList<BelegTreffer>?> PassendeBelegeAsync(Guid buchungId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchung = await context.Set<Buchung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == buchungId, cancellationToken);
        if (buchung is null)
        {
            return null;
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var seite = Geschaeftsfaelle.Seite((await Geschaeftsfaelle.KurzformenAsync(context, [buchung], perioden, cancellationToken))[0]);
        var wartend = await context.Set<Beleg>().AsNoTracking().Wartend(context).Select(beleg => beleg.Id).ToListAsync(cancellationToken);
        var erkannt = await ErkanntJeBeleg.LesenAsync(context, wartend, cancellationToken);
        var treffer = erkannt
            .Select(entry => (BelegId: entry.Key, Vergleich: Geschaeftsfall.Vergleichen(seite, Seite(entry.Value)), entry.Value.Belegdatum))
            .Where(entry => entry.Vergleich is not null)
            .OrderByDescending(entry => entry.Vergleich!.Punkte)
            .ThenBy(entry => entry.Belegdatum is { } tag ? Math.Abs(tag.DayNumber - buchung.Belegdatum.DayNumber) : int.MaxValue)
            .ThenBy(entry => entry.BelegId)
            .Take(IDoppelteService.MaxTreffer)
            .ToList();

        var result = new List<BelegTreffer>();
        foreach (var (belegId, vergleich, _) in treffer)
        {
            if (await belege.GetAsync(belegId, cancellationToken) is { } info)
            {
                result.Add(new BelegTreffer(info, vergleich!.Staerke, DoppelteTexte.Gruende(vergleich.Gruende)));
            }
        }

        return result;
    }

    public async Task<MoeglicheDoppelte?> MoeglicheDoppelteAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var (paare, verworfen, perioden) = await PaareAsync(jahr, cancellationToken);
        var namen = await NamenAsync([.. verworfen.Select(entry => entry.Entscheidung.EntschiedenVon).Distinct()], cancellationToken);
        return new MoeglicheDoppelte(
            jahr,
            [.. paare.Select(paar => Paar(paar.A, paar.B, paar.Vergleich, perioden, null))],
            [.. verworfen.Select(entry => Paar(entry.A, entry.B, entry.Vergleich, perioden, View(entry.Entscheidung, namen)))]);
    }

    /// <summary>How many pairs <see cref="MoeglicheDoppelteAsync"/> lists for the year, for the start page.</summary>
    public async Task<int> AnzahlAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        return jahr is < 2000 or > 2100 ? 0 : (await PaareAsync(jahr, cancellationToken)).Paare.Count;
    }

    public async Task<DoppelteResult<ZusammenfuehrungVorschau>> VorschauAsync(Guid id, ZusammenfuehrungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        try
        {
            var plan = await PlanAsync(id, eingabe, versionenPflicht: false, cancellationToken);
            if (plan.Fehler is { } fehler)
            {
                return fehler.Failure == DoppelteFailure.Abgelehnt && plan.Bleibt is { } bleibt && plan.Entfaellt is { } entfaellt
                    ? DoppelteResult<ZusammenfuehrungVorschau>.Ok(new ZusammenfuehrungVorschau(bleibt.View, entfaellt.View, null, null, fehler.Ablehnung))
                    : new DoppelteResult<ZusammenfuehrungVorschau>(null, fehler.Failure, fehler.Errors, fehler.Ablehnung);
            }

            // The staying Buchung as the change makes it (its payment, where it counts), with the Belege and lines it receives.
            var ergebnis = (await BuchungViews.ToViewsAsync(context, [plan.Bleibt!.Buchung], plan.Perioden!, cancellationToken))[0];
            ergebnis = ergebnis with { BelegIds = [.. plan.Bleibt.View.BelegIds, .. plan.Entfaellt!.View.BelegIds] };
            ergebnis = ergebnis with { Bankzeilen = [.. plan.Bleibt.View.Bankzeilen, .. plan.Entfaellt.View.Bankzeilen] };
            return DoppelteResult<ZusammenfuehrungVorschau>.Ok(new ZusammenfuehrungVorschau(plan.Bleibt.View, plan.Entfaellt.View, ergebnis, plan.Folgen, null));
        }
        finally
        {
            // A preview changes nothing: whatever the plan changed on the tracked records goes.
            context.ChangeTracker.Clear();
        }
    }

    public async Task<DoppelteResult<Zusammengefuehrt>> ZusammenfuehrenAsync(Guid id, ZusammenfuehrungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var plan = await PlanAsync(id, eingabe, versionenPflicht: true, cancellationToken);
        if (plan.Fehler is { } fehler)
        {
            context.ChangeTracker.Clear();
            return new DoppelteResult<Zusammengefuehrt>(null, fehler.Failure, fehler.Errors, fehler.Ablehnung);
        }

        var bleibt = plan.Bleibt!;
        var entfaellt = plan.Entfaellt!;
        var folgen = plan.Folgen!;
        var durch = BuchungChecks.Confirm(actors, time);

        // The Belege of the other one prove the staying one now.
        foreach (var beleg in await context.Set<Beleg>().Where(beleg => beleg.BuchungId == entfaellt.Buchung.Id).ToListAsync(cancellationToken))
        {
            beleg.Unlink();
            beleg.LinkTo(bleibt.Buchung);
        }

        // The lines of the bank: each assignment moves as a new one of the staying Buchung, by the current person. Where the
        // payment of the staying Buchung changes with it, the assignment remembers the payment before (taking the line back on
        // the bank page restores it); otherwise the payment stays the Buchung's own.
        var zahlungGeaendert = folgen.Zahlung == ZahlungNachZusammenfuehren.Uebernommen;
        var vorherDatum = plan.VorherZahlungsdatum;
        var vorherWeg = plan.VorherZahlungsweg;
        var zuordnungen = await context.Set<Bankzuordnung>().Where(zuordnung => zuordnung.BuchungId == entfaellt.Buchung.Id).ToListAsync(cancellationToken);
        var zeilenImEingang = await context.Set<Bankbewegung>()
            .Where(zeile => zeile.Stand == BankbewegungStand.ImEingang && zeile.VorschlagBuchungId == entfaellt.Buchung.Id)
            .ToListAsync(cancellationToken);
        var neu = new List<(Guid ZeileId, decimal Betrag, bool ZahlungGesetzt)>();
        neu.AddRange(zuordnungen.Select(zuordnung => (zuordnung.BankbewegungId, zuordnung.Betrag, zahlungGeaendert && zuordnung.ZahlungGesetzt)));

        // A Vorschlag made from a line carries the line twice – as its assignment and as the line's Vorschlag: it moves once.
        var zugeordnet = zuordnungen.Select(zuordnung => zuordnung.BankbewegungId).ToHashSet();
        neu.AddRange(zeilenImEingang.Where(zeile => !zugeordnet.Contains(zeile.Id)).Select(zeile => (zeile.Id, zeile.Betrag, false)));
        if (zahlungGeaendert && neu.Count > 0 && !neu.Any(entry => entry.ZahlungGesetzt))
        {
            var tage = await context.Set<Bankbewegung>().AsNoTracking()
                .Where(zeile => neu.Select(entry => entry.ZeileId).Contains(zeile.Id))
                .ToDictionaryAsync(zeile => zeile.Id, zeile => zeile.Buchungsdatum, cancellationToken);
            var letzte = neu.Select((entry, index) => (entry, index)).MaxBy(item => (tage.GetValueOrDefault(item.entry.ZeileId), item.entry.ZeileId)).index;
            neu[letzte] = neu[letzte] with { ZahlungGesetzt = true };
        }

        context.RemoveRange(zuordnungen);
        foreach (var zeile in zeilenImEingang)
        {
            // The confirmed Vorschlag of the line goes; the line counts as assigned to the staying Buchung, and can be taken
            // back on the bank page like any assigned line.
            zeile.Oeffnen();
            zeile.Zuordnen(durch);
        }

        foreach (var (zeileId, betrag, zahlungGesetzt) in neu)
        {
            context.Add(Bankzuordnung.Create(Guid.CreateVersion7(), mandantId, zeileId, bleibt.Buchung.Id, null, betrag, zahlungGesetzt, vorherDatum, vorherWeg, durch));
        }

        // A decision „ist nicht doppelt“ about the deleted Buchung says nothing any more.
        var entfallenId = entfaellt.Buchung.Id;
        context.RemoveRange(await context.Set<NichtDoppelt>()
            .Where(entscheidung => entscheidung.BuchungId == entfallenId || entscheidung.AndereBuchungId == entfallenId)
            .ToListAsync(cancellationToken));

        entfaellt.Buchung.EnsureDeletable();
        context.Remove(entfaellt.Buchung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return DoppelteResult<Zusammengefuehrt>.Failed(DoppelteFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            context.ChangeTracker.Clear();
            return DoppelteResult<Zusammengefuehrt>.Abgelehnt(new ZusammenfuehrungAblehnung(
                ZusammenfuehrungHindernis.InVerwendung,
                DoppelteTexte.Ablehnung(ZusammenfuehrungHindernis.InVerwendung, entfaellt.Kurz)));
        }

        var view = (await BuchungViews.ToViewsAsync(context, [bleibt.Buchung], plan.Perioden!, cancellationToken))[0];
        return DoppelteResult<Zusammengefuehrt>.Ok(new Zusammengefuehrt(view, new BuchungVerweis(entfaellt.Kurz.Id, entfaellt.Kurz.Belegnummer, entfaellt.Kurz.Stichtag), folgen));
    }

    public async Task<DoppelteResult<NichtDoppeltView>> NichtDoppeltAsync(NichtDoppeltEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var errors = new List<FieldError>();
        if (eingabe.BuchungId is not { } eine || eine == Guid.Empty)
        {
            errors.Add(new FieldError("buchungId", FieldErrorCode.Required));
        }

        if (eingabe.AndereBuchungId is not { } andere || andere == Guid.Empty)
        {
            errors.Add(new FieldError("andereBuchungId", FieldErrorCode.Required));
        }
        else if (andere == eingabe.BuchungId)
        {
            errors.Add(new FieldError("andereBuchungId", FieldErrorCode.InvalidValue));
        }

        if (errors.Count > 0)
        {
            return DoppelteResult<NichtDoppeltView>.Invalid([.. errors]);
        }

        var ids = new[] { eingabe.BuchungId!.Value, eingabe.AndereBuchungId!.Value };
        if (await context.Set<Buchung>().IgnoreAutoIncludes().CountAsync(buchung => ids.Contains(buchung.Id), cancellationToken) < 2)
        {
            return DoppelteResult<NichtDoppeltView>.Failed(DoppelteFailure.NotFound);
        }

        if (await FindeEntscheidungAsync(ids[0], ids[1], cancellationToken) is { } bestehend)
        {
            return DoppelteResult<NichtDoppeltView>.Ok(await ViewAsync(bestehend, cancellationToken));
        }

        var entscheidung = NichtDoppelt.Create(Guid.CreateVersion7(), mandantId, ids[0], ids[1], BuchungChecks.Confirm(actors, time));
        context.Add(entscheidung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // The same decision at the same moment by someone else: it stands.
            context.ChangeTracker.Clear();
            return await FindeEntscheidungAsync(ids[0], ids[1], cancellationToken) is { } zugleich
                ? DoppelteResult<NichtDoppeltView>.Ok(await ViewAsync(zugleich, cancellationToken))
                : DoppelteResult<NichtDoppeltView>.Failed(DoppelteFailure.Stale);
        }

        return DoppelteResult<NichtDoppeltView>.Ok(await ViewAsync(entscheidung, cancellationToken));
    }

    public async Task<DoppelteResult<NichtDoppeltView>> NichtDoppeltZuruecknehmenAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var entscheidung = await context.Set<NichtDoppelt>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (entscheidung is null)
        {
            return DoppelteResult<NichtDoppeltView>.Failed(DoppelteFailure.NotFound);
        }

        var view = await ViewAsync(entscheidung, cancellationToken);
        context.Remove(entscheidung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return DoppelteResult<NichtDoppeltView>.Failed(DoppelteFailure.NotFound);
        }

        return DoppelteResult<NichtDoppeltView>.Ok(view);
    }

    /// <summary>A Beleg as the rule sees it by what its recognition read: a document without payment.</summary>
    private static GeschaeftsfallSeite Seite(BelegErkannt erkannt) =>
        new(erkannt.Art, erkannt.Brutto, erkannt.GeschaeftspartnerId, erkannt.Belegnummer, erkannt.Belegdatum, null, HatBeleg: true, HatBankzeile: false);

    /// <summary>
    /// The pairs of the year: likely or sure, at least one side counting in the year, each Buchung in one pair at most (the
    /// strongest first), without the pairs a person called „nicht doppelt“ – those come separately.
    /// </summary>
    private async Task<(List<(Lage A, Lage B, GeschaeftsfallVergleich Vergleich)> Paare, List<(Lage A, Lage B, GeschaeftsfallVergleich Vergleich, NichtDoppelt Entscheidung)> Verworfen, BuchungPerioden Perioden)> PaareAsync(
        int jahr,
        CancellationToken cancellationToken)
    {
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var von = new DateOnly(jahr, 1, 1).AddDays(-Rand);
        var bis = new DateOnly(jahr, 12, 31).AddDays(Rand);
        var buchungenImFenster = await BuchungenQuery.Kandidaten(Geschaeftsfaelle.Zaehlende(context), von, bis).ToListAsync(cancellationToken);
        var lagen = await LagenAsync(buchungenImFenster, perioden, cancellationToken);
        var entscheidungen = await context.Set<NichtDoppelt>().AsNoTracking().ToListAsync(cancellationToken);
        var verworfenePaare = entscheidungen.ToDictionary(entscheidung => (entscheidung.BuchungId, entscheidung.AndereBuchungId));

        // Only those that could meet: the same amount, or the same document of the same partner.
        var gruppen = lagen.Values.GroupBy(lage => Math.Abs(lage.Kurz.Brutto)).Select(gruppe => gruppe.ToList())
            .Concat(lagen.Values
                .Where(lage => Belegnummern.Vergleichsform(lage.Kurz.Belegnummer).Length > 0)
                .GroupBy(lage => (lage.Kurz.GeschaeftspartnerId, Belegnummern.Vergleichsform(lage.Kurz.Belegnummer)))
                .Select(gruppe => gruppe.ToList()));
        var gefunden = new Dictionary<(Guid, Guid), (Lage A, Lage B, GeschaeftsfallVergleich Vergleich)>();
        foreach (var gruppe in gruppen.Where(gruppe => gruppe.Count > 1))
        {
            for (var i = 0; i < gruppe.Count; i++)
            {
                for (var j = i + 1; j < gruppe.Count; j++)
                {
                    var (a, b) = (gruppe[i], gruppe[j]);
                    var schluessel = NichtDoppelt.Paar(a.Kurz.Id, b.Kurz.Id);
                    if (gefunden.ContainsKey(schluessel) || (a.Kurz.Stichtag.Year != jahr && b.Kurz.Stichtag.Year != jahr))
                    {
                        continue;
                    }

                    if (Geschaeftsfall.Vergleichen(Geschaeftsfaelle.Seite(a.Kurz), Geschaeftsfaelle.Seite(b.Kurz)) is { Staerke: >= GeschaeftsfallStaerke.Wahrscheinlich } vergleich)
                    {
                        gefunden[schluessel] = (a, b, vergleich);
                    }
                }
            }
        }

        var reihe = gefunden.Values
            .OrderByDescending(paar => paar.Vergleich.Punkte)
            .ThenBy(paar => Math.Abs(paar.A.Kurz.Belegdatum.DayNumber - paar.B.Kurz.Belegdatum.DayNumber))
            .ThenBy(paar => paar.A.Kurz.Stichtag)
            .ThenBy(paar => NichtDoppelt.Paar(paar.A.Kurz.Id, paar.B.Kurz.Id).Erste)
            .ToList();
        var paare = new List<(Lage A, Lage B, GeschaeftsfallVergleich Vergleich)>();
        var verworfen = new List<(Lage A, Lage B, GeschaeftsfallVergleich Vergleich, NichtDoppelt Entscheidung)>();
        var vergeben = new HashSet<Guid>();
        foreach (var paar in reihe)
        {
            if (verworfenePaare.TryGetValue(NichtDoppelt.Paar(paar.A.Kurz.Id, paar.B.Kurz.Id), out var entscheidung))
            {
                verworfen.Add((paar.A, paar.B, paar.Vergleich, entscheidung));
            }
            else if (!vergeben.Contains(paar.A.Kurz.Id) && !vergeben.Contains(paar.B.Kurz.Id))
            {
                // Otherwise one of the two is in a stronger pair already and shown there.
                vergeben.Add(paar.A.Kurz.Id);
                vergeben.Add(paar.B.Kurz.Id);
                paare.Add(paar);
            }
        }

        return (paare, verworfen, perioden);
    }

    /// <summary>A pair as the list shows it: the one recommended to stay first, what merging would do or why it is not possible.</summary>
    private static DoppeltesPaar Paar(Lage a, Lage b, GeschaeftsfallVergleich vergleich, BuchungPerioden perioden, NichtDoppeltView? entscheidung)
    {
        var (bleibt, entfaellt) = Geschaeftsfall.ErsteBleibt(Geschaeftsfaelle.Seite(a.Kurz), Geschaeftsfaelle.Seite(b.Kurz)) ? (a, b) : (b, a);

        // Recommended is a way that works: when only the other direction does, that one.
        if (Hindernis(bleibt, entfaellt) is not null && Hindernis(entfaellt, bleibt) is null)
        {
            (bleibt, entfaellt) = (entfaellt, bleibt);
        }

        var hindernis = Hindernis(bleibt, entfaellt);
        return new DoppeltesPaar(
            bleibt.Kurz,
            entfaellt.Kurz,
            vergleich.Staerke,
            DoppelteTexte.Gruende(vergleich.Gruende),
            hindernis is null ? Folgen(bleibt, entfaellt, perioden) : null,
            hindernis,
            entscheidung);
    }

    /// <summary>
    /// Both Buchungen tracked, checked, and the staying one changed in memory where its payment changes; nothing saved. The one
    /// place every refusal of a merge is decided.
    /// </summary>
    private async Task<Plan> PlanAsync(Guid id, ZusammenfuehrungEingabe eingabe, bool versionenPflicht, CancellationToken cancellationToken)
    {
        var errors = new List<FieldError>();
        if (eingabe.AndereBuchungId is not { } andereId || andereId == Guid.Empty)
        {
            errors.Add(new FieldError("andereBuchungId", FieldErrorCode.Required));
        }

        if (versionenPflicht && eingabe.Version is null)
        {
            errors.Add(new FieldError("version", FieldErrorCode.Required));
        }

        if (versionenPflicht && eingabe.AndereVersion is null)
        {
            errors.Add(new FieldError("andereVersion", FieldErrorCode.Required));
        }

        if (errors.Count > 0)
        {
            return Plan.Mit(new DoppelteResult<Zusammengefuehrt>(null, DoppelteFailure.Invalid, errors));
        }

        var ids = new[] { id, eingabe.AndereBuchungId!.Value };
        var tracked = await context.Set<Buchung>().Where(buchung => ids.Contains(buchung.Id)).ToListAsync(cancellationToken);
        if (tracked.Find(buchung => buchung.Id == id) is not { } bleibtBuchung || tracked.Find(buchung => buchung.Id == ids[1]) is not { } entfaelltBuchung)
        {
            return Plan.Mit(DoppelteResult<Zusammengefuehrt>.Failed(DoppelteFailure.NotFound));
        }

        if ((eingabe.Version is { } version && version != bleibtBuchung.Version)
            || (eingabe.AndereVersion is { } andereVersion && andereVersion != entfaelltBuchung.Version))
        {
            return Plan.Mit(DoppelteResult<Zusammengefuehrt>.Failed(DoppelteFailure.Stale));
        }

        context.Entry(bleibtBuchung).Property(entity => entity.Version).OriginalValue = bleibtBuchung.Version;
        context.Entry(entfaelltBuchung).Property(entity => entity.Version).OriginalValue = entfaelltBuchung.Version;

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var lagen = await LagenAsync(tracked, perioden, cancellationToken);
        var (bleibt, entfaellt) = (lagen[id], lagen[ids[1]]);
        if (Hindernis(bleibt, entfaellt) is { } hindernis)
        {
            return Plan.Mit(DoppelteResult<Zusammengefuehrt>.Abgelehnt(hindernis)) with { Bleibt = bleibt, Entfaellt = entfaellt };
        }

        var folgen = Folgen(bleibt, entfaellt, perioden);
        var vorherDatum = bleibtBuchung.Zahlungsdatum;
        var vorherWeg = bleibtBuchung.Zahlungsweg;
        if (folgen.Zahlung == ZahlungNachZusammenfuehren.Uebernommen)
        {
            // The payment taken over passes every check a change of the payment in the Buchungsliste passes.
            var data = bleibtBuchung.ToData() with { Zahlungsdatum = folgen.Zahlungsdatum, Zahlungsweg = folgen.Zahlungsweg };
            if (await buchungen.AendernAsync(bleibtBuchung, data, perioden, cancellationToken) is { } abgelehnt)
            {
                var ablehnung = new ZusammenfuehrungAblehnung(ZusammenfuehrungHindernis.Zahlung, DoppelteTexte.Ablehnung(ZusammenfuehrungHindernis.Zahlung)) { Buchung = abgelehnt };
                return Plan.Mit(DoppelteResult<Zusammengefuehrt>.Abgelehnt(ablehnung)) with { Bleibt = bleibt, Entfaellt = entfaellt };
            }

            // Where it counts now, by its new payment.
            var stichtag = perioden.Stichtag(bleibtBuchung);
            folgen = folgen with
            {
                Satz = DoppelteTexte.Folgen(folgen.Zahlung, folgen.Zahlungsdatum, folgen.Zahlungsweg, stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag)?.Label, stichtag.Tag.Year),
            };
        }

        return new Plan(null, bleibt, entfaellt, folgen, perioden, vorherDatum, vorherWeg);
    }

    /// <summary>
    /// Why <paramref name="entfaellt"/> cannot be merged into <paramref name="bleibt"/>, or null. The fixed hindrances in one
    /// place, in the order a person would fix them; the payment taken over is checked by the books when merging.
    /// </summary>
    private static ZusammenfuehrungAblehnung? Hindernis(Lage bleibt, Lage entfaellt)
    {
        ZusammenfuehrungAblehnung Nein(ZusammenfuehrungHindernis grund, Lage? betroffen = null, Lage? andere = null, int? jahr = null) =>
            new(grund, DoppelteTexte.Ablehnung(grund, betroffen?.Kurz, andere?.Kurz, jahr));

        Lage[] beide = [bleibt, entfaellt];
        if (bleibt.Kurz.Id == entfaellt.Kurz.Id)
        {
            return Nein(ZusammenfuehrungHindernis.Selbe);
        }

        if (beide.FirstOrDefault(lage => lage.Kurz.Status == BuchungStatus.Vorschlag) is { } vorschlag)
        {
            return Nein(ZusammenfuehrungHindernis.Vorschlag, vorschlag);
        }

        if (beide.FirstOrDefault(lage => lage.Buchung.IsStorno || lage.View.StorniertDurch is not null) is { } storno)
        {
            return Nein(ZusammenfuehrungHindernis.Storno, storno);
        }

        if (bleibt.Kurz.Art != entfaellt.Kurz.Art)
        {
            return Nein(ZusammenfuehrungHindernis.ArtVerschieden);
        }

        if (bleibt.Kurz.Brutto != entfaellt.Kurz.Brutto)
        {
            return Nein(ZusammenfuehrungHindernis.BetragVerschieden, bleibt, entfaellt);
        }

        // Reported is no hindrance: both sides change while their year is open, and the UVA shows the difference to the report.
        if (beide.FirstOrDefault(lage => lage.Kurz.Status == BuchungStatus.Festgeschrieben) is { } festgeschrieben)
        {
            return Nein(ZusammenfuehrungHindernis.Gemeldet, festgeschrieben);
        }

        if (beide.FirstOrDefault(lage => lage.AbgeschlossenesJahr is not null) is { } abgeschlossen)
        {
            return Nein(ZusammenfuehrungHindernis.JahrAbgeschlossen, abgeschlossen, jahr: abgeschlossen.AbgeschlossenesJahr);
        }

        if (beide.FirstOrDefault(lage => lage.View.Jahresuebernahme is not null) is { } uebernahme)
        {
            return Nein(ZusammenfuehrungHindernis.AusJahresuebernahme, uebernahme);
        }

        if (entfaellt.View.Rechnung is not null)
        {
            return Nein(ZusammenfuehrungHindernis.AusRechnung, entfaellt);
        }

        if (entfaellt.Wirtschaftsgut)
        {
            return Nein(ZusammenfuehrungHindernis.Wirtschaftsgut, entfaellt);
        }

        if (bleibt.Kurz.HatBankzeile && entfaellt.Kurz.HatBankzeile)
        {
            return Nein(ZusammenfuehrungHindernis.BeideBankzeilen);
        }

        // The payment of an invoice's Buchung is confirmed on the invoice only.
        return bleibt.View.Rechnung is not null && Zahlung(bleibt, entfaellt) == ZahlungNachZusammenfuehren.Uebernommen
            ? Nein(ZusammenfuehrungHindernis.RechnungUnbezahlt, bleibt)
            : null;
    }

    /// <summary>
    /// Which payment counts afterwards: the other's when the staying one is unpaid, or when only the other's payment is backed
    /// by a bank line; otherwise its own.
    /// </summary>
    private static ZahlungNachZusammenfuehren Zahlung(Lage bleibt, Lage entfaellt) =>
        entfaellt.Kurz.Zahlungsdatum is not null
        && (bleibt.Kurz.Zahlungsdatum is null
            || (entfaellt.Kurz.HatBankzeile && !bleibt.Kurz.HatBankzeile && bleibt.View.Rechnung is null)) // a paid invoice keeps the payment confirmed on it
        && (bleibt.Kurz.Zahlungsdatum != entfaellt.Kurz.Zahlungsdatum || bleibt.Kurz.Zahlungsweg != entfaellt.Kurz.Zahlungsweg)
            ? ZahlungNachZusammenfuehren.Uebernommen
            : ZahlungNachZusammenfuehren.Eigene;

    /// <summary>What merging does, as far as it can be said without changing anything: where it counts by its dates.</summary>
    private static ZusammenfuehrungFolgen Folgen(Lage bleibt, Lage entfaellt, BuchungPerioden perioden)
    {
        var zahlung = Zahlung(bleibt, entfaellt);
        var (tag, weg) = zahlung == ZahlungNachZusammenfuehren.Uebernommen
            ? (entfaellt.Kurz.Zahlungsdatum, entfaellt.Kurz.Zahlungsweg)
            : (bleibt.Kurz.Zahlungsdatum, bleibt.Kurz.Zahlungsweg);
        var buchung = bleibt.Buchung;
        var stichtag = perioden.Stichtag(buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, tag, buchung.Positionen.Select(position => position.Steuerschluessel));
        return new ZusammenfuehrungFolgen(
            entfaellt.Kurz.BelegIds,
            entfaellt.Kurz.Bankzeilen,
            tag,
            weg,
            zahlung,
            DoppelteTexte.Folgen(zahlung, tag, weg, stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag)?.Label, stichtag.Tag.Year));
    }

    /// <summary>What decides about Buchungen in a merge, read for all at once: view, short form, invoice, Wirtschaftsgut, closed year.</summary>
    private async Task<Dictionary<Guid, Lage>> LagenAsync(IReadOnlyList<Buchung> liste, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        if (liste.Count == 0)
        {
            return [];
        }

        var ids = liste.Select(buchung => buchung.Id).ToList();
        var views = (await BuchungViews.ToViewsAsync(context, liste, perioden, cancellationToken)).ToDictionary(view => view.Id);
        var mitGut = (await context.Set<Wirtschaftsgut>().AsNoTracking()
                .Where(gut => (gut.BuchungId != null && ids.Contains(gut.BuchungId.Value)) || (gut.AbgangBuchungId != null && ids.Contains(gut.AbgangBuchungId.Value)))
                .Select(gut => new { gut.BuchungId, gut.AbgangBuchungId })
                .ToListAsync(cancellationToken))
            .SelectMany(gut => new[] { gut.BuchungId, gut.AbgangBuchungId })
            .OfType<Guid>()
            .ToHashSet();
        var abgeschlossen = await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken);
        return liste.ToDictionary(
            buchung => buchung.Id,
            buchung => new Lage(
                buchung,
                views[buchung.Id],
                Geschaeftsfaelle.Kurzform(views[buchung.Id]),
                mitGut.Contains(buchung.Id),
                buchung.Status == BuchungStatus.Vorschlag ? null : JahresabschlussRegel.ErstesAbgeschlossenes(JahresabschlussRegel.Jahre(buchung, perioden), abgeschlossen)));
    }

    private Task<NichtDoppelt?> FindeEntscheidungAsync(Guid eine, Guid andere, CancellationToken cancellationToken)
    {
        var (erste, zweite) = NichtDoppelt.Paar(eine, andere);
        return context.Set<NichtDoppelt>().AsNoTracking().SingleOrDefaultAsync(entscheidung => entscheidung.BuchungId == erste && entscheidung.AndereBuchungId == zweite, cancellationToken);
    }

    private async Task<NichtDoppeltView> ViewAsync(NichtDoppelt entscheidung, CancellationToken cancellationToken) =>
        View(entscheidung, await NamenAsync([entscheidung.EntschiedenVon], cancellationToken));

    private static NichtDoppeltView View(NichtDoppelt entscheidung, IReadOnlyDictionary<Guid, string> namen) =>
        new(entscheidung.Id, entscheidung.BuchungId, entscheidung.AndereBuchungId, namen.GetValueOrDefault(entscheidung.EntschiedenVon), entscheidung.EntschiedenAm);

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

    /// <summary>One Buchung in a merge: the record (tracked when merging), its view and short form, and what keeps it.</summary>
    private sealed record Lage(Buchung Buchung, BuchungView View, BuchungKurzform Kurz, bool Wirtschaftsgut, int? AbgeschlossenesJahr);

    private sealed record Plan(
        DoppelteResult<Zusammengefuehrt>? Fehler,
        Lage? Bleibt,
        Lage? Entfaellt,
        ZusammenfuehrungFolgen? Folgen,
        BuchungPerioden? Perioden,
        DateOnly? VorherZahlungsdatum,
        Zahlungsweg VorherZahlungsweg)
    {
        public static Plan Mit(DoppelteResult<Zusammengefuehrt> fehler) => new(fehler, null, null, null, null, null, Zahlungsweg.Bank);
    }
}
