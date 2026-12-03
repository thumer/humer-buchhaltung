using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself, so a Beleg to lay to a Lohnzettel is found within that
/// limit only; the database refuses one of another Mandant as well (the reference is the pair MandantId, BelegId).
/// </para>
/// <para>
/// A Beleg is laid to a Lohnzettel only while it waits in the Belegprüfung (<see cref="BelegZuordnung.Wartend"/>): not one
/// that proves a Buchung, is discarded or is the PDF of another Lohnzettel. From then on it counts as zugeordnet, and the
/// Belege refuse laying it to a Buchung, discarding and deleting it. A unique index keeps two Lohnzettel from naming the same
/// Beleg when both are saved at the same moment.
/// </para>
/// </remarks>
internal sealed class LohnzettelService(AppDbContext context, MandantScope scope, TimeProvider time) : ILohnzettelService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<LohnzettelJahr?> GetJahrAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        var lohnzettel = await context.Set<Lohnzettel>().AsNoTracking()
            .Where(entry => entry.Jahr == jahr)
            .OrderBy(entry => entry.Von)
            .ThenBy(entry => entry.Bis)
            .ThenBy(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);
        var jahre = await context.Set<Lohnzettel>().AsNoTracking()
            .Select(entry => entry.Jahr)
            .Distinct()
            .OrderByDescending(entry => entry)
            .ToListAsync(cancellationToken);
        return new LohnzettelJahr(jahr, await ViewsAsync(lohnzettel, cancellationToken), jahre);
    }

    public async Task<LohnzettelView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var lohnzettel = await context.Set<Lohnzettel>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        return lohnzettel is null ? null : (await ViewsAsync([lohnzettel], cancellationToken))[0];
    }

    public async Task<LohnzettelResult<LohnzettelView>> CreateAsync(LohnzettelEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var data = eingabe.ToData();
        var errors = await CheckAsync(data, null, cancellationToken);
        if (errors.Count > 0)
        {
            return LohnzettelResult<LohnzettelView>.Invalid(errors);
        }

        var lohnzettel = Lohnzettel.Create(Guid.CreateVersion7(), mandantId, data, time.GetUtcNow());
        context.Add(lohnzettel);
        return await SaveAsync(lohnzettel, cancellationToken);
    }

    public async Task<LohnzettelResult<LohnzettelView>> UpdateAsync(Guid id, LohnzettelEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        _ = MandantId;
        var lohnzettel = await context.Set<Lohnzettel>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (lohnzettel is null)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.NotFound);
        }

        if (eingabe.Version is not { } version)
        {
            return LohnzettelResult<LohnzettelView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        if (version != lohnzettel.Version)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.Stale);
        }

        var data = eingabe.ToData();
        var errors = await CheckAsync(data, lohnzettel.BelegId, cancellationToken);
        if (errors.Count > 0)
        {
            return LohnzettelResult<LohnzettelView>.Invalid(errors);
        }

        context.Entry(lohnzettel).Property(entity => entity.Version).OriginalValue = version;
        lohnzettel.Change(data);
        return await SaveAsync(lohnzettel, cancellationToken);
    }

    public async Task<LohnzettelResult<LohnzettelView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var lohnzettel = await context.Set<Lohnzettel>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (lohnzettel is null)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.NotFound);
        }

        if (version is { } expected && expected != lohnzettel.Version)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.Stale);
        }

        var view = (await ViewsAsync([lohnzettel], cancellationToken))[0];
        if (version is { } original)
        {
            context.Entry(lohnzettel).Property(entity => entity.Version).OriginalValue = original;
        }

        context.Remove(lohnzettel);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.Stale);
        }

        return LohnzettelResult<LohnzettelView>.Ok(view);
    }

    /// <summary>
    /// The errors of the input: those of the Lohnzettel itself, and a Beleg that is not in the open Mandant
    /// (<see cref="FieldErrorCode.UnknownReference"/>) or does not wait in the Belegprüfung
    /// (<see cref="FieldErrorCode.Inconsistent"/>). <paramref name="eigenerBeleg"/>, the Beleg the Lohnzettel has already,
    /// may stay.
    /// </summary>
    private async Task<List<FieldError>> CheckAsync(LohnzettelData data, Guid? eigenerBeleg, CancellationToken cancellationToken)
    {
        var errors = Lohnzettel.Validate(data).ToList();
        if (data.BelegId is { } belegId && belegId != eigenerBeleg)
        {
            if (!await context.Set<Beleg>().AnyAsync(beleg => beleg.Id == belegId, cancellationToken))
            {
                errors.Add(new FieldError("belegId", FieldErrorCode.UnknownReference));
            }
            else if (!await context.Set<Beleg>().Wartend(context).AnyAsync(beleg => beleg.Id == belegId, cancellationToken))
            {
                errors.Add(new FieldError("belegId", FieldErrorCode.Inconsistent));
            }
        }

        return errors;
    }

    /// <summary>Saves a new or changed Lohnzettel; a stale version or a Beleg another Lohnzettel took meanwhile is refused.</summary>
    private async Task<LohnzettelResult<LohnzettelView>> SaveAsync(Lohnzettel lohnzettel, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LohnzettelResult<LohnzettelView>.Failed(LohnzettelFailure.Stale);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            context.ChangeTracker.Clear();
            return LohnzettelResult<LohnzettelView>.Invalid([new FieldError("belegId", FieldErrorCode.Inconsistent)]);
        }

        return LohnzettelResult<LohnzettelView>.Ok((await ViewsAsync([lohnzettel], cancellationToken))[0]);
    }

    private async Task<List<LohnzettelView>> ViewsAsync(IReadOnlyList<Lohnzettel> lohnzettel, CancellationToken cancellationToken)
    {
        var belegIds = lohnzettel.Select(entry => entry.BelegId).OfType<Guid>().Distinct().ToList();
        var dateinamen = belegIds.Count == 0
            ? []
            : await context.Set<Beleg>().AsNoTracking()
                .Where(beleg => belegIds.Contains(beleg.Id))
                .ToDictionaryAsync(beleg => beleg.Id, beleg => beleg.FileName, cancellationToken);
        return
        [
            .. lohnzettel.Select(entry => new LohnzettelView(
                entry.Id,
                entry.Jahr,
                entry.BezugsauszahlendeStelle,
                entry.Art,
                entry.Von,
                entry.Bis,
                entry.Bruttobezuege,
                entry.SteuerfreieBezuege,
                entry.SonstigeBezuege,
                entry.SvBeitraegeSonstigeBezuege,
                entry.SvBeitraegeLaufendeBezuege,
                entry.UebrigeAbzuege,
                entry.SteuerpflichtigeBezuege,
                entry.AnrechenbareLohnsteuer,
                entry.Pendlerpauschale,
                entry.Pendlereuro,
                entry.HomeofficeTage,
                entry.HomeofficePauschaleArbeitgeber,
                entry.BelegId,
                entry.BelegId is { } belegId ? dateinamen.GetValueOrDefault(belegId) : null,
                entry.Notiz,
                entry.Version)),
        ];
    }
}
