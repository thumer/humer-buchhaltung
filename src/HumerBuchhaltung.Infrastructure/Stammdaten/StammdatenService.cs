using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Stammdaten;

/// <remarks>
/// Every query here is limited to the open Mandant by the context itself. New records get the
/// open Mandant's ID, and whatever an input refers to must be found within that limit, so that
/// a record can never point into another Mandant.
/// </remarks>
internal sealed class StammdatenService(AppDbContext context, MandantScope scope) : IStammdatenService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ReferenceViolation = 547;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<IReadOnlyList<Stored<TData>>> ListAsync<TEntity, TData>(CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        _ = MandantId;
        var entities = await context.Set<TEntity>().AsNoTracking().ToListAsync(cancellationToken);
        return
        [
            .. entities
                .OrderBy(entity => entity.SortKey, StringComparer.CurrentCultureIgnoreCase)
                .Select(entity => new Stored<TData>(entity.Id, entity.ToData())),
        ];
    }

    public async Task<StammdatenResult<TData>> CreateAsync<TEntity, TData>(TData data, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        if (await CheckAsync<TEntity, TData>(data, cancellationToken) is { Count: > 0 } errors)
        {
            return StammdatenResult<TData>.Invalid(errors);
        }

        // What calculates something of a closed year stays as it is for that year (S1-14).
        if (await Jahresabschluss.StammdatenSperre.PruefenAsync(context, null, default, data, cancellationToken) is { Count: > 0 } gesperrt)
        {
            return StammdatenResult<TData>.Invalid(gesperrt);
        }

        var entity = TEntity.Create(Guid.CreateVersion7(), MandantId, data);
        context.Add(entity);
        return await SaveAsync<TEntity, TData>(entity, cancellationToken);
    }

    public Task<StammdatenResult<TData>> UpdateAsync<TEntity, TData>(Guid id, TData data, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData> =>
        UpdateAsync<TEntity, TData>(id, _ => data, cancellationToken);

    public async Task<StammdatenResult<TData>> UpdateAsync<TEntity, TData>(Guid id, Func<TData, TData> change, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        ArgumentNullException.ThrowIfNull(change);
        _ = MandantId;
        var entity = await context.Set<TEntity>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (entity is null)
        {
            return StammdatenResult<TData>.Failed(StammdatenFailure.NotFound);
        }

        var data = change(entity.ToData());
        if (await CheckAsync<TEntity, TData>(data, cancellationToken) is { Count: > 0 } errors)
        {
            return StammdatenResult<TData>.Invalid(errors);
        }

        if (await Jahresabschluss.StammdatenSperre.PruefenAsync(context, id, entity.ToData(), data, cancellationToken) is { Count: > 0 } gesperrt)
        {
            return StammdatenResult<TData>.Invalid(gesperrt);
        }

        entity.Apply(data);
        return await SaveAsync<TEntity, TData>(entity, cancellationToken);
    }

    public async Task<StammdatenResult<TData>> DeleteAsync<TEntity, TData>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        _ = MandantId;
        var entity = await context.Set<TEntity>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (entity is null)
        {
            return StammdatenResult<TData>.Failed(StammdatenFailure.NotFound);
        }

        // A learned bank rule names it: say so, instead of only „still in use“.
        if (await context.Set<Domain.Bank.Bankregel>().AnyAsync(regel => regel.GeschaeftspartnerId == id || regel.KategorieId == id, cancellationToken))
        {
            return StammdatenResult<TData>.Failed(StammdatenFailure.InBankregel);
        }

        var data = entity.ToData();
        if (await Jahresabschluss.StammdatenSperre.PruefenAsync(context, id, data, default, cancellationToken) is { Count: > 0 } gesperrt)
        {
            return StammdatenResult<TData>.Invalid(gesperrt);
        }

        context.Remove(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            return StammdatenResult<TData>.Failed(StammdatenFailure.InUse);
        }

        return StammdatenResult<TData>.Ok(id, data);
    }

    public Task<MandantType> GetMandantTypeAsync(CancellationToken cancellationToken)
    {
        // The Mandanten themselves carry no query filter: the open one is named here.
        var id = MandantId;
        return context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == id).Select(mandant => mandant.Type).SingleAsync(cancellationToken);
    }

    public async Task<MandantStammdatenData> GetMandantStammdatenAsync(CancellationToken cancellationToken)
    {
        var id = MandantId;
        var stored = await context.Set<MandantStammdaten>().AsNoTracking().SingleOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        return stored?.ToData() ?? MandantStammdaten.Empty;
    }

    public async Task<StammdatenResult<MandantStammdatenData>> SaveMandantStammdatenAsync(MandantStammdatenData data, CancellationToken cancellationToken)
    {
        var id = MandantId;
        if (MandantStammdaten.Validate(data) is { Count: > 0 } errors)
        {
            return StammdatenResult<MandantStammdatenData>.Invalid(errors);
        }

        var stored = await context.Set<MandantStammdaten>().SingleOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        if (stored is null)
        {
            stored = MandantStammdaten.Create(id, id, data);
            context.Add(stored);
        }
        else
        {
            stored.Apply(data);
        }

        await context.SaveChangesAsync(cancellationToken);
        return StammdatenResult<MandantStammdatenData>.Ok(id, stored.ToData());
    }

    public async Task<RechnungseinstellungenData> GetRechnungseinstellungenAsync(CancellationToken cancellationToken)
    {
        var id = MandantId;
        var stored = await context.Set<Rechnungseinstellungen>().AsNoTracking().SingleOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        return stored?.ToData() ?? Rechnungseinstellungen.Standard;
    }

    public async Task<StammdatenResult<RechnungseinstellungenData>> SaveRechnungseinstellungenAsync(
        Func<RechnungseinstellungenData, RechnungseinstellungenData> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var id = MandantId;
        var stored = await context.Set<Rechnungseinstellungen>().SingleOrDefaultAsync(entity => entity.Id == id, cancellationToken);
        var data = change(stored?.ToData() ?? Rechnungseinstellungen.Standard);
        var errors = (await CheckAsync<Rechnungseinstellungen, RechnungseinstellungenData>(data, cancellationToken)).ToList();
        if (errors.Count == 0 && data.KategorieId is { } kategorieId
            && await context.Set<Kategorie>().AsNoTracking().Where(kategorie => kategorie.Id == kategorieId).Select(kategorie => kategorie.Kind).SingleAsync(cancellationToken) != KategorieKind.Einnahme)
        {
            // Invoices are Einnahmen.
            errors.Add(new FieldError("kategorieId", FieldErrorCode.NotInRegelwerk));
        }

        if (errors.Count > 0)
        {
            return StammdatenResult<RechnungseinstellungenData>.Invalid(errors);
        }

        if (stored is null)
        {
            stored = Rechnungseinstellungen.Create(id, id, data);
            context.Add(stored);
        }
        else
        {
            stored.Apply(data);
        }

        await context.SaveChangesAsync(cancellationToken);
        return StammdatenResult<RechnungseinstellungenData>.Ok(id, stored.ToData());
    }

    public async Task<IReadOnlyList<VerteilungData>> ListVerteilungenAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var all = await context.Set<Beteiligung>().AsNoTracking().ToListAsync(cancellationToken);
        return Beteiligung.GroupIntoVerteilungen(all);
    }

    public async Task<StammdatenResult<VerteilungData>> SaveVerteilungAsync(VerteilungData data, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var errors = Beteiligung.Validate(data).ToList();
        if (errors.Count == 0)
        {
            errors.AddRange(await MissingReferencesAsync(Beteiligung.References(data), cancellationToken));
        }

        if (errors.Count > 0)
        {
            return StammdatenResult<VerteilungData>.Invalid(errors);
        }

        var validFrom = data.ValidFrom!.Value;
        if (await Jahresabschluss.StammdatenSperre.VerteilungAsync(context, validFrom, data, cancellationToken) is { Count: > 0 } gesperrt)
        {
            return StammdatenResult<VerteilungData>.Invalid(gesperrt);
        }

        var existing = await context.Set<Beteiligung>().Where(beteiligung => beteiligung.ValidFrom == validFrom).ToListAsync(cancellationToken);
        context.RemoveRange(existing);
        foreach (var anteil in data.Anteile!)
        {
            context.Add(Beteiligung.Create(Guid.CreateVersion7(), mandantId, anteil.PersonId!.Value, validFrom, anteil.SharePercent!.Value));
        }

        await context.SaveChangesAsync(cancellationToken);
        return StammdatenResult<VerteilungData>.Ok(mandantId, data);
    }

    public async Task<StammdatenResult<VerteilungData>> DeleteVerteilungAsync(DateOnly validFrom, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var existing = await context.Set<Beteiligung>().Where(beteiligung => beteiligung.ValidFrom == validFrom).ToListAsync(cancellationToken);
        if (existing.Count == 0)
        {
            return StammdatenResult<VerteilungData>.Failed(StammdatenFailure.NotFound);
        }

        if (await Jahresabschluss.StammdatenSperre.VerteilungAsync(context, validFrom, null, cancellationToken) is { Count: > 0 } gesperrt)
        {
            return StammdatenResult<VerteilungData>.Invalid(gesperrt);
        }

        var data = new VerteilungData(validFrom, [.. existing.Select(beteiligung => new Anteil(beteiligung.PersonId, beteiligung.SharePercent))]);
        context.RemoveRange(existing);
        await context.SaveChangesAsync(cancellationToken);
        return StammdatenResult<VerteilungData>.Ok(mandantId, data);
    }

    private async Task<IReadOnlyList<FieldError>> CheckAsync<TEntity, TData>(TData data, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        var errors = TEntity.Validate(data);
        return errors.Count > 0 ? errors : await MissingReferencesAsync(TEntity.References(data), cancellationToken);
    }

    /// <summary>What an input refers to must exist in the open Mandant; anything else counts as unknown.</summary>
    private async Task<IReadOnlyList<FieldError>> MissingReferencesAsync(IReadOnlyList<Reference> references, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var errors = new List<FieldError>();
        foreach (var reference in references)
        {
            var found = await context.FindAsync(reference.EntityType, [reference.Id], cancellationToken);
            if (found is not IMandantOwned owned || owned.MandantId != mandantId)
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        return errors;
    }

    private async Task<StammdatenResult<TData>> SaveAsync<TEntity, TData>(TEntity entity, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (TEntity.UniqueField is { } field
                && exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            return StammdatenResult<TData>.Invalid([new FieldError(field, FieldErrorCode.Duplicate)]);
        }

        return StammdatenResult<TData>.Ok(entity.Id, entity.ToData());
    }
}
