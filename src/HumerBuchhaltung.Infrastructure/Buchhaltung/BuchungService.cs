using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <remarks>
/// Every query here is limited to the open Mandant by the context itself; whatever an input
/// refers to must be found within that limit. The Buchung itself guards its invariants (amounts
/// add up, status steps, nothing changes once reported); this service adds what needs data or
/// the rule set: references, Kategorien and Steuerschlüssel that fit, reported periods, duplicates.
/// </remarks>
internal sealed class BuchungService(AppDbContext context, MandantScope scope, IActorProvider actors, TimeProvider time) : IBuchungService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ReferenceViolation = 547;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    private readonly BuchungChecks _checks = new(context);

    public async Task<BuchungenJahr?> ListAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);

        // A coarse filter in the database, the exact one by the rule set below.
        var candidates = await BuchungenQuery.Kandidaten(context.Set<Buchung>().AsNoTracking(), new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31))
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        var imJahr = candidates.Where(buchung => perioden.Stichtag(buchung).Tag.Year == jahr).ToList();

        var views = await BuchungViews.ToViewsAsync(context, imJahr, perioden, cancellationToken);
        var gemeldet = perioden.Meldungen
            .Where(meldung => meldung.Jahr == jahr && !meldung.IsBerichtigung)
            .OrderBy(meldung => meldung.Von)
            .Select(meldung => new GemeldeterZeitraum(meldung.Bezeichnung, meldung.Von, meldung.Bis, meldung.GemeldetAm))
            .ToList();

        // What the screen says about the books in general: the way of taxing that applies now, or at the end of a past year.
        var today = BuchungenQuery.Today(time);
        var stand = jahr == today.Year ? today : new DateOnly(jahr, 12, 31);
        return new BuchungenJahr(jahr, perioden.VersteuerungsartOn(stand), views, gemeldet);
    }

    public async Task<BuchungView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchung = await context.Set<Buchung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return buchung is null ? null : (await BuchungViews.ToViewsAsync(context, [buchung], await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))[0];
    }

    public Task<BuchungResult> CreateAsync(BuchungEingabe eingabe, CancellationToken cancellationToken) =>
        RecordAsync(eingabe, nachtragIn: null, cancellationToken);

    public Task<BuchungResult> CreateNachtragAsync(BuchungEingabe eingabe, Voranmeldungszeitraum zeitraum, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zeitraum);
        return RecordAsync(eingabe, zeitraum, cancellationToken);
    }

    /// <summary>
    /// Enters a Buchung. Into a reported period only as a Nachtrag that names exactly that period;
    /// it is then neither reported nor part of the report until a Berichtigung reports it.
    /// </summary>
    private async Task<BuchungResult> RecordAsync(BuchungEingabe eingabe, Voranmeldungszeitraum? nachtragIn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var data = eingabe.ToData();
        var herkunft = eingabe.Herkunft ?? Herkunft.Manuell;
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);

        var (invalid, stichtag) = await _checks.CheckAsync(data, perioden, Enum.IsDefined(herkunft) ? [] : [new FieldError("herkunft", FieldErrorCode.InvalidValue)], cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var (belegeInvalid, belege) = await _checks.BelegeZumErfassenAsync(eingabe.BelegIds, cancellationToken);
        if (belegeInvalid is not null)
        {
            return belegeInvalid;
        }

        if (nachtragIn is not null)
        {
            if (stichtag!.Vorlaeufig || !nachtragIn.Contains(stichtag.Tag) || perioden.GemeldetIn(stichtag) is null)
            {
                // A Nachtrag goes into the reported period it names, or nowhere: anything else is booked the usual way.
                return BuchungResult.Invalid([], [new BuchungRuleError(stichtag.Vorlaeufig ? "zahlungsdatum" : stichtag.Field, BuchungRule.NachtragNichtImZeitraum, nachtragIn.Label)]);
            }
        }
        else if (BuchungChecks.Sperre(stichtag!, stichtag!.Field, perioden) is { } sperre)
        {
            return BuchungResult.Locked(sperre);
        }

        if (!eingabe.TrotzdemSpeichern && await _checks.DuplicateAsync(data, perioden, cancellationToken) is { } existing)
        {
            return BuchungResult.Duplicate(existing);
        }

        var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, data, herkunft, BuchungChecks.Confirm(actors, time));
        context.Add(buchung);
        belege.ForEach(beleg => beleg.LinkTo(buchung));
        try
        {
            // One SaveChanges, one transaction: the Buchung is saved with all its Belege or not at all.
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A Beleg was laid elsewhere or discarded at the same moment.
            return BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegSchonZugeordnet)]);
        }

        return BuchungResult.Ok((await BuchungViews.ToViewsAsync(context, [buchung], perioden, cancellationToken))[0]);
    }

    public async Task<BuchungResult> UpdateAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var buchung = await context.Set<Buchung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (buchung is null)
        {
            return BuchungResult.Failed(BuchungFailure.NotFound);
        }

        if (eingabe.BelegIds is { Count: > 0 })
        {
            return BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegeNurBeimErfassen)]);
        }

        if (eingabe.Version is not { } version)
        {
            return BuchungResult.Invalid([new FieldError("version", FieldErrorCode.Required)], []);
        }

        if (buchung.IsLocked)
        {
            return BuchungResult.Locked(new BuchungSperre(null, null, buchung.Status));
        }

        if (await Jahresuebernahmen.FuerBuchungAsync(context, id, cancellationToken) is { } herkunft)
        {
            return BuchungResult.AusJahresuebernahme(herkunft);
        }

        if (buchung.IsStorno || buchung.Status != BuchungStatus.Geprueft)
        {
            return BuchungResult.Failed(BuchungFailure.NotPossible);
        }

        if (version != buchung.Version)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var data = eingabe.ToData();
        var (invalid, stichtag) = await _checks.CheckAsync(data, perioden, [], cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        // Neither out of a reported period nor into one.
        if (BuchungChecks.Sperre(perioden.Stichtag(buchung), null, perioden) is { } alt)
        {
            return BuchungResult.Locked(alt);
        }

        if (BuchungChecks.Sperre(stichtag!, stichtag!.Field, perioden) is { } neu)
        {
            return BuchungResult.Locked(neu);
        }

        context.Entry(buchung).Property(entity => entity.Version).OriginalValue = version;
        buchung.Change(data, BuchungChecks.Confirm(actors, time));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        return BuchungResult.Ok((await BuchungViews.ToViewsAsync(context, [buchung], perioden, cancellationToken))[0]);
    }

    public async Task<BuchungResult> StornoAsync(Guid id, StornoEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var original = await context.Set<Buchung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (original is null)
        {
            return BuchungResult.Failed(BuchungFailure.NotFound);
        }

        if (original.IsStorno || original.Status == BuchungStatus.Vorschlag)
        {
            return BuchungResult.Failed(BuchungFailure.NotPossible);
        }

        if (await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(storno => storno.StornoVonId == id, cancellationToken))
        {
            return BuchungResult.Failed(BuchungFailure.AlreadyCancelled);
        }

        var datum = eingabe.Datum ?? BuchungenQuery.Today(time);
        var zahlungsdatum = eingabe.Zahlungsdatum ?? (original.Zahlungsdatum is null ? null : datum);
        var check = new Checker()
            .Day("datum", datum, required: true)
            .Day("zahlungsdatum", zahlungsdatum, required: false)
            .Optional("begruendung", eingabe.Begruendung, Limits.Note);
        if (check.Errors.Count > 0)
        {
            return BuchungResult.Invalid(check.Errors, []);
        }

        // The Storno counts in its own period, with the rules of its own year (§ 16 UStG).
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var stichtag = perioden.Stichtag(original.Art, datum, datum, zahlungsdatum);
        var field = eingabe.Zahlungsdatum is not null && stichtag.Field == "zahlungsdatum" ? "zahlungsdatum" : "datum";
        var ruleErrors = new List<BuchungRuleError>();
        var jahr = stichtag.Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            ruleErrors.Add(new BuchungRuleError(field, BuchungRule.KeinRegelwerk, Jahr: jahr));
        }
        else
        {
            var regelwerk = Regelwerke.ForJahr(jahr);
            ruleErrors.AddRange(original.Positionen
                .Where(position => !regelwerk.TryGetSteuerschluessel(position.Steuerschluessel, out _))
                .Select(position => position.Steuerschluessel)
                .Distinct(StringComparer.Ordinal)
                .Select(code => new BuchungRuleError(field, BuchungRule.SteuerschluesselUnbekannt, code, Jahr: jahr)));
        }

        if (ruleErrors.Count > 0)
        {
            return BuchungResult.Invalid([], ruleErrors);
        }

        if (BuchungChecks.Sperre(stichtag, field, perioden) is { } sperre)
        {
            return BuchungResult.Locked(sperre);
        }

        var storno = Buchung.Storno(Guid.CreateVersion7(), original, datum, zahlungsdatum, eingabe.Begruendung, BuchungChecks.Confirm(actors, time));
        context.Add(storno);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Someone else cancelled it a moment earlier.
            return BuchungResult.Failed(BuchungFailure.AlreadyCancelled);
        }

        return BuchungResult.Ok((await BuchungViews.ToViewsAsync(context, [storno], perioden, cancellationToken))[0]);
    }

    public async Task<BuchungResult> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchung = await context.Set<Buchung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (buchung is null)
        {
            return BuchungResult.Failed(BuchungFailure.NotFound);
        }

        if (version is { } expected && expected != buchung.Version)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        if (buchung.IsLocked)
        {
            return BuchungResult.Locked(new BuchungSperre(null, null, buchung.Status));
        }

        // Its transfer takes it back, after letting go of it; never the Buchungen alone.
        if (await Jahresuebernahmen.FuerBuchungAsync(context, id, cancellationToken) is { } herkunft)
        {
            return BuchungResult.AusJahresuebernahme(herkunft);
        }

        // What is not reported itself may go even from a reported period: a Nachtrag waiting for its
        // Berichtigung is part of no report yet, so taking it back changes nothing that was reported.
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var referenced =
            await context.Set<Beleg>().AnyAsync(beleg => beleg.BuchungId == id, cancellationToken)
            || await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(storno => storno.StornoVonId == id, cancellationToken)
            || await context.Set<Wirtschaftsgut>().AnyAsync(gut => gut.BuchungId == id || gut.AbgangBuchungId == id, cancellationToken);
        if (referenced)
        {
            return BuchungResult.Failed(BuchungFailure.InUse);
        }

        var view = (await BuchungViews.ToViewsAsync(context, [buchung], perioden, cancellationToken))[0];
        buchung.EnsureDeletable();
        if (version is { } original)
        {
            context.Entry(buchung).Property(entity => entity.Version).OriginalValue = original;
        }

        context.Remove(buchung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            return BuchungResult.Failed(BuchungFailure.InUse);
        }

        return BuchungResult.Ok(view);
    }
}
