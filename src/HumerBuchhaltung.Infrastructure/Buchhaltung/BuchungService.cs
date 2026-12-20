using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Jahresabschluss;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <remarks>
/// Every query here is limited to the open Mandant by the context itself; whatever an input
/// refers to must be found within that limit. The Buchung itself guards its invariants (amounts
/// add up, status steps, nothing changes once festgeschrieben); this service adds what needs data or
/// the rule set: references, Kategorien and Steuerschlüssel that fit, closed years (the one lock), duplicates.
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
    /// Enters a Buchung. It counts in the period its dates say, also a reported one: there it shows as a difference to the
    /// report until a Berichtigung contains it. <paramref name="nachtragIn"/> (the older way of entering it from the UVA page)
    /// only checks that it lies in exactly that period.
    /// </summary>
    /// <param name="eigenesDokument">
    /// For a document the application writes now (an invoice): its date may not lie in a closed year either, even while the
    /// Buchung counts nowhere yet.
    /// </param>
    private async Task<BuchungResult> RecordAsync(BuchungEingabe eingabe, Voranmeldungszeitraum? nachtragIn, CancellationToken cancellationToken, bool eigenesDokument = false)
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

        // Nothing counts newly in a closed year, a Nachtrag of its reported periods included (S1-14).
        int[] eigenesJahr = eigenesDokument ? [data.Belegdatum!.Value.Year] : [];
        if (await _checks.AbgeschlossenAsync(stichtag!, perioden, null, data.Zahlungsdatum, eigenesDokument ? "belegdatum" : stichtag!.Field, cancellationToken, eigenesJahr) is { } jahrSperre)
        {
            return BuchungResult.Locked(jahrSperre);
        }

        if (nachtragIn is not null && (stichtag!.Vorlaeufig || !nachtragIn.Contains(stichtag.Tag)))
        {
            // Entered for a period from the UVA page, it goes into that period, or nowhere: anything else is booked the usual way.
            return BuchungResult.Invalid([], [new BuchungRuleError(stichtag.Vorlaeufig ? "zahlungsdatum" : stichtag.Field, BuchungRule.NachtragNichtImZeitraum, nachtragIn.Label)]);
        }

        // The same business case booked already (docs/DOPPELTE.md): entered with its Beleg, or for a bank line, it may complete
        // a Buchung that has the other half.
        if (!eingabe.TrotzdemSpeichern
            && await _checks.DoppelteAsync(Geschaeftsfaelle.Seite(data, belege.Count > 0, herkunft == Herkunft.Bank), perioden, cancellationToken, nurGleicheNummer: eigenesDokument) is { Count: > 0 } doppelte)
        {
            return BuchungResult.Duplicate(doppelte);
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

        if (await Rechnungsbuchungen.FuerBuchungAsync(context, id, cancellationToken) is { } rechnung)
        {
            return BuchungResult.AusRechnung(rechnung);
        }

        // A Storno pair stays a pair: neither the Storno nor its original is changed.
        if (buchung.IsStorno
            || !buchung.IsConfirmedAndOpen
            || await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(storno => storno.StornoVonId == id, cancellationToken))
        {
            return BuchungResult.Failed(BuchungFailure.NotPossible);
        }

        if (version != buchung.Version)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (await AendernAsync(buchung, eingabe.ToData(), perioden, cancellationToken) is { } refused)
        {
            return refused;
        }

        context.Entry(buchung).Property(entity => entity.Version).OriginalValue = version;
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

    /// <summary>
    /// Changes the tracked <paramref name="buchung"/> to <paramref name="data"/> after every check of the books that depends on
    /// the content (a closed year before and after – the one lock –, the rule set), without saving; null when it is changed,
    /// otherwise the refusal and nothing changed. A reported period before or after locks nothing: the report keeps its
    /// figures, the UVA shows the difference. The caller has checked what the Buchung itself is (not
    /// locked, no Storno, no Vorschlag, not from a transfer or an invoice) and its version. Merging two Buchungen uses it for
    /// the payment taken over (<see cref="DoppelteService"/>).
    /// </summary>
    internal async Task<BuchungResult?> AendernAsync(Buchung buchung, BuchungData data, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(data);

        // Nothing of a closed year changes (S1-14): neither what counts in it now …
        if (await _checks.AbgeschlossenAsync(buchung, perioden, cancellationToken) is { } bisher)
        {
            return BuchungResult.Locked(bisher);
        }

        var (invalid, stichtag) = await _checks.CheckAsync(data, perioden, [], cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        // … nor does anything newly count in it. The assignment to the neighbouring year stays as far as the change allows.
        var wiederkehrend = await _checks.AlleWiederkehrendAsync(data.Positionen!.Select(position => position.KategorieId!.Value), cancellationToken);
        var eaJahrDanach = buchung.VerliertEaJahr(data, wiederkehrend) ? null : buchung.EaJahr;
        if (await _checks.AbgeschlossenAsync(stichtag!, perioden, eaJahrDanach, data.Zahlungsdatum, stichtag!.Field, cancellationToken) is { } danach)
        {
            return BuchungResult.Locked(danach);
        }

        // An Ausgabe caught up under the earlier rules keeps counting where it counts while it stays in its own period.
        var nachgeholtAb = BuchungChecks.NachgeholtBleibt(buchung, data, perioden.Stichtag(buchung), stichtag!, perioden);
        var jahreswechselErlaubt = wiederkehrend;

        // The change would let go of the assignment to another year, and that year is closed: its Einnahmen-Ausgaben-Rechnung
        // is final, so the Buchung may not silently leave it.
        if (buchung.EaJahr is { } eaJahr
            && buchung.VerliertEaJahr(data, jahreswechselErlaubt)
            && (await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken)).Contains(eaJahr))
        {
            return BuchungResult.Invalid([], [new BuchungRuleError("zahlungsdatum", BuchungRule.JahrAbgeschlossen, Jahr: eaJahr)]);
        }

        buchung.Change(data, BuchungChecks.Confirm(actors, time), nachgeholtAb, jahreswechselErlaubt);
        return null;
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

        // The Buchung of an invoice is cancelled by a Stornorechnung, so that books and invoices never disagree.
        if (await Rechnungsbuchungen.FuerBuchungAsync(context, id, cancellationToken) is { } rechnung)
        {
            return BuchungResult.AusRechnung(rechnung);
        }

        // While its year is open a Buchung is changed or deleted, not cancelled (docs/AENDERN-STATT-STORNO.md); the Buchung of a
        // yearly transfer is taken back where it came from. A Storno is the correction only for a Buchung its closed year
        // keeps; it is dated in an open year.
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (!original.IsLocked && await _checks.AbgeschlossenAsync(original, perioden, cancellationToken) is null)
        {
            return await Jahresuebernahmen.FuerBuchungAsync(context, id, cancellationToken) is { } herkunft
                ? BuchungResult.AusJahresuebernahme(herkunft)
                : BuchungResult.Failed(BuchungFailure.Aenderbar);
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

        // The Storno counts in its own period (§ 16 UStG) and mirrors its original: its keys mean what they meant in the
        // original's year, also when the Storno's year no longer has them. Its year only has to have a rule set whose form
        // takes the Kennzahlen of those keys.
        // With the original's keys: the stored Storno carries them, and an innergemeinschaftlicher Erwerb counts by its
        // Belegdatum, not by the payment – the lock is checked for the period the Storno is stored in.
        var stichtag = perioden.Stichtag(original.Art, datum, datum, zahlungsdatum, original.Positionen.Select(position => position.Steuerschluessel))
            with
        { OhneUva = perioden.Stichtag(original).OhneUva };
        var field = eingabe.Zahlungsdatum is not null && stichtag.Field == "zahlungsdatum" ? "zahlungsdatum" : "datum";
        var ruleErrors = new List<BuchungRuleError>();
        var jahr = stichtag.Tag.Year;
        var originalJahr = perioden.Stichtag(original).Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            ruleErrors.Add(new BuchungRuleError(field, BuchungRule.KeinRegelwerk, Jahr: jahr));
        }
        else
        {
            var regelwerk = Regelwerke.ForJahr(jahr);
            var originalRegelwerk = Regelwerke.Exists(originalJahr) ? Regelwerke.ForJahr(originalJahr) : null;
            ruleErrors.AddRange(original.Positionen
                .Where(position => originalRegelwerk is null
                    || !originalRegelwerk.TryGetSteuerschluessel(position.Steuerschluessel, out var key)
                    || !regelwerk.KannStornoAbbilden(key))
                .Select(position => position.Steuerschluessel)
                .Distinct(StringComparer.Ordinal)
                .Select(code => new BuchungRuleError(field, BuchungRule.SteuerschluesselUnbekannt, code, Jahr: jahr)));
        }

        if (ruleErrors.Count > 0)
        {
            return BuchungResult.Invalid([], ruleErrors);
        }

        // The Storno is dated in an open year; the original may well lie in a closed one (S1-14).
        if (await _checks.AbgeschlossenAsync(stichtag, perioden, null, zahlungsdatum, field, cancellationToken, datum.Year) is { } jahrSperre)
        {
            return BuchungResult.Locked(jahrSperre);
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

        // An issued invoice stays, and with it its Buchung.
        if (await Rechnungsbuchungen.FuerBuchungAsync(context, id, cancellationToken) is { } rechnung)
        {
            return BuchungResult.AusRechnung(rechnung);
        }

        // A reported Buchung goes too while its year is open: its report keeps its own figures and the UVA shows the
        // difference. Never from a closed year (S1-14), the one lock.
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        if (await _checks.AbgeschlossenAsync(buchung, perioden, cancellationToken) is { } jahrSperre)
        {
            return BuchungResult.Locked(jahrSperre);
        }

        // A Storno pair stays as it is, and an Anlage keeps the Buchung it was acquired or disposed of with.
        var referenced =
            await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(storno => storno.StornoVonId == id, cancellationToken)
            || await context.Set<Wirtschaftsgut>().AnyAsync(gut => gut.BuchungId == id || gut.AbgangBuchungId == id, cancellationToken);
        if (referenced)
        {
            return BuchungResult.Failed(BuchungFailure.InUse);
        }

        var view = (await BuchungViews.ToViewsAsync(context, [buchung], perioden, cancellationToken))[0];
        buchung.EnsureDeletable();

        // Its Belege wait for a Buchung again (they stay, with their files); its bank lines are ungeklärt again by themselves,
        // because the Buchung they were assigned to is gone (BankStaende).
        foreach (var beleg in await context.Set<Beleg>().Where(beleg => beleg.BuchungId == id).ToListAsync(cancellationToken))
        {
            beleg.Unlink();
        }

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

    public async Task<BuchungResult> ZuordnenEaJahrAsync(Guid id, EaJahrEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var buchung = await context.Set<Buchung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (buchung is null)
        {
            return BuchungResult.Failed(BuchungFailure.NotFound);
        }

        if (eingabe.Version is not { } version)
        {
            return BuchungResult.Invalid([new FieldError("version", FieldErrorCode.Required)], []);
        }

        if (buchung.Status == BuchungStatus.Festgeschrieben)
        {
            return BuchungResult.Locked(new BuchungSperre(null, null, buchung.Status));
        }

        if (buchung.Status == BuchungStatus.Vorschlag || buchung.IsStorno)
        {
            return BuchungResult.Failed(BuchungFailure.NotPossible);
        }

        if (version != buchung.Version)
        {
            return BuchungResult.Failed(BuchungFailure.Stale);
        }

        if (eingabe.Jahr is { } jahr)
        {
            if (!Regelwerke.Exists(jahr))
            {
                return BuchungResult.Invalid([], [new BuchungRuleError("jahr", BuchungRule.KeinRegelwerk, Jahr: jahr)]);
            }

            if (Periodenzuordnung.JahreswechselJahr(buchung.Zahlungsdatum, buchung.Leistungsdatum) != jahr
                || !await _checks.AlleWiederkehrendAsync(buchung.Positionen.Select(position => position.KategorieId), cancellationToken))
            {
                return BuchungResult.Invalid([], [new BuchungRuleError("jahr", BuchungRule.JahreswechselNichtMoeglich, Jahr: jahr)]);
            }
        }

        // Neither into nor out of a year that is closed (a Buchung of it festgeschrieben, as for the Anlagen): its
        // Einnahmen-Ausgaben-Rechnung is final. The year of payment, the year assigned so far and the new one all count.
        var abgeschlossen = await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken);
        var betroffen = new[] { buchung.Zahlungsdatum?.Year, buchung.EaJahr, eingabe.Jahr }.OfType<int>().Where(abgeschlossen.Contains).Distinct().Order().ToList();
        if (betroffen.Count > 0 && buchung.EaJahr != eingabe.Jahr)
        {
            return BuchungResult.Invalid([], [new BuchungRuleError("jahr", BuchungRule.JahrAbgeschlossen, Jahr: betroffen[0])]);
        }

        if (buchung.EaJahr != eingabe.Jahr)
        {
            context.Entry(buchung).Property(entity => entity.Version).OriginalValue = version;
            buchung.ZuordnenEaJahr(eingabe.Jahr);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return BuchungResult.Failed(BuchungFailure.Stale);
            }
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        return BuchungResult.Ok((await BuchungViews.ToViewsAsync(context, [buchung], perioden, cancellationToken))[0]);
    }

    public async Task<JahreswechselOffen?> JahreswechselOffenAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        // A coarse filter in the database – paid within 15 days of either turn of the year, with a Leistungsdatum, nobody
        // assigned it yet –, the exact one is the Buchung's own Zaehlauskunft, so that list and Buchung never disagree.
        var kurz = Periodenzuordnung.KurzeZeitTage;
        var vorherVon = new DateOnly(jahr - 1, 12, 31).AddDays(1 - kurz);
        var vorherBis = new DateOnly(jahr, 1, kurz);
        var nachherVon = new DateOnly(jahr, 12, 31).AddDays(1 - kurz);
        var nachherBis = new DateOnly(jahr + 1, 1, kurz);
        var kandidaten = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag
                && buchung.StornoVonId == null
                && buchung.EaJahr == null
                && buchung.Leistungsdatum != null
                && ((buchung.Zahlungsdatum >= vorherVon && buchung.Zahlungsdatum <= vorherBis) || (buchung.Zahlungsdatum >= nachherVon && buchung.Zahlungsdatum <= nachherBis)))
            .ToListAsync(cancellationToken);
        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var views = await BuchungViews.ToViewsAsync(context, kandidaten, perioden, cancellationToken);
        return new JahreswechselOffen(
            jahr,
            [
                .. views
                    .Where(view => view.Zaehlt?.Jahreswechsel is { Entscheidung: JahreswechselEntscheidung.Offen } fall && (fall.Zahlungsjahr == jahr || fall.Zieljahr == jahr))
                    .OrderBy(view => view.Zahlungsdatum)
                    .ThenBy(view => view.Belegnummer, StringComparer.CurrentCultureIgnoreCase),
            ]);
    }

    public async Task<BuchungEinordnung> EinordnenAsync(EinordnungFrage frage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frage);
        _ = MandantId;
        if (frage.Art is not { } art || !Enum.IsDefined(art) || frage.Belegdatum is not { } belegdatum)
        {
            return BuchungEinordnung.Leer;
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var bisher = frage.ExceptBuchungId is { } exceptId
            ? await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == exceptId, cancellationToken)
            : null;

        var positionen = (frage.Positionen ?? []).OfType<EinordnungPosition>().Take(Buchung.MaxPositionen).ToList();
        var daten = positionen.Select(position => new BuchungPositionData(null, position.KategorieId, Checker.Clean(position.Steuerschluessel), position.Netto, position.Umsatzsteuer, null, position.PrivatanteilProzent)).ToList();
        var schluessel = daten.Select(position => position.Steuerschluessel).ToList();
        var stichtag = perioden.Stichtag(art, belegdatum, frage.Leistungsdatum, frage.Zahlungsdatum, schluessel);
        if (schluessel.Count > 0 && schluessel.All(code => code is not null))
        {
            stichtag = stichtag with { OhneUva = BuchungPerioden.BeruehrtKeineKennzahl(schluessel!, stichtag.Tag.Year) };
        }

        // An Ausgabe caught up under the earlier rules keeps it only while it stays in its own period (BuchungChecks.NachgeholtBleibt).
        var bisherNachgeholtAb = bisher?.VorsteuerNachgeholtAb is { } ab
            && perioden.ZeitraumOf(perioden.Stichtag(bisher.Art, bisher.Belegdatum, bisher.Leistungsdatum, bisher.Zahlungsdatum).Tag) is { } alt
            && !stichtag.Vorlaeufig
            && alt == perioden.ZeitraumOf(stichtag.Tag)
                ? ab
                : (DateOnly?)null;
        var einordnung = perioden.Einordnen(stichtag, daten, bisherNachgeholtAb);
        var kategorien = await _checks.KategorienLesenAsync(cancellationToken);
        var kategorieIds = positionen.Select(position => position.KategorieId).ToList();

        var alleWiederkehrend = kategorieIds.Count > 0
            && kategorieIds.All(kategorieId => kategorieId is { } known && kategorien.TryGetValue(known, out var kategorie) && kategorie.RegelmaessigWiederkehrend);
        EinordnungJahreswechsel? jahreswechsel = null;
        if (frage.Zahlungsdatum is { } zahlung
            && Periodenzuordnung.JahreswechselJahr(zahlung, frage.Leistungsdatum) is { } ziel
            && alleWiederkehrend)
        {
            jahreswechsel = new EinordnungJahreswechsel(zahlung.Year, ziel, bisher?.EaJahr == ziel);
        }

        var zaehlt = await ZaehltWieGetipptAsync(frage, art, belegdatum, einordnung.NachholenIn is { } nachgeholt ? stichtag with { NachgeholtAb = nachgeholt.Von } : stichtag, schluessel, bisher, alleWiederkehrend, perioden, cancellationToken);

        // Purchases above the limit for geringwertige Wirtschaftsgüter, in the year they count in by their payment.
        // Without Vorsteuerabzug (the one rule of the Fachkern) the limit is compared with the gross amount (§ 6 Z 11 EStG, EStR 2000 Rz 740).
        var ohneVorsteuerabzug = perioden.OhneVorsteuerabzug(belegdatum, frage.Leistungsdatum, frage.Zahlungsdatum);
        var gwg = new List<EinordnungGwg>();
        var eaJahr = (frage.Zahlungsdatum ?? belegdatum).Year;
        if (art == BuchungArt.Ausgabe && Regelwerke.Exists(eaJahr))
        {
            var regelwerk = Regelwerke.ForJahr(eaJahr);
            for (var index = 0; index < positionen.Count; index++)
            {
                if (positionen[index] is { KategorieId: { } kategorieId, Netto: { } netto }
                    && kategorien.TryGetValue(kategorieId, out var kategorie)
                    && !kategorie.NichtAnsetzbar
                    && regelwerk.GeringwertigeWirtschaftsgueter.WirktWieAnlagenkauf(EinnahmenAusgabenKategorie.From(kategorie).ZeileFor(eaJahr), ohneVorsteuerabzug ? netto + (positionen[index].Umsatzsteuer ?? 0m) : netto))
                {
                    gwg.Add(new EinordnungGwg(index, kategorie.Name, regelwerk.GeringwertigeWirtschaftsgueter.Grenze));
                }
            }
        }

        // A supplier from another EU state usually invoices without Umsatzsteuer to the UID: an innergemeinschaftlicher Erwerb.
        string? erwerbAus = null;
        if (art == BuchungArt.Ausgabe && frage.GeschaeftspartnerId is { } partnerId && !BuchungPerioden.IstErwerb(schluessel, belegdatum))
        {
            var land = await context.Set<Geschaeftspartner>().AsNoTracking().Where(partner => partner.Id == partnerId).Select(partner => partner.Country).SingleOrDefaultAsync(cancellationToken);
            erwerbAus = EuMitgliedstaaten.IstAndererMitgliedstaat(land) ? land : null;
        }

        var erwerbGemischt = Regelwerke.Exists(stichtag.Tag.Year) && BuchungChecks.ErwerbGemischt(schluessel, Regelwerke.ForJahr(stichtag.Tag.Year)) is not null;
        return new BuchungEinordnung(
            einordnung.Gemeldet is { } meldung ? new EinordnungGemeldet(meldung.Bezeichnung, meldung.GemeldetAm) : null,
            einordnung.NachholenIn?.Label,
            false,
            jahreswechsel,
            gwg,
            erwerbAus,
            erwerbGemischt,
            ohneVorsteuerabzug,
            zaehlt);
    }

    /// <summary>
    /// Where a Buchung being typed would count (<see cref="BuchungPerioden.Zaehlt"/>), with the circumstances of the Buchung being
    /// changed: its assignment to the neighbouring year stays only while every Kategorie is regelmäßig wiederkehrend and the
    /// dates allow it (as saving keeps it, <see cref="Buchung.VerliertEaJahr"/>), and a decision „bewusst so“ about it holds.
    /// </summary>
    private async Task<Zaehlauskunft> ZaehltWieGetipptAsync(
        EinordnungFrage frage,
        BuchungArt art,
        DateOnly belegdatum,
        BuchungStichtag stichtag,
        IReadOnlyList<string?> schluessel,
        Buchung? bisher,
        bool alleWiederkehrend,
        BuchungPerioden perioden,
        CancellationToken cancellationToken)
    {
        var betrieb = perioden.HatSteuerprofil || await BuchungViews.BetriebOhneSteuerprofilAsync(context, MandantId, cancellationToken);
        var amJahreswechsel = bisher is not null && Periodenzuordnung.JahreswechselJahr(frage.Zahlungsdatum, frage.Leistungsdatum) is not null;
        var bewusst = false;
        if (amJahreswechsel)
        {
            var key = Domain.Pruefung.JahreswechselRegel.SchluesselFuer(bisher!.Id);
            bewusst = await context.Set<Domain.Pruefung.Pruefentscheidung>().AnyAsync(entscheidung => entscheidung.Schluessel == key, cancellationToken);
        }

        var abgeschlossen = await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken);
        return perioden.Zaehlt(
            art,
            belegdatum,
            frage.Leistungsdatum,
            frage.Zahlungsdatum,
            stichtag,
            schluessel,
            new ZaehlUmstaende(
                betrieb,
                alleWiederkehrend ? bisher?.EaJahr : null,
                bisher?.IsStorno ?? false,
                alleWiederkehrend,
                bewusst,
                bisher?.Status == BuchungStatus.Festgeschrieben ? _ => false : jahr => !abgeschlossen.Contains(jahr) && Regelwerke.Exists(jahr)));
    }

    // --- For the owner of a Buchung: the invoices ------------------------------------------------------------------------
    // The Buchung of an issued invoice is refused by the steps above (Rechnungsbuchungen). The invoices record its payment
    // and cancel it through the two steps below, with every rule of the periods; nothing else reaches them.

    /// <summary>
    /// Records or takes back the payment of the Buchung of an invoice (or of its Stornorechnung: the refund), as the invoice
    /// confirmed it, with the rules of the year of its new Stichtag.
    /// <list type="bullet">
    /// <item>A payment day in a reported period is recorded like any other (the money came then): under Istbesteuerung the UVA
    /// page shows the difference to the report until a Berichtigung contains it. A reported Buchung stays reported.</item>
    /// <item>Under Sollbesteuerung the payment feeds no figure of the UVA; a reported Buchung then keeps its confirmation, so it
    /// does not count as changed since its report (<see cref="Buchung.ZahlungSetzen"/>).</item>
    /// <item>Nothing of a closed year changes, and an assignment to another year of the Einnahmen-Ausgaben-Rechnung is not let
    /// go into or out of a closed year.</item>
    /// </list>
    /// </summary>
    internal async Task<BuchungResult> ZahlungFuerRechnungAsync(Guid id, DateOnly? zahlungsdatum, Zahlungsweg zahlungsweg, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchung = await context.Set<Buchung>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (buchung is null)
        {
            return BuchungResult.Failed(BuchungFailure.NotFound);
        }

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var soll = perioden.VersteuerungsartFor(buchung.Belegdatum, buchung.Leistungsdatum) == Versteuerungsart.Sollbesteuerung;
        var gemeldetOhneKennzahl = buchung.Status == BuchungStatus.Gemeldet && soll;
        if (buchung.IsLocked)
        {
            return BuchungResult.Locked(new BuchungSperre(null, null, buchung.Status));
        }

        if (!buchung.IsConfirmedAndOpen)
        {
            return BuchungResult.Failed(BuchungFailure.NotPossible);
        }

        var data = buchung.ToData() with { Zahlungsdatum = zahlungsdatum, Zahlungsweg = zahlungsweg };
        if (buchung.IsStorno)
        {
            // A Storno mirrors its original's keys (see StornoAsync); its own year needs only a rule set.
            var stichtag = perioden.Stichtag(buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, zahlungsdatum);
            if (!Regelwerke.Exists(stichtag.Tag.Year))
            {
                return BuchungResult.Invalid([], [new BuchungRuleError("zahlungsdatum", BuchungRule.KeinRegelwerk, Jahr: stichtag.Tag.Year)]);
            }
        }
        else
        {
            var (invalid, _) = await _checks.CheckAsync(data, perioden, [], cancellationToken);
            if (invalid is not null)
            {
                return invalid;
            }
        }

        var jahreswechselErlaubt = await _checks.AlleWiederkehrendAsync(buchung.Positionen.Select(position => position.KategorieId), cancellationToken);

        // A payment moves the Buchung in the Einnahmen-Ausgaben-Rechnung, and under Istbesteuerung in the UVA: neither out of
        // a closed year nor into one (S1-14). Under Sollbesteuerung the period stays where the service lies, so a December
        // invoice reported in a closed year is still paid in the open one.
        if (await JahrDerZahlungAbgeschlossenAsync(buchung, data, jahreswechselErlaubt, perioden, cancellationToken) is { } jahrSperre)
        {
            return BuchungResult.Locked(jahrSperre);
        }

        if (buchung.EaJahr is { } eaJahr
            && buchung.VerliertEaJahr(data, jahreswechselErlaubt)
            && (await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken)).Contains(eaJahr))
        {
            return BuchungResult.Invalid([], [new BuchungRuleError("zahlungsdatum", BuchungRule.JahrAbgeschlossen, Jahr: eaJahr)]);
        }

        buchung.ZahlungSetzen(zahlungsdatum, zahlungsweg, BuchungChecks.Confirm(actors, time), jahreswechselErlaubt, gemeldetOhneKennzahl);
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

    /// <summary>
    /// Books the Einnahme of an issued or taken-over invoice into the period its dates say, a reported one included (a service
    /// under Sollbesteuerung whose quarter was reported before the invoice was written, a taken-over invoice paid in a reported
    /// period): there it shows as a difference to the report until a Berichtigung contains it.
    /// </summary>
    internal Task<BuchungResult> CreateFuerRechnungAsync(BuchungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        return RecordAsync(eingabe, nachtragIn: null, cancellationToken, eigenesDokument: true);
    }

    /// <summary>
    /// Cancels the Buchung of an invoice for its Stornorechnung: the books' Storno, dated as the Stornorechnung, with its
    /// number as Belegnummer, unpaid (a refund is confirmed on the Stornorechnung later). The same rules as
    /// <see cref="StornoAsync"/> otherwise: its own open period, the original's keys.
    /// </summary>
    internal async Task<BuchungResult> StornoFuerRechnungAsync(Guid id, DateOnly datum, string belegnummer, string? begruendung, CancellationToken cancellationToken)
    {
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

        var perioden = await BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var stichtag = perioden.Stichtag(original.Art, datum, datum, null) with { OhneUva = perioden.Stichtag(original).OhneUva };
        var jahr = stichtag.Tag.Year;
        var originalJahr = perioden.Stichtag(original).Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            return BuchungResult.Invalid([], [new BuchungRuleError("datum", BuchungRule.KeinRegelwerk, Jahr: jahr)]);
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var originalRegelwerk = Regelwerke.Exists(originalJahr) ? Regelwerke.ForJahr(originalJahr) : null;
        var unbekannt = original.Positionen
            .Where(position => originalRegelwerk is null
                || !originalRegelwerk.TryGetSteuerschluessel(position.Steuerschluessel, out var key)
                || !regelwerk.KannStornoAbbilden(key))
            .Select(position => position.Steuerschluessel)
            .Distinct(StringComparer.Ordinal)
            .Select(code => new BuchungRuleError("datum", BuchungRule.SteuerschluesselUnbekannt, code, Jahr: jahr))
            .ToList();
        if (unbekannt.Count > 0)
        {
            return BuchungResult.Invalid([], unbekannt);
        }

        // The Stornorechnung is written now and dated in an open year; the invoice it cancels may lie in a closed one.
        if (await _checks.AbgeschlossenAsync(stichtag, perioden, null, null, "datum", cancellationToken, datum.Year) is { } jahrSperre)
        {
            return BuchungResult.Locked(jahrSperre);
        }

        var storno = Buchung.Storno(Guid.CreateVersion7(), original, datum, zahlungsdatum: null, begruendung, BuchungChecks.Confirm(actors, time), belegnummer);
        context.Add(storno);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return BuchungResult.Failed(BuchungFailure.AlreadyCancelled);
        }

        return BuchungResult.Ok((await BuchungViews.ToViewsAsync(context, [storno], perioden, cancellationToken))[0]);
    }

    /// <summary>
    /// The lock of a closed year for recording or taking back the payment of <paramref name="buchung"/> (S1-14): its year in the
    /// Einnahmen-Ausgaben-Rechnung before or after, or – where the payment moves it – its UVA year before or after is closed.
    /// </summary>
    private async Task<BuchungSperre?> JahrDerZahlungAbgeschlossenAsync(Buchung buchung, BuchungData data, bool jahreswechselErlaubt, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        var abgeschlossen = await BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken);
        if (abgeschlossen.Count == 0)
        {
            return null;
        }

        var vorher = perioden.Stichtag(buchung);
        var nachher = perioden.Stichtag(buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, data.Zahlungsdatum, buchung.Positionen.Select(position => position.Steuerschluessel))
            with
        { OhneUva = vorher.OhneUva, NachgeholtAb = buchung.VorsteuerNachgeholtAb };
        var uvaVorher = JahresabschlussRegel.UvaJahr(vorher, perioden);
        var uvaNachher = JahresabschlussRegel.UvaJahr(nachher, perioden);
        int?[] jahre =
        [
            AbgeschlossenesJahr.EaJahrVon(buchung.EaJahr, buchung.Zahlungsdatum),
            AbgeschlossenesJahr.EaJahrVon(buchung.VerliertEaJahr(data, jahreswechselErlaubt) ? null : buchung.EaJahr, data.Zahlungsdatum),
            .. uvaVorher != uvaNachher ? new[] { uvaVorher, uvaNachher } : [],
        ];
        return JahresabschlussRegel.ErstesAbgeschlossenes(jahre.OfType<int>(), abgeschlossen) is { } jahr
            ? new BuchungSperre(null, "zahlungsdatum", null, jahr)
            : null;
    }
}
