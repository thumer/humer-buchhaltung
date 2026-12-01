using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Vermittlung;

/// <remarks>
/// Every query is limited to the open Mandant by the context itself; the Auftraggeber and the credit note must be found
/// within that limit. Whether a case is settled and paid is read from its invoice or credit note every time, never stored
/// twice. Nothing of a case – least of all its end customer – goes into a log line.
/// </remarks>
internal sealed class VermittlungsfallService(AppDbContext context, MandantScope scope, TimeProvider time) : IVermittlungsfallService
{
    /// <summary>The most cases one credit note settles.</summary>
    public const int MaxFaelleJeGutschrift = 50;

    /// <summary>The most credit notes offered for a choice; a handful a year is usual.</summary>
    public const int MaxGutschriften = 100;

    private const int ReferenceViolation = 547;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<IReadOnlyList<VermittlungsfallView>> ListAsync(VermittlungsfallStatus? status, Guid? auftraggeberId, bool ohneEntwurf, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var query = context.Set<Vermittlungsfall>().AsNoTracking();
        if (auftraggeberId is { } partnerId)
        {
            query = query.Where(fall => fall.AuftraggeberId == partnerId);
        }

        var faelle = await query.OrderByDescending(fall => fall.CreatedAt).ThenByDescending(fall => fall.Id).ToListAsync(cancellationToken);
        var views = await ViewsAsync(faelle, cancellationToken);
        return [.. views.Where(view => (status is not { } wanted || view.Status == wanted) && (!ohneEntwurf || view.Entwuerfe.Count == 0))];
    }

    public async Task<VermittlungsfaelleSummen> SummenAsync(CancellationToken cancellationToken)
    {
        var views = await ListAsync(null, null, ohneEntwurf: false, cancellationToken);
        VermittlungsfallSumme Summe(VermittlungsfallStatus status)
        {
            var faelle = views.Where(view => view.Status == status).ToList();
            return new VermittlungsfallSumme(faelle.Count, faelle.Sum(view => view.Provision ?? 0m));
        }

        return new VermittlungsfaelleSummen(
            Summe(VermittlungsfallStatus.Beraten),
            Summe(VermittlungsfallStatus.AuftragErteilt),
            Summe(VermittlungsfallStatus.Abgerechnet),
            Summe(VermittlungsfallStatus.Bezahlt));
    }

    public async Task<VermittlungsfallView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var fall = await context.Set<Vermittlungsfall>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return fall is null ? null : (await ViewsAsync([fall], cancellationToken))[0];
    }

    public async Task<VermittlungsfallResult<VermittlungsfallView>> CreateAsync(VermittlungsfallEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var data = eingabe.ToData();
        if (await CheckAsync(data, cancellationToken) is { Count: > 0 } errors)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Invalid(errors);
        }

        var fall = Vermittlungsfall.Create(Guid.CreateVersion7(), mandantId, data, time.GetUtcNow());
        context.Add(fall);
        await context.SaveChangesAsync(cancellationToken);
        return VermittlungsfallResult<VermittlungsfallView>.Ok((await ViewsAsync([fall], cancellationToken))[0]);
    }

    public async Task<VermittlungsfallResult<VermittlungsfallView>> UpdateAsync(Guid id, VermittlungsfallEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var fall = await context.Set<Vermittlungsfall>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (fall is null)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.NotFound);
        }

        if (eingabe.Version is not { } version)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        if (version != fall.Version)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Stale);
        }

        var data = eingabe.ToData();
        if (await CheckAsync(data, cancellationToken) is { Count: > 0 } errors)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Invalid(errors);
        }

        context.Entry(fall).Property(entity => entity.Version).OriginalValue = version;
        await GutschriftLoesenWennStorniertAsync([fall], cancellationToken);
        try
        {
            fall.Change(data);
        }
        catch (RuleViolationException exception) when (exception.Violation == RuleViolation.FallAbgerechnet)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Abgerechnet);
        }

        return await SaveAsync(fall, cancellationToken);
    }

    public async Task<VermittlungsfallResult<VermittlungsfallView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var fall = await context.Set<Vermittlungsfall>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (fall is null)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.NotFound);
        }

        if (version is { } expected && expected != fall.Version)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Stale);
        }

        await GutschriftLoesenWennStorniertAsync([fall], cancellationToken);
        if (fall.IsAbgerechnet)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Abgerechnet);
        }

        if (await context.Set<RechnungPosition>().AnyAsync(position => position.VermittlungsfallId == id, cancellationToken))
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.InUse);
        }

        var view = (await ViewsAsync([fall], cancellationToken))[0];
        fall.EnsureDeletable();
        if (version is { } original)
        {
            context.Entry(fall).Property(entity => entity.Version).OriginalValue = original;
        }

        context.Remove(fall);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            // A draft named it a moment ago.
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.InUse);
        }

        return VermittlungsfallResult<VermittlungsfallView>.Ok(view);
    }

    public VermittlungsfallResult<ProvisionErgebnis> Provision(ProvisionFrage frage)
    {
        ArgumentNullException.ThrowIfNull(frage);
        var check = new Checker()
            .Money("auftragssumme", frage.Auftragssumme, required: false)
            .Satz("provisionssatzProzent", frage.ProvisionssatzProzent)
            .Money("provisionBetrag", frage.ProvisionBetrag, required: false);
        if (frage.Auftragssumme is < 0m)
        {
            check.Add("auftragssumme", FieldErrorCode.OutOfRange);
        }

        if (frage.ProvisionBetrag is < 0m)
        {
            check.Add("provisionBetrag", FieldErrorCode.OutOfRange);
        }

        return check.Errors.Count > 0
            ? new VermittlungsfallResult<ProvisionErgebnis>(null, VermittlungsfallFailure.Invalid, check.Errors)
            : VermittlungsfallResult<ProvisionErgebnis>.Ok(Domain.Vermittlung.Provision.Ermitteln(frage.Auftragssumme, frage.ProvisionssatzProzent, frage.ProvisionBetrag));
    }

    public async Task<bool> VorhandenAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        return await context.Set<Vermittlungsfall>().AnyAsync(cancellationToken);
    }

    public async Task<GutschriftKandidaten> GutschriftenAsync(Guid auftraggeberId, CancellationToken cancellationToken)
    {
        _ = MandantId;

        // A stable order, so that the same ones come first every time; one more than the limit tells whether more exist.
        var gefunden = await Gutschriftfaehig(context.Set<Buchung>().AsNoTracking())
            .Where(buchung => buchung.GeschaeftspartnerId == auftraggeberId)
            .OrderByDescending(buchung => buchung.Belegdatum)
            .ThenByDescending(buchung => buchung.CreatedAt)
            .ThenByDescending(buchung => buchung.Id)
            .Take(MaxGutschriften + 1)
            .ToListAsync(cancellationToken);
        var buchungen = gefunden.Take(MaxGutschriften).ToList();
        var ids = buchungen.Select(buchung => buchung.Id).ToList();
        var faelle = await context.Set<Vermittlungsfall>().AsNoTracking()
            .Where(fall => fall.GutschriftBuchungId != null && ids.Contains(fall.GutschriftBuchungId.Value))
            .GroupBy(fall => fall.GutschriftBuchungId!.Value)
            .Select(gruppe => new { BuchungId = gruppe.Key, Anzahl = gruppe.Count() })
            .ToDictionaryAsync(gruppe => gruppe.BuchungId, gruppe => gruppe.Anzahl, cancellationToken);
        return new GutschriftKandidaten(
            [
                .. buchungen.Select(buchung => new GutschriftKandidat(
                    buchung.Id,
                    buchung.Belegnummer,
                    buchung.Belegdatum,
                    buchung.Zahlungsdatum,
                    buchung.Positionen.Sum(position => position.Brutto),
                    buchung.Positionen.FirstOrDefault()?.Bezeichnung,
                    faelle.GetValueOrDefault(buchung.Id))),
            ],
            gefunden.Count > MaxGutschriften);
    }

    public async Task<VermittlungsfallResult<IReadOnlyList<VermittlungsfallView>>> GutschriftZuordnenAsync(GutschriftZuordnung zuordnung, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zuordnung);
        _ = MandantId;
        var errors = new Checker().Given("buchungId", zuordnung.BuchungId);
        var ids = (zuordnung.FallIds ?? []).Distinct().ToList();
        if (ids.Count == 0)
        {
            errors.Add("fallIds", FieldErrorCode.Required);
        }
        else if (ids.Count > MaxFaelleJeGutschrift)
        {
            errors.Add("fallIds", FieldErrorCode.TooMany, MaxFaelleJeGutschrift);
        }

        if (errors.Errors.Count > 0)
        {
            return new(null, VermittlungsfallFailure.Invalid, errors.Errors);
        }

        var buchungId = zuordnung.BuchungId!.Value;
        var buchung = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == buchungId, cancellationToken);
        if (buchung is null || !await Gutschriftfaehig(context.Set<Buchung>().IgnoreAutoIncludes()).AnyAsync(candidate => candidate.Id == buchungId, cancellationToken))
        {
            return new(null, VermittlungsfallFailure.Invalid, [new FieldError("buchungId", buchung is null ? FieldErrorCode.UnknownReference : FieldErrorCode.InvalidValue)]);
        }

        var faelle = await context.Set<Vermittlungsfall>().Where(fall => ids.Contains(fall.Id)).ToListAsync(cancellationToken);
        if (faelle.Count < ids.Count)
        {
            return new(null, VermittlungsfallFailure.Invalid, [new FieldError("fallIds", FieldErrorCode.UnknownReference)]);
        }

        // The installer that pays the commission is the one whose credit note it is.
        if (faelle.Any(fall => fall.AuftraggeberId != buchung.GeschaeftspartnerId))
        {
            return new(null, VermittlungsfallFailure.Invalid, [new FieldError("fallIds", FieldErrorCode.Inconsistent)]);
        }

        await GutschriftLoesenWennStorniertAsync(faelle, cancellationToken);
        try
        {
            faelle.ForEach(fall => fall.GutschriftZuordnen(buchungId));
        }
        catch (RuleViolationException exception) when (exception.Violation is RuleViolation.FallAbgerechnet)
        {
            return VermittlungsfallResult<IReadOnlyList<VermittlungsfallView>>.Failed(VermittlungsfallFailure.Abgerechnet);
        }
        catch (RuleViolationException exception) when (exception.Violation is RuleViolation.FallOhneAuftrag)
        {
            return new(null, VermittlungsfallFailure.Invalid, [new FieldError("fallIds", FieldErrorCode.InvalidValue)]);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VermittlungsfallResult<IReadOnlyList<VermittlungsfallView>>.Failed(VermittlungsfallFailure.Stale);
        }

        return VermittlungsfallResult<IReadOnlyList<VermittlungsfallView>>.Ok(await ViewsAsync(faelle, cancellationToken));
    }

    public async Task<VermittlungsfallResult<VermittlungsfallView>> GutschriftLoesenAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var fall = await context.Set<Vermittlungsfall>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (fall is null)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.NotFound);
        }

        if (version is { } expected && expected != fall.Version)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Stale);
        }

        if (fall.GutschriftBuchungId is null)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.KeineGutschrift);
        }

        if (version is { } original)
        {
            context.Entry(fall).Property(entity => entity.Version).OriginalValue = original;
        }

        fall.GutschriftLoesen();
        return await SaveAsync(fall, cancellationToken);
    }

    private async Task<VermittlungsfallResult<VermittlungsfallView>> SaveAsync(Vermittlungsfall fall, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VermittlungsfallResult<VermittlungsfallView>.Failed(VermittlungsfallFailure.Stale);
        }

        return VermittlungsfallResult<VermittlungsfallView>.Ok((await ViewsAsync([fall], cancellationToken))[0]);
    }

    /// <summary>
    /// A credit note cancelled since it was assigned settles nothing: lets go of it on these cases (recorded in the change log
    /// with the next save), so that they can be changed and settled anew.
    /// </summary>
    private async Task GutschriftLoesenWennStorniertAsync(IReadOnlyList<Vermittlungsfall> faelle, CancellationToken cancellationToken)
    {
        var storniert = await StornierteAsync(context, faelle.Select(fall => fall.GutschriftBuchungId).OfType<Guid>(), cancellationToken);
        foreach (var fall in faelle.Where(fall => fall.GutschriftBuchungId is { } buchungId && storniert.Contains(buchungId)))
        {
            fall.GutschriftLoesen();
        }
    }

    /// <summary>Which of the Buchungen are cancelled by a Storno.</summary>
    internal static async Task<HashSet<Guid>> StornierteAsync(AppDbContext context, IEnumerable<Guid> buchungIds, CancellationToken cancellationToken)
    {
        var ids = buchungIds.Distinct().ToList();
        return ids.Count == 0
            ? []
            : [.. await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(storno => storno.StornoVonId != null && ids.Contains(storno.StornoVonId.Value))
                .Select(storno => storno.StornoVonId!.Value)
                .ToListAsync(cancellationToken)];
    }

    /// <summary>
    /// What can be the installer's credit note: a confirmed Einnahme of this Mandant that is no Storno, not cancelled and not
    /// the Buchung of an own invoice. The one rule for the choice offered and for the assignment.
    /// </summary>
    private IQueryable<Buchung> Gutschriftfaehig(IQueryable<Buchung> buchungen) =>
        buchungen.Where(buchung => buchung.Art == BuchungArt.Einnahme
            && buchung.StornoVonId == null
            && buchung.Status != BuchungStatus.Vorschlag
            && !context.Set<Buchung>().Any(storno => storno.StornoVonId == buchung.Id)
            && !context.Set<Rechnung>().Any(rechnung => rechnung.BuchungId == buchung.Id));

    /// <summary>The shape of the input and its Auftraggeber within the open Mandant.</summary>
    private async Task<List<FieldError>> CheckAsync(VermittlungsfallData data, CancellationToken cancellationToken)
    {
        var errors = Vermittlungsfall.Validate(data).ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        foreach (var reference in Vermittlungsfall.References(data))
        {
            if (await context.FindAsync(reference.EntityType, [reference.Id], cancellationToken) is not IMandantOwned owned || owned.MandantId != MandantId)
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        return errors;
    }

    private async Task<List<VermittlungsfallView>> ViewsAsync(IReadOnlyList<Vermittlungsfall> faelle, CancellationToken cancellationToken)
    {
        if (faelle.Count == 0)
        {
            return [];
        }

        var ids = faelle.Select(fall => fall.Id).ToList();
        var partnerIds = faelle.Select(fall => fall.AuftraggeberId).OfType<Guid>().Distinct().ToList();
        var partner = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(entry => partnerIds.Contains(entry.Id))
            .ToDictionaryAsync(entry => entry.Id, entry => entry.Name, cancellationToken);

        var rechnungIds = faelle.Select(fall => fall.RechnungId).OfType<Guid>().Distinct().ToList();
        var rechnungen = await context.Set<Rechnung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(rechnung => rechnungIds.Contains(rechnung.Id))
            .ToDictionaryAsync(rechnung => rechnung.Id, cancellationToken);

        // The drafts that name a case, by case.
        var entwuerfe = (await context.Set<Rechnung>().AsNoTracking()
                .Where(rechnung => rechnung.Status == RechnungStatus.Entwurf)
                .ToListAsync(cancellationToken))
            .SelectMany(rechnung => rechnung.Positionen
                .Where(position => position.VermittlungsfallId is { } fallId && ids.Contains(fallId))
                .Select(position => (FallId: position.VermittlungsfallId!.Value, Verweis: new RechnungVerweis(rechnung.Id, rechnung.Art, rechnung.Nummer, rechnung.Rechnungsdatum))))
            .ToLookup(entry => entry.FallId, entry => entry.Verweis);

        var gutschriftIds = faelle.Select(fall => fall.GutschriftBuchungId).OfType<Guid>().Distinct().ToList();
        var gutschriften = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => gutschriftIds.Contains(buchung.Id))
            .ToDictionaryAsync(buchung => buchung.Id, buchung => new GutschriftVerweis(buchung.Id, buchung.Belegnummer, buchung.Belegdatum, buchung.Zahlungsdatum), cancellationToken);
        var storniert = await StornierteAsync(context, gutschriftIds, cancellationToken);
        gutschriften = gutschriften.ToDictionary(entry => entry.Key, entry => entry.Value with { Storniert = storniert.Contains(entry.Key) });

        return
        [
            .. faelle.Select(fall =>
            {
                var rechnung = fall.RechnungId is { } rechnungId ? rechnungen.GetValueOrDefault(rechnungId) : null;
                var gutschrift = fall.GutschriftBuchungId is { } buchungId ? gutschriften.GetValueOrDefault(buchungId) : null;
                var bezahlt = rechnung?.Status == RechnungStatus.Bezahlt || gutschrift is { Storniert: false, Zahlungsdatum: not null };
                var provision = fall.Provision;
                return new VermittlungsfallView(
                    fall.Id,
                    fall.Bezeichnung,
                    fall.Endkunde,
                    fall.EndkundeOrt,
                    fall.AuftraggeberId,
                    fall.AuftraggeberId is { } partnerId ? partner.GetValueOrDefault(partnerId) : null,
                    fall.Auftragsnummer,
                    fall.Auftragsdatum,
                    fall.Auftragssumme,
                    fall.ProvisionssatzProzent,
                    provision.Berechnet,
                    provision.Betrag,
                    provision.Ueberschrieben,
                    fall.Stand,
                    fall.Status(bezahlt, gutschrift?.Storniert == true),
                    fall.Notiz,
                    rechnung is null ? null : new RechnungVerweis(rechnung.Id, rechnung.Art, rechnung.Nummer, rechnung.Rechnungsdatum),
                    [.. entwuerfe[fall.Id]],
                    gutschrift,
                    fall.Version,
                    fall.IstAbrechenbar(gutschrift?.Storniert == true));
            }),
        ];
    }
}
