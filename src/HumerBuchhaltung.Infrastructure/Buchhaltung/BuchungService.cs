using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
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
    private const string BelegIdsField = "belegIds";

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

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

        var views = await ToViewsAsync(imJahr, perioden, cancellationToken);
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
        return buchung is null ? null : (await ToViewsAsync([buchung], await BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken))[0];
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

        var (invalid, stichtag) = await CheckAsync(data, perioden, Enum.IsDefined(herkunft) ? [] : [new FieldError("herkunft", FieldErrorCode.InvalidValue)], cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var (belegeInvalid, belege) = await BelegeZumErfassenAsync(eingabe.BelegIds, cancellationToken);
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
        else if (Sperre(stichtag!, stichtag!.Field, perioden) is { } sperre)
        {
            return BuchungResult.Locked(sperre);
        }

        if (!eingabe.TrotzdemSpeichern && await DuplicateAsync(data, perioden, cancellationToken) is { } existing)
        {
            return BuchungResult.Duplicate(existing);
        }

        var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, data, herkunft, Confirm());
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
            return BuchungResult.Invalid([], [new BuchungRuleError(BelegIdsField, BuchungRule.BelegSchonZugeordnet)]);
        }

        return BuchungResult.Ok((await ToViewsAsync([buchung], perioden, cancellationToken))[0]);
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
            return BuchungResult.Invalid([], [new BuchungRuleError(BelegIdsField, BuchungRule.BelegeNurBeimErfassen)]);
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
        var (invalid, stichtag) = await CheckAsync(data, perioden, [], cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        // Neither out of a reported period nor into one.
        if (Sperre(perioden.Stichtag(buchung), null, perioden) is { } alt)
        {
            return BuchungResult.Locked(alt);
        }

        if (Sperre(stichtag!, stichtag!.Field, perioden) is { } neu)
        {
            return BuchungResult.Locked(neu);
        }

        context.Entry(buchung).Property(entity => entity.Version).OriginalValue = version;
        buchung.Change(data, Confirm());
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        return BuchungResult.Ok((await ToViewsAsync([buchung], perioden, cancellationToken))[0]);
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

        if (Sperre(stichtag, field, perioden) is { } sperre)
        {
            return BuchungResult.Locked(sperre);
        }

        var storno = Buchung.Storno(Guid.CreateVersion7(), original, datum, zahlungsdatum, eingabe.Begruendung, Confirm());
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

        return BuchungResult.Ok((await ToViewsAsync([storno], perioden, cancellationToken))[0]);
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

        var view = (await ToViewsAsync([buchung], perioden, cancellationToken))[0];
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

    /// <summary>The signed-in person confirms what is entered: no Buchung without a person.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A Buchung is entered and confirmed by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }

    /// <summary>
    /// The shape of the fields, the references within the open Mandant and the rules of the year
    /// the Buchung belongs to. Returns the refusal, or the Stichtag of a valid input.
    /// </summary>
    private async Task<(BuchungResult? Invalid, BuchungStichtag? Stichtag)> CheckAsync(
        BuchungData data,
        BuchungPerioden perioden,
        IReadOnlyList<FieldError> more,
        CancellationToken cancellationToken)
    {
        var errors = Buchung.Validate(data).Concat(more).ToList();
        if (errors.Count > 0)
        {
            return (BuchungResult.Invalid(errors, []), null);
        }

        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken);
        foreach (var reference in Buchung.References(data))
        {
            var exists = reference.EntityType == typeof(Kategorie)
                ? kategorien.ContainsKey(reference.Id)
                : reference.EntityType == typeof(Geschaeftspartner)
                    ? await context.Set<Geschaeftspartner>().AnyAsync(partner => partner.Id == reference.Id, cancellationToken)
                    : await context.Set<TechnischeAnlage>().AnyAsync(anlage => anlage.Id == reference.Id, cancellationToken);
            if (!exists)
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        if (errors.Count > 0)
        {
            return (BuchungResult.Invalid(errors, []), null);
        }

        var art = data.Art!.Value;
        var stichtag = perioden.Stichtag(art, data.Belegdatum!.Value, data.Leistungsdatum, data.Zahlungsdatum);
        var ruleErrors = Rules(data, art, stichtag, kategorien);
        return ruleErrors.Count > 0 ? (BuchungResult.Invalid([], ruleErrors), null) : (null, stichtag);
    }

    private static List<BuchungRuleError> Rules(BuchungData data, BuchungArt art, BuchungStichtag stichtag, IReadOnlyDictionary<Guid, Kategorie> kategorien)
    {
        var jahr = stichtag.Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            // Without the rules of the year, rates and Kennzahlen would be guesses.
            return [new BuchungRuleError(stichtag.Field, BuchungRule.KeinRegelwerk, Jahr: jahr)];
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var errors = new List<BuchungRuleError>();
        var positionen = data.Positionen!;
        for (var index = 0; index < positionen.Count; index++)
        {
            var position = positionen[index];
            string Field(string name) => string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.{name}");

            var kategorie = kategorien[position.KategorieId!.Value];
            if (kategorie.NichtAnsetzbar)
            {
                errors.Add(new BuchungRuleError(Field("kategorieId"), BuchungRule.KategorieNichtAnsetzbar, kategorie.Name, kategorie.Hinweis));
            }
            else if (kategorie.Kind != kind)
            {
                errors.Add(new BuchungRuleError(Field("kategorieId"), BuchungRule.KategoriePasstNicht, kategorie.Name, Art: art));
            }

            var code = Checker.Clean(position.Steuerschluessel)!;
            if (!regelwerk.TryGetSteuerschluessel(code, out var key))
            {
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.SteuerschluesselUnbekannt, code, Jahr: jahr));
            }
            else if (key.Kind != kind)
            {
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.SteuerschluesselPasstNicht, key.Label, Art: art));
            }
            else if (key.RatePercent == 0m && position.Umsatzsteuer != 0m)
            {
                errors.Add(new BuchungRuleError(Field("umsatzsteuer"), BuchungRule.UmsatzsteuerOhneSatz, key.Label));
            }

            if (art == BuchungArt.Einnahme && position.PrivatanteilProzent is > 0m)
            {
                errors.Add(new BuchungRuleError(Field("privatanteilProzent"), BuchungRule.PrivatanteilNurBeiAusgabe));
            }
        }

        return errors;
    }

    /// <summary>The report that locks the day that decides, or null while its period is open (or it belongs to none yet).</summary>
    private static BuchungSperre? Sperre(BuchungStichtag stichtag, string? field, BuchungPerioden perioden) =>
        perioden.GemeldetIn(stichtag) is { } meldung ? new BuchungSperre(meldung.Bezeichnung, field, null) : null;

    /// <summary>
    /// Another Buchung of the same document: same partner and Belegnummer, neither a Storno nor
    /// cancelled. Booking it again would count it twice.
    /// </summary>
    private async Task<BuchungVerweis?> DuplicateAsync(BuchungData data, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var partnerId = data.GeschaeftspartnerId!.Value;
        var nummer = Checker.Clean(data.Belegnummer)!;
        var buchungen = context.Set<Buchung>().IgnoreAutoIncludes();
        var existing = await buchungen.AsNoTracking()
            .Where(buchung => buchung.GeschaeftspartnerId == partnerId && buchung.Belegnummer == nummer)
            .Where(buchung => buchung.StornoVonId == null && buchung.Status != BuchungStatus.Vorschlag)
            .Where(buchung => !buchungen.Any(storno => storno.StornoVonId == buchung.Id))
            .OrderBy(buchung => buchung.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return existing is null ? null : Verweis(existing, perioden);
    }

    /// <summary>
    /// The Belege a new Buchung takes along, tracked so that they are laid to it with the same save.
    /// Each must be in the open Mandant (the context sees no other), wait for the Belegprüfung and not
    /// be discarded; otherwise the whole input is refused and nothing changes.
    /// </summary>
    private async Task<(BuchungResult? Invalid, List<Beleg> Belege)> BelegeZumErfassenAsync(IReadOnlyList<Guid>? ids, CancellationToken cancellationToken)
    {
        var wanted = (ids ?? []).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return (null, []);
        }

        if (wanted.Count > BuchungEingabe.MaxBelege)
        {
            return (BuchungResult.Invalid([new FieldError(BelegIdsField, FieldErrorCode.TooMany, BuchungEingabe.MaxBelege)], []), []);
        }

        var belege = await context.Set<Beleg>().Where(beleg => wanted.Contains(beleg.Id)).ToListAsync(cancellationToken);
        BuchungRule? rule = belege.Count < wanted.Count ? BuchungRule.BelegUnbekannt
            : belege.Any(beleg => beleg.VerworfenAm is not null) ? BuchungRule.BelegVerworfen
            : belege.Any(beleg => beleg.BuchungId is not null) ? BuchungRule.BelegSchonZugeordnet
            : null;
        return rule is { } broken ? (BuchungResult.Invalid([], [new BuchungRuleError(BelegIdsField, broken)]), []) : (null, belege);
    }

    private static BuchungVerweis Verweis(Buchung buchung, BuchungPerioden perioden) =>
        new(buchung.Id, buchung.Belegnummer, perioden.Stichtag(buchung).Tag);

    /// <summary>
    /// The shape the screens read, oldest first: names of partner and Kategorien, Belege, the
    /// Storno pair (also across years) and whether a reported period locks the Buchung.
    /// </summary>
    private async Task<List<BuchungView>> ToViewsAsync(IReadOnlyList<Buchung> buchungen, BuchungPerioden perioden, CancellationToken cancellationToken)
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

        var buchungenSet = context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking();
        var stornos = (await buchungenSet.Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value)).ToListAsync(cancellationToken))
            .ToDictionary(storno => storno.StornoVonId!.Value);
        var originalIds = buchungen.Where(buchung => buchung.StornoVonId is not null).Select(buchung => buchung.StornoVonId!.Value).Distinct().ToList();
        var originale = await buchungenSet.Where(original => originalIds.Contains(original.Id)).ToDictionaryAsync(original => original.Id, cancellationToken);

        var stichtage = buchungen.ToDictionary(buchung => buchung.Id, perioden.Stichtag);
        var jahresuebernahmen = await Jahresuebernahmen.FuerBuchungenAsync(context, ids, cancellationToken);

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
                        jahresuebernahmen.GetValueOrDefault(buchung.Id));
                })
                .OrderBy(view => view.Stichtag)
                .ThenBy(view => view.Belegnummer, StringComparer.Create(CultureInfo.GetCultureInfo("de-AT"), CompareOptions.NumericOrdering | CompareOptions.IgnoreCase))
                .ThenBy(view => view.StornoVonId is null ? 0 : 1),
        ];
    }
}
