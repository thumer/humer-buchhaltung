using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself. Confirming runs the same checks
/// as entering a Buchung by hand (<see cref="BuchungChecks"/>), so a Vorschlag never counts with less
/// than a typed Buchung would need. Every step on several Vorschläge checks all of them first and
/// saves once, in one transaction: all of them change, or none.
/// </para>
/// <para>
/// A rejected Vorschlag is deleted; the change log keeps it with all its fields. Its Belege are not
/// deleted or discarded with it but return to the Belegprüfung: a rejection says that this Buchung, as
/// prepared, is not to be booked – a wrong preparation, or the document booked already – not that the
/// document is worthless. The Belegprüfung decides about the document (book it, lay it to the existing
/// Buchung, or discard it), so nothing that came in is lost by a rejection.
/// </para>
/// <para>
/// Undoing a rejection takes the Vorschlag back from the client, because the change log names
/// partners and Kategorien by their names, not their IDs. What it may not decide comes from the
/// change log instead: that this person rejected exactly this Vorschlag of this Mandant within
/// <see cref="IVorschlagService.UndoWindow"/>, and its origin, label and arrival. What comes back is a
/// Vorschlag again; so a restore can never make a Buchung count without a confirmation.
/// </para>
/// </remarks>
internal sealed class VorschlagService(AppDbContext context, MandantScope scope, IActorProvider actors, TimeProvider time) : IVorschlagService
{
    private const int ReferenceViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private readonly BuchungChecks _checks = new(context);

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<VorschlaegeEingereicht> ProposeAsync(VorschlaegeEinreichen einreichen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(einreichen);
        var mandantId = MandantId;
        var check = new Checker()
            .Defined("herkunft", (Herkunft?)einreichen.Herkunft)
            .Optional("bezeichnung", einreichen.Bezeichnung, Buchung.UrheberMaxLength);
        if (einreichen.Herkunft == Herkunft.Manuell)
        {
            // What a person types is entered as a Buchung and confirmed at once, never proposed.
            check.Add("herkunft", FieldErrorCode.InvalidValue);
        }

        var eingaben = einreichen.Vorschlaege ?? [];
        if (eingaben.Count == 0)
        {
            check.Add("vorschlaege", FieldErrorCode.Required);
        }
        else if (eingaben.Count > VorschlaegeEinreichen.MaxVorschlaege)
        {
            check.Add("vorschlaege", FieldErrorCode.TooMany, VorschlaegeEinreichen.MaxVorschlaege);
        }

        if (check.Errors.Count > 0)
        {
            return new VorschlaegeEingereicht([], check.Errors, []);
        }

        var now = time.GetUtcNow();
        var fehler = new List<VorschlagFehler>();
        var vorschlaege = new List<(Buchung Buchung, List<Beleg> Belege)>();
        var genannteBelege = new HashSet<Guid>();
        for (var index = 0; index < eingaben.Count; index++)
        {
            if (eingaben[index]?.Buchung is not { } data)
            {
                fehler.Add(new VorschlagFehler(index, BuchungResult.Invalid([new FieldError("buchung", FieldErrorCode.Required)], [])));
                continue;
            }

            var errors = await _checks.ShapeAndReferencesAsync(data, [], cancellationToken);
            if (errors.Count > 0)
            {
                fehler.Add(new VorschlagFehler(index, BuchungResult.Invalid(errors, [])));
                continue;
            }

            var (belegeInvalid, belege) = await _checks.BelegeZumErfassenAsync(eingaben[index].BelegIds, cancellationToken);
            if (belegeInvalid is not null || belege.Any(beleg => !genannteBelege.Add(beleg.Id)))
            {
                fehler.Add(new VorschlagFehler(index, belegeInvalid ?? BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegSchonZugeordnet)])));
                continue;
            }

            vorschlaege.Add((Buchung.Propose(Guid.CreateVersion7(), mandantId, data, einreichen.Herkunft, einreichen.Bezeichnung, now), belege));
        }

        if (fehler.Count > 0)
        {
            return new VorschlaegeEingereicht([], [], fehler);
        }

        foreach (var (buchung, belege) in vorschlaege)
        {
            context.Add(buchung);
            belege.ForEach(beleg => beleg.LinkTo(buchung));
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // A Beleg was laid elsewhere or discarded at the same moment; nothing was stored.
            var betroffen = exception.Entries.Select(entry => entry.Entity).OfType<Beleg>().Select(beleg => beleg.Id).ToHashSet();
            context.ChangeTracker.Clear();
            return new VorschlaegeEingereicht(
                [],
                [],
                [
                    .. vorschlaege
                        .Select((vorschlag, index) => (vorschlag.Belege, index))
                        .Where(entry => entry.Belege.Any(beleg => betroffen.Contains(beleg.Id)))
                        .Select(entry => new VorschlagFehler(entry.index, BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegSchonZugeordnet)]))),
                ]);
        }

        return new VorschlaegeEingereicht([.. vorschlaege.Select(vorschlag => vorschlag.Buchung.Id)], [], []);
    }

    public async Task<IReadOnlyList<VorschlagView>> ListAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var vorschlaege = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status == BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        var views = await ToViewsAsync(vorschlaege, await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken);
        return
        [
            .. views
                .OrderBy(view => view.EingegangenAm)
                .ThenBy(view => view.Buchung.Stichtag)
                .ThenBy(view => view.Buchung.Belegnummer, StringComparer.Create(CultureInfo.GetCultureInfo("de-AT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase)),
        ];
    }

    public async Task<VorschlagView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var vorschlag = await context.Set<Buchung>().AsNoTracking()
            .SingleOrDefaultAsync(buchung => buchung.Id == id && buchung.Status == BuchungStatus.Vorschlag, cancellationToken);
        return vorschlag is null ? null : (await ToViewsAsync([vorschlag], await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))[0];
    }

    public async Task<VorschlagChangeResult> ChangeAsync(Guid id, BuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var vorschlag = await context.Set<Buchung>().SingleOrDefaultAsync(buchung => buchung.Id == id, cancellationToken);
        if (StepRefusal(vorschlag, eingabe.Version) is { } refusal)
        {
            return VorschlagChangeResult.Refused(refusal);
        }

        if (eingabe.BelegIds is { Count: > 0 })
        {
            return VorschlagChangeResult.Refused(BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegeNurBeimErfassen)]));
        }

        var data = eingabe.ToData();
        var errors = await _checks.ShapeAndReferencesAsync(data, [], cancellationToken);
        if (errors.Count > 0)
        {
            return VorschlagChangeResult.Refused(BuchungResult.Invalid(errors, []));
        }

        context.Entry(vorschlag!).Property(entity => entity.Version).OriginalValue = eingabe.Version!.Value;
        vorschlag!.ChangeVorschlag(data);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VorschlagChangeResult.Refused(BuchungResult.Failed(BuchungFailure.Stale));
        }

        return VorschlagChangeResult.Ok((await ToViewsAsync([vorschlag], await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))[0]);
    }

    public async Task<VorschlaegeResult<BuchungView>> ConfirmAsync(IReadOnlyList<VorschlagBestaetigung> bestaetigungen, CancellationToken cancellationToken)
    {
        EnsureStep(bestaetigungen?.Select(entry => entry.Id));
        var confirmation = BuchungChecks.Confirm(actors, time);
        var vorschlaege = await LoadTrackedAsync(bestaetigungen!.Select(entry => entry.Id), cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);

        // What each Vorschlag has besides its fields – its Belege, the bank line it was made from – for the rule of the same
        // business case (docs/DOPPELTE.md).
        var kurzformen = (await Geschaeftsfaelle.KurzformenAsync(context, [.. vorschlaege.Values], perioden, cancellationToken)).ToDictionary(kurz => kurz.Id);
        var problems = new List<VorschlagProblem>();
        var plan = new List<(Buchung Buchung, int Version, BuchungData? Geaendert, BuchungStichtag Stichtag)>();
        var geplant = new List<(BuchungKurzform Kurz, GeschaeftsfallSeite Seite)>();
        foreach (var bestaetigung in bestaetigungen!)
        {
            var vorschlag = vorschlaege.GetValueOrDefault(bestaetigung.Id);
            if (StepRefusal(vorschlag, bestaetigung.Version) is { } refusal)
            {
                problems.Add(new VorschlagProblem(bestaetigung.Id, refusal));
                continue;
            }

            if (bestaetigung.Buchung?.BelegIds is { Count: > 0 })
            {
                problems.Add(new VorschlagProblem(bestaetigung.Id, BuchungResult.Invalid([], [new BuchungRuleError(BuchungChecks.BelegIdsField, BuchungRule.BelegeNurBeimErfassen)])));
                continue;
            }

            // Exactly what a Buchung entered by hand has to pass: shape, references, rules of its year.
            var data = bestaetigung.Buchung?.ToData() ?? vorschlag!.ToData();
            var (invalid, stichtag) = await _checks.CheckAsync(data, perioden, [], cancellationToken);
            if (invalid is not null)
            {
                problems.Add(new VorschlagProblem(bestaetigung.Id, invalid));
                continue;
            }

            // Nothing is confirmed into a closed year (S1-14).
            if (await _checks.AbgeschlossenAsync(stichtag!, perioden, null, data.Zahlungsdatum, stichtag!.Field, cancellationToken) is { } jahrSperre)
            {
                problems.Add(new VorschlagProblem(bestaetigung.Id, BuchungResult.Locked(jahrSperre)));
                continue;
            }

            // As when entered by hand: an Ausgabe of a reported period catches its Vorsteuer up in the open period.
            var (sperre, eingeordnet) = BuchungChecks.Einordnen(data, stichtag!, stichtag!.Field, perioden);
            if (sperre is not null)
            {
                problems.Add(new VorschlagProblem(bestaetigung.Id, BuchungResult.Locked(sperre)));
                continue;
            }

            stichtag = eingeordnet;

            var kurz = kurzformen[vorschlag!.Id];
            var seite = Geschaeftsfaelle.Seite(data, kurz.HatBeleg, kurz.HatBankzeile || kurz.Herkunft == Herkunft.Bank, [.. kurz.Bankzeilen.Select(zeile => zeile.Text)]);
            if (!bestaetigung.TrotzdemSpeichern)
            {
                var doppelte = await _checks.DoppelteAsync(seite, perioden, cancellationToken);
                if (doppelte.Count == 0)
                {
                    // Two Vorschläge of the same business case confirmed together would count it twice as well.
                    doppelte = [.. geplant
                        .Select(entry => (entry.Kurz, Vergleich: Geschaeftsfall.Vergleichen(seite, entry.Seite)))
                        .Where(entry => entry.Vergleich is { Staerke: >= GeschaeftsfallStaerke.Wahrscheinlich })
                        .Select(entry => Geschaeftsfaelle.Treffer(entry.Kurz, entry.Vergleich!))];
                }

                if (doppelte.Count > 0)
                {
                    problems.Add(new VorschlagProblem(bestaetigung.Id, BuchungResult.Duplicate(doppelte)));
                    continue;
                }
            }

            plan.Add((vorschlag, bestaetigung.Version!.Value, bestaetigung.Buchung is null ? null : data, stichtag));
            geplant.Add((kurz, seite));
        }

        if (problems.Count > 0)
        {
            return VorschlaegeResult<BuchungView>.Refused(problems);
        }

        foreach (var (buchung, version, geaendert, eingeordnet) in plan)
        {
            context.Entry(buchung).Property(entity => entity.Version).OriginalValue = version;
            if (geaendert is null)
            {
                buchung.Confirm(confirmation, eingeordnet.NachgeholtAb);
            }
            else
            {
                buchung.Change(geaendert, confirmation, eingeordnet.NachgeholtAb);
            }
        }

        if (await SaveAsync(cancellationToken) is { } stale)
        {
            return VorschlaegeResult<BuchungView>.Refused(stale);
        }

        var views = (await BuchungViews.ToViewsAsync(context, [.. plan.Select(entry => entry.Buchung)], perioden, cancellationToken)).ToDictionary(view => view.Id);
        return VorschlaegeResult<BuchungView>.Ok([.. plan.Select(entry => views[entry.Buchung.Id])]);
    }

    public async Task<VorschlaegeResult<VorschlagView>> RejectAsync(IReadOnlyList<VorschlagVersion> vorschlaege, CancellationToken cancellationToken)
    {
        EnsureStep(vorschlaege?.Select(entry => entry.Id));
        var geladen = await LoadTrackedAsync(vorschlaege!.Select(entry => entry.Id), cancellationToken);
        var referenziert = await ReferencedAsync([.. geladen.Keys], cancellationToken);

        var problems = new List<VorschlagProblem>();
        foreach (var entry in vorschlaege!)
        {
            var vorschlag = geladen.GetValueOrDefault(entry.Id);
            if (StepRefusal(vorschlag, entry.Version) is { } refusal)
            {
                problems.Add(new VorschlagProblem(entry.Id, refusal));
            }
            else if (referenziert.Contains(entry.Id))
            {
                problems.Add(new VorschlagProblem(entry.Id, BuchungResult.Failed(BuchungFailure.InUse)));
            }
        }

        if (problems.Count > 0)
        {
            return VorschlaegeResult<VorschlagView>.Refused(problems);
        }

        var buchungen = vorschlaege!.Select(entry => geladen[entry.Id]).ToList();
        var views = (await ToViewsAsync(buchungen, await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken)).ToDictionary(view => view.Buchung.Id);

        // The Belege go back to the Belegprüfung, in the same save.
        var ids = buchungen.Select(buchung => buchung.Id).ToList();
        var belege = await context.Set<Beleg>().Where(beleg => beleg.BuchungId != null && ids.Contains(beleg.BuchungId.Value)).ToListAsync(cancellationToken);
        belege.ForEach(beleg => beleg.Unlink());
        foreach (var entry in vorschlaege!)
        {
            var buchung = geladen[entry.Id];
            context.Entry(buchung).Property(entity => entity.Version).OriginalValue = entry.Version!.Value;
            buchung.EnsureDeletable();
            context.Remove(buchung);
        }

        try
        {
            if (await SaveAsync(cancellationToken) is { } stale)
            {
                return VorschlaegeResult<VorschlagView>.Refused(stale);
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            context.ChangeTracker.Clear();
            return VorschlaegeResult<VorschlagView>.Refused([.. ids.Select(id => new VorschlagProblem(id, BuchungResult.Failed(BuchungFailure.InUse)))]);
        }

        return VorschlaegeResult<VorschlagView>.Ok([.. ids.Select(id => views[id])]);
    }

    public async Task<VorschlaegeResult<VorschlagView>> UnconfirmAsync(IReadOnlyList<VorschlagVersion> buchungen, CancellationToken cancellationToken)
    {
        EnsureStep(buchungen?.Select(entry => entry.Id));
        var person = BuchungChecks.Confirm(actors, time);
        var geladen = await LoadTrackedAsync(buchungen!.Select(entry => entry.Id), cancellationToken);
        var referenziert = await ReferencedAsync([.. geladen.Keys], cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);

        var problems = new List<VorschlagProblem>();
        foreach (var entry in buchungen!)
        {
            var refusal = geladen.GetValueOrDefault(entry.Id) switch
            {
                null => BuchungResult.Failed(BuchungFailure.NotFound),
                { IsLocked: true } locked => BuchungResult.Locked(new BuchungSperre(null, null, locked.Status)),

                // Only a confirmation from the Eingang, by this person and just now, is taken back here;
                // anything else is corrected with a Storno, so that nothing leaves the books unnoticed.
                { Status: not BuchungStatus.Geprueft } or { IsStorno: true } or { Herkunft: Herkunft.Manuell } => BuchungResult.Failed(BuchungFailure.NotPossible),
                { } buchung when buchung.ConfirmedBy != person.UserId || buchung.ConfirmedAt < person.At - IVorschlagService.UndoWindow => BuchungResult.Failed(BuchungFailure.NotPossible),
                _ when entry.Version is null => BuchungResult.Invalid([new FieldError("version", FieldErrorCode.Required)], []),
                { } buchung when buchung.Version != entry.Version => BuchungResult.Failed(BuchungFailure.Stale),
                _ when referenziert.Contains(entry.Id) => BuchungResult.Failed(BuchungFailure.InUse),
                { } buchung when BuchungChecks.Sperre(perioden.Stichtag(buchung), null, perioden) is { } sperre => BuchungResult.Locked(sperre),
                _ => null,
            };
            if (refusal is null && await _checks.AbgeschlossenAsync(geladen[entry.Id], perioden, cancellationToken) is { } jahrSperre)
            {
                // Confirmed into a year closed since: it stays as it is (S1-14).
                refusal = BuchungResult.Locked(jahrSperre);
            }

            if (refusal is not null)
            {
                problems.Add(new VorschlagProblem(entry.Id, refusal));
            }
        }

        if (problems.Count > 0)
        {
            return VorschlaegeResult<VorschlagView>.Refused(problems);
        }

        foreach (var entry in buchungen!)
        {
            var buchung = geladen[entry.Id];
            context.Entry(buchung).Property(entity => entity.Version).OriginalValue = entry.Version!.Value;
            buchung.Unconfirm();
        }

        if (await SaveAsync(cancellationToken) is { } stale)
        {
            return VorschlaegeResult<VorschlagView>.Refused(stale);
        }

        var views = (await ToViewsAsync([.. geladen.Values], perioden, cancellationToken)).ToDictionary(view => view.Buchung.Id);
        return VorschlaegeResult<VorschlagView>.Ok([.. buchungen!.Select(entry => views[entry.Id])]);
    }

    public async Task<VorschlaegeResult<VorschlagView>> RestoreAsync(IReadOnlyList<VorschlagWiederherstellung> vorschlaege, CancellationToken cancellationToken)
    {
        EnsureStep(vorschlaege?.Select(entry => entry.Id));
        var mandantId = MandantId;
        var person = BuchungChecks.Confirm(actors, time);
        var ids = vorschlaege!.Select(entry => entry.Id).ToList();
        var vorhanden = (await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(buchung => ids.Contains(buchung.Id))
                .Select(buchung => buchung.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var abgelehnt = await RejectedByPersonAsync(mandantId, ids, person, cancellationToken);

        var problems = new List<VorschlagProblem>();
        var plan = new List<(Buchung Buchung, List<Beleg> Belege)>();
        foreach (var entry in vorschlaege!)
        {
            // Only what this person rejected lately comes back, and as the change log says it came in.
            if (vorhanden.Contains(entry.Id) || !abgelehnt.TryGetValue(entry.Id, out var herkunft))
            {
                problems.Add(new VorschlagProblem(entry.Id, BuchungResult.Failed(BuchungFailure.NotPossible)));
                continue;
            }

            if (entry.Buchung is null)
            {
                problems.Add(new VorschlagProblem(entry.Id, BuchungResult.Invalid([new FieldError("buchung", FieldErrorCode.Required)], [])));
                continue;
            }

            var data = entry.Buchung.ToData();
            var errors = await _checks.ShapeAndReferencesAsync(data, [], cancellationToken);
            if (errors.Count > 0)
            {
                problems.Add(new VorschlagProblem(entry.Id, BuchungResult.Invalid(errors, [])));
                continue;
            }

            // Belege that were laid elsewhere (to a Buchung or a Lohnzettel) or discarded meanwhile stay where the person put them.
            var belegIds = (entry.BelegIds ?? []).Distinct().Take(BuchungEingabe.MaxBelege).ToList();
            var belege = belegIds.Count == 0
                ? []
                : await context.Set<Beleg>().Wartend(context).Where(beleg => belegIds.Contains(beleg.Id)).ToListAsync(cancellationToken);
            plan.Add((Buchung.Propose(entry.Id, mandantId, data, herkunft.Herkunft, herkunft.Urheber, herkunft.EingegangenAm), belege));
        }

        if (problems.Count > 0)
        {
            return VorschlaegeResult<VorschlagView>.Refused(problems);
        }

        foreach (var (buchung, belege) in plan)
        {
            context.Add(buchung);
            belege.Where(beleg => beleg.BuchungId is null).ToList().ForEach(beleg => beleg.LinkTo(buchung));
        }

        try
        {
            if (await SaveAsync(cancellationToken) is { } stale)
            {
                return VorschlaegeResult<VorschlagView>.Refused(stale);
            }
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Restored a moment earlier, from another window.
            context.ChangeTracker.Clear();
            return VorschlaegeResult<VorschlagView>.Refused([.. ids.Select(id => new VorschlagProblem(id, BuchungResult.Failed(BuchungFailure.NotPossible)))]);
        }

        var views = (await ToViewsAsync([.. plan.Select(entry => entry.Buchung)], await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken)).ToDictionary(view => view.Buchung.Id);
        return VorschlaegeResult<VorschlagView>.Ok([.. ids.Select(id => views[id])]);
    }

    /// <summary>A step names each Vorschlag once and not too many at once; anything else is a fault of the caller.</summary>
    private static void EnsureStep(IEnumerable<Guid>? ids)
    {
        var list = ids?.ToList() ?? throw new ArgumentNullException(nameof(ids));
        if (list.Count is 0 or > IVorschlagService.MaxJeSchritt || list.Distinct().Count() != list.Count)
        {
            throw new ArgumentException($"A step names one to {IVorschlagService.MaxJeSchritt} Vorschläge, each once.", nameof(ids));
        }
    }

    /// <summary>Why a step on a Vorschlag cannot start: gone, no longer a Vorschlag, or changed since it was read.</summary>
    private static BuchungResult? StepRefusal(Buchung? vorschlag, int? version) =>
        vorschlag switch
        {
            null => BuchungResult.Failed(BuchungFailure.NotFound),
            { IsLocked: true } => BuchungResult.Locked(new BuchungSperre(null, null, vorschlag.Status)),
            { Status: not BuchungStatus.Vorschlag } => BuchungResult.Failed(BuchungFailure.NotPossible),
            _ when version is null => BuchungResult.Invalid([new FieldError("version", FieldErrorCode.Required)], []),
            _ when version != vorschlag.Version => BuchungResult.Failed(BuchungFailure.Stale),
            _ => null,
        };

    private async Task<Dictionary<Guid, Buchung>> LoadTrackedAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var wanted = ids.ToList();
        return await context.Set<Buchung>().Where(buchung => wanted.Contains(buchung.Id)).ToDictionaryAsync(buchung => buchung.Id, cancellationToken);
    }

    /// <summary>The Buchungen among <paramref name="ids"/> that a Storno or a Wirtschaftsgut refers to.</summary>
    private async Task<HashSet<Guid>> ReferencedAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        var stornos = await context.Set<Buchung>().IgnoreAutoIncludes()
            .Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value))
            .Select(storno => storno.StornoVonId!.Value)
            .ToListAsync(cancellationToken);
        var gueter = await context.Set<Wirtschaftsgut>()
            .Where(gut => (gut.BuchungId != null && ids.Contains(gut.BuchungId.Value)) || (gut.AbgangBuchungId != null && ids.Contains(gut.AbgangBuchungId.Value)))
            .Select(gut => new { gut.BuchungId, gut.AbgangBuchungId })
            .ToListAsync(cancellationToken);
        return [.. stornos, .. gueter.SelectMany(gut => new[] { gut.BuchungId, gut.AbgangBuchungId }).OfType<Guid>().Where(ids.Contains)];
    }

    /// <summary>
    /// The Vorschläge among <paramref name="ids"/> this person deleted in this Mandant within the undo
    /// window, with origin, label and arrival as the change log recorded them before the delete.
    /// </summary>
    private async Task<Dictionary<Guid, (Herkunft Herkunft, string? Urheber, DateTimeOffset EingegangenAm)>> RejectedByPersonAsync(
        Guid mandantId,
        List<Guid> ids,
        Confirmation person,
        CancellationToken cancellationToken)
    {
        var keys = ids.Select(id => id.ToString()).ToList();
        var seit = person.At - IVorschlagService.UndoWindow;
        var entries = await context.AuditEntries.AsNoTracking()
            .Where(entry => entry.MandantId == mandantId && entry.EntityType == nameof(Buchung) && keys.Contains(entry.EntityId))
            .Where(entry => entry.Action == AuditAction.Deleted && entry.ActorId == person.UserId && entry.OccurredAt >= seit)
            .OrderByDescending(entry => entry.Id)
            .ToListAsync(cancellationToken);

        var found = new Dictionary<Guid, (Herkunft, string?, DateTimeOffset)>();
        foreach (var entry in entries)
        {
            var id = Guid.Parse(entry.EntityId, CultureInfo.InvariantCulture);
            var before = entry.Changes.ToDictionary(change => change.Field, change => change.Before, StringComparer.Ordinal);
            if (found.ContainsKey(id)
                || before.GetValueOrDefault(nameof(Buchung.Status)) != nameof(BuchungStatus.Vorschlag)
                || !Enum.TryParse<Herkunft>(before.GetValueOrDefault(nameof(Buchung.Herkunft)), out var herkunft)
                || !DateTimeOffset.TryParse(before.GetValueOrDefault(nameof(Buchung.CreatedAt)), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var eingegangen))
            {
                continue;
            }

            found[id] = (herkunft, before.GetValueOrDefault(nameof(Buchung.Urheber)), eingegangen);
        }

        return found;
    }

    /// <summary>Saves one step; someone else changed one of its Buchungen meanwhile → nothing is saved and each one changed is named.</summary>
    private async Task<IReadOnlyList<VorschlagProblem>?> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            var betroffen = exception.Entries.Select(entry => entry.Entity).OfType<Buchung>().Select(buchung => buchung.Id).ToList();
            context.ChangeTracker.Clear();
            return [.. betroffen.Select(id => new VorschlagProblem(id, BuchungResult.Failed(BuchungFailure.Stale)))];
        }
    }

    /// <summary>The Eingang's shape of the Vorschläge: the Buchung view, origin, period and the hints.</summary>
    private async Task<List<VorschlagView>> ToViewsAsync(IReadOnlyList<Buchung> vorschlaege, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var views = (await BuchungViews.ToViewsAsync(context, vorschlaege, perioden, cancellationToken)).ToDictionary(view => view.Id);
        var dubletten = await DuplicateHints.FindAsync(
            context,
            [
                .. vorschlaege.Select(vorschlag => new DuplicateHintQuery(
                    vorschlag.GeschaeftspartnerId,
                    vorschlag.Belegnummer,
                    vorschlag.Belegdatum,
                    vorschlag.Positionen.Sum(position => position.Brutto),
                    vorschlag.Art,
                    vorschlag.Id,
                    vorschlag.Zahlungsdatum,
                    views[vorschlag.Id].BelegIds.Count > 0,
                    views[vorschlag.Id].Bankzeilen.Count > 0 || vorschlag.Herkunft == Herkunft.Bank)),
            ],
            cancellationToken);
        var hinweise = await Uebernahmen.UebernahmeHinweise.FuerBuchungenAsync(context, [.. vorschlaege.Select(vorschlag => vorschlag.Id)], cancellationToken);
        foreach (var (id, erkannt) in await BelegerkennungHinweise.HinweiseFuerVorschlaegeAsync(context, [.. vorschlaege.Select(vorschlag => vorschlag.Id)], cancellationToken))
        {
            hinweise[id] = [.. hinweise.GetValueOrDefault(id) ?? [], .. erkannt];
        }

        var result = new List<VorschlagView>();
        for (var index = 0; index < vorschlaege.Count; index++)
        {
            var vorschlag = vorschlaege[index];
            // The period confirming it would book it into: for an Ausgabe of a reported period the one its Vorsteuer is caught up in.
            var stichtag = perioden.StichtagWieBestaetigt(vorschlag);
            var zeitraum = stichtag.Vorlaeufig ? null : perioden.ZeitraumOf(stichtag.PeriodenTag);
            var (invalid, _) = await _checks.CheckAsync(vorschlag.ToData(), perioden, [], cancellationToken);
            result.Add(new VorschlagView(views[vorschlag.Id], vorschlag.Urheber, vorschlag.CreatedAt, zeitraum?.Label, dubletten[index], invalid?.RuleErrors ?? [], hinweise.GetValueOrDefault(vorschlag.Id) ?? []));
        }

        return result;
    }
}
