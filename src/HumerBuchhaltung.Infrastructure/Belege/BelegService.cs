using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself; a Buchung to lay a Beleg to
/// is found within that limit only.
/// </para>
/// <para>
/// Storing happens in this order, so that a failure never leaves a Beleg without its file: the
/// upload is read into a temporary file and checked (nothing stored yet), the file is written to
/// the document store under a new identifier (the store shows a file only once it is complete),
/// and only then the row is saved. If saving fails, the file remains in the store without a row.
/// Users never see it, because every way to a file leads through its row; the backup copies it
/// like any other stored file. Files are never deleted, so such a file is simply kept.
/// </para>
/// </remarks>
internal sealed partial class BelegService(
    AppDbContext context,
    MandantScope scope,
    IDocumentStore documents,
    TimeProvider time,
    ILogger<BelegService> logger) : IBelegService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<BelegUploadResult> UploadAsync(BelegUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var mandantId = MandantId;
        if (upload.Herkunft is not (Herkunft.Upload or Herkunft.Foto))
        {
            return BelegUploadResult.Failed(BelegFailure.InvalidHerkunft);
        }

        return await StoreAsync(mandantId, upload, cancellationToken);
    }

    public async Task<BelegUploadResult> ErzeugtAblegenAsync(Stream content, string fileName, Guid buchungId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await StoreAsync(MandantId, new BelegUpload(content, fileName, Herkunft.Erzeugt, buchungId), cancellationToken);
    }

    /// <summary>Checks, writes and records a file of an allowed Herkunft (see the remarks on this class for the order).</summary>
    private async Task<BelegUploadResult> StoreAsync(Guid mandantId, BelegUpload upload, CancellationToken cancellationToken)
    {
        Buchung? buchung = null;
        if (upload.BuchungId is { } buchungId && (buchung = await FindBuchungAsync(buchungId, cancellationToken)) is null)
        {
            return BelegUploadResult.Failed(BelegFailure.BuchungNotFound);
        }

        await using var spool = await UploadSpool.ReadAsync(upload.Content, BelegFiles.MaxBytes, cancellationToken);
        var check = spool.IsTooLarge
            ? new UploadCheckResult(null, UploadProblem.TooLarge)
            : UploadCheck.Inspect(upload.FileName, spool.Length, spool.Header);
        if (check.Problem is { } problem)
        {
            return BelegUploadResult.Refused(problem);
        }

        var kind = check.Kind!.Value;
        if (BelegFiles.MediaType(kind) is not { } mediaType)
        {
            return BelegUploadResult.Failed(BelegFailure.NotDisplayable);
        }

        if (await context.Set<Beleg>().SingleOrDefaultAsync(beleg => beleg.Sha256 == spool.Sha256, cancellationToken) is { } existing)
        {
            return await ExistingAsync(existing, buchung, cancellationToken);
        }

        var id = Guid.CreateVersion7();
        var documentId = $"beleg-{id:N}{BelegFiles.Extension(kind)}";
        await documents.WriteAsync(documentId, spool.OpenContent(), cancellationToken);

        var created = Beleg.Create(
            id,
            mandantId,
            documentId,
            BelegFiles.CleanFileName(upload.FileName, Beleg.FileNameMaxLength),
            mediaType,
            spool.Length,
            spool.Sha256,
            upload.Herkunft,
            urheber: null,
            time.GetUtcNow());
        if (buchung is not null)
        {
            created.LinkTo(buchung);
        }

        context.Add(created);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // The same file arrived twice at the same moment and the other upload was saved first.
            // The file written here stays in the store without a row (see the remarks on this class).
            LogStoredWithoutRow(logger, documentId);
            context.ChangeTracker.Clear();
            var winner = await context.Set<Beleg>().SingleOrDefaultAsync(beleg => beleg.Sha256 == spool.Sha256, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return await ExistingAsync(winner, buchung, cancellationToken);
        }

        LogStored(logger, created.Id, created.Size);
        return BelegUploadResult.Stored(created);
    }

    public async Task<IReadOnlyList<BelegInfo>> ListAsync(BelegFilter filter, Guid? buchungId, int take, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var query = context.Set<Beleg>().AsNoTracking();
        if (buchungId is { } id)
        {
            query = query.Where(beleg => beleg.BuchungId == id).OrderBy(beleg => beleg.EingegangenAm).ThenBy(beleg => beleg.Id);
        }
        else
        {
            query = filter switch
            {
                BelegFilter.Offen => query.Where(beleg => beleg.BuchungId == null && beleg.VerworfenAm == null)
                    .OrderBy(beleg => beleg.EingegangenAm).ThenBy(beleg => beleg.Id),
                BelegFilter.Zugeordnet => query.Where(beleg => beleg.BuchungId != null)
                    .OrderByDescending(beleg => beleg.EingegangenAm).ThenByDescending(beleg => beleg.Id),
                BelegFilter.Verworfen => query.Where(beleg => beleg.VerworfenAm != null)
                    .OrderByDescending(beleg => beleg.EingegangenAm).ThenByDescending(beleg => beleg.Id),
                _ => query.OrderByDescending(beleg => beleg.EingegangenAm).ThenByDescending(beleg => beleg.Id),
            };
        }

        var belege = await query.Take(Math.Clamp(take, 1, IBelegService.MaxListSize)).ToListAsync(cancellationToken);
        return await InfosAsync(belege, cancellationToken);
    }

    public async Task<BelegInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var beleg = await context.Set<Beleg>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        return beleg is null ? null : (await InfosAsync([beleg], cancellationToken))[0];
    }

    /// <summary>
    /// The Belege as the screens read them, each naming what it goes with by the same rules that refuse laying it off: the
    /// invoice whose PDF it is, the yearly transfer whose annex it is.
    /// </summary>
    private async Task<List<BelegInfo>> InfosAsync(IReadOnlyList<Beleg> belege, CancellationToken cancellationToken)
    {
        var ids = belege.Select(beleg => beleg.Id).ToList();
        var rechnungen = ids.Count == 0
            ? []
            : await context.Set<Domain.Rechnungen.Rechnung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(rechnung => rechnung.BelegId != null && ids.Contains(rechnung.BelegId.Value))
                .Select(rechnung => new { BelegId = rechnung.BelegId!.Value, rechnung.Id, rechnung.Nummer, rechnung.Art })
                .ToListAsync(cancellationToken);
        var rechnungFuer = rechnungen.ToDictionary(entry => entry.BelegId, entry => new BuchungRechnung(entry.Id, entry.Nummer, entry.Art == Domain.Rechnungen.RechnungArt.Stornorechnung));
        var erzeugt = belege.Where(beleg => beleg is { Herkunft: Herkunft.Erzeugt, BuchungId: not null }).Select(beleg => beleg.BuchungId!.Value).ToList();
        var uebernahmen = await Buchhaltung.Jahresuebernahmen.FuerBuchungenAsync(context, erzeugt, cancellationToken);
        var aufbewahren = await AufbewahrenBisAsync([.. belege.Select(beleg => beleg.BuchungId).OfType<Guid>().Distinct()], cancellationToken);
        return
        [
            .. belege.Select(beleg => BelegInfo.From(beleg) with
            {
                Rechnung = rechnungFuer.GetValueOrDefault(beleg.Id),
                Jahresuebernahme = beleg is { Herkunft: Herkunft.Erzeugt, BuchungId: { } buchungId } ? uebernahmen.GetValueOrDefault(buchungId) : null,
                AufbewahrenBis = beleg.BuchungId is { } id && aufbewahren.TryGetValue(id, out var bis) ? bis : null,
            }),
        ];
    }

    /// <summary>
    /// For the festgeschriebene Buchungen among <paramref name="buchungIds"/>: the last day their Belege are kept at least,
    /// seven years from the end of the latest year any of their dates lies in (§ 132 BAO; on the safe side, whichever year
    /// the Einnahmen-Ausgaben-Rechnung or the UVA counted them in).
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly>> AufbewahrenBisAsync(IReadOnlyList<Guid> buchungIds, CancellationToken cancellationToken)
    {
        if (buchungIds.Count == 0)
        {
            return [];
        }

        var fest = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchungIds.Contains(buchung.Id) && buchung.Status == BuchungStatus.Festgeschrieben)
            .Select(buchung => new { buchung.Id, buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum, buchung.EaJahr })
            .ToListAsync(cancellationToken);
        return fest.ToDictionary(
            buchung => buchung.Id,
            buchung => Domain.Jahresabschluss.AbgeschlossenesJahr.AufbewahrenBis(new[] { buchung.Belegdatum.Year, buchung.Leistungsdatum?.Year ?? 0, buchung.Zahlungsdatum?.Year ?? 0, buchung.EaJahr ?? 0 }.Max()));
    }

    /// <summary>The refusal for the Beleg of a festgeschriebene Buchung: it stays with it and is kept (S1-14, J-04).</summary>
    private async Task<BelegResult?> FestgeschriebenAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchungId = await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.Id == id).Select(beleg => beleg.BuchungId).SingleOrDefaultAsync(cancellationToken);
        return buchungId is { } buchung
            && await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking().AnyAsync(candidate => candidate.Id == buchung && candidate.Status == BuchungStatus.Festgeschrieben, cancellationToken)
            ? BelegResult.Failed(BelegFailure.Festgeschrieben)
            : null;
    }

    public async Task<BelegFile?> OpenFileAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var beleg = await context.Set<Beleg>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (beleg is null)
        {
            return null;
        }

        // A row always has its file (see the remarks on this class); a missing one is a fault of the storage.
        var content = await documents.OpenReadAsync(beleg.DocumentId, cancellationToken)
            ?? throw new InvalidOperationException($"The stored file of Beleg {beleg.Id} is missing.");
        return new BelegFile(BelegInfo.From(beleg), content);
    }

    public Task<BelegResult> LinkAsync(Guid id, Guid buchungId, CancellationToken cancellationToken) =>
        ChangeAsync(
            id,
            async beleg =>
            {
                var buchung = await FindBuchungAsync(buchungId, cancellationToken);
                if (buchung is null)
                {
                    return BelegFailure.BuchungNotFound;
                }

                // The entity refuses this too, with the same reason as a discard of a linked Beleg; here it is told apart.
                if (beleg.BuchungId is { } current && current != buchungId)
                {
                    return BelegFailure.LinkedToOther;
                }

                beleg.LinkTo(buchung);
                return null;
            },
            cancellationToken);

    public async Task<BelegResult> UnlinkAsync(Guid id, CancellationToken cancellationToken) =>
        await AnhangEinerUebernahmeAsync(id, cancellationToken) ?? await FestgeschriebenAsync(id, cancellationToken) ?? await ChangeAsync(id, beleg => Done(beleg.Unlink), cancellationToken);

    public async Task<BelegResult> DiscardAsync(Guid id, CancellationToken cancellationToken) =>
        await AnhangEinerUebernahmeAsync(id, cancellationToken) ?? await FestgeschriebenAsync(id, cancellationToken) ?? await ChangeAsync(id, beleg => Done(() => beleg.Discard(time.GetUtcNow())), cancellationToken);

    /// <summary>
    /// The refusal for the annex a yearly transfer wrote for its Buchung while the transfer stands: it proves the Buchung and
    /// goes only with the transfer. Taking the transfer back lets go of it first, so its own unlink passes here.
    /// </summary>
    private async Task<BelegResult?> AnhangEinerUebernahmeAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;

        // The PDF of an issued invoice, written by the application or taken over, goes nowhere: the invoice stays.
        if (await context.Set<Domain.Rechnungen.Rechnung>().IgnoreAutoIncludes().AnyAsync(rechnung => rechnung.BelegId == id, cancellationToken))
        {
            return BelegResult.Failed(BelegFailure.BelegEinerRechnung);
        }

        var beleg = await context.Set<Beleg>().AsNoTracking()
            .Where(candidate => candidate.Id == id)
            .Select(candidate => new { candidate.Herkunft, candidate.BuchungId })
            .SingleOrDefaultAsync(cancellationToken);
        return beleg is { Herkunft: Herkunft.Erzeugt, BuchungId: { } buchungId }
            && await Buchhaltung.Jahresuebernahmen.FuerBuchungAsync(context, buchungId, cancellationToken) is { } herkunft
            ? new BelegResult(null, BelegFailure.AnhangEinerUebernahme, herkunft)
            : null;
    }

    public Task<BelegResult> RestoreAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(id, beleg => Done(beleg.Restore), cancellationToken);

    public async Task<IReadOnlyList<DuplicateHint>> FindDuplicateHintsAsync(DuplicateHintQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = MandantId;
        return (await DuplicateHints.FindAsync(context, [query], cancellationToken))[0];
    }

    private static Task<BelegFailure?> Done(Action change)
    {
        change();
        return Task.FromResult<BelegFailure?>(null);
    }

    /// <summary>Loads the Beleg, lets the entity decide on the change and saves it. A rule the entity enforces becomes a failure.</summary>
    private async Task<BelegResult> ChangeAsync(Guid id, Func<Beleg, Task<BelegFailure?>> change, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var beleg = await context.Set<Beleg>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (beleg is null)
        {
            return BelegResult.Failed(BelegFailure.NotFound);
        }

        try
        {
            if (await change(beleg) is { } failure)
            {
                return BelegResult.Failed(failure);
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        catch (RuleViolationException exception)
        {
            return BelegResult.Failed(Failure(exception.Violation));
        }
        catch (DbUpdateConcurrencyException)
        {
            return BelegResult.Failed(BelegFailure.Conflict);
        }

        return BelegResult.Ok(beleg);
    }

    /// <summary>
    /// The answer to the same file uploaded again. A Beleg that waits for the Belegprüfung is laid to
    /// the Buchung asked for; one that is discarded or proves another Buchung is left as it is.
    /// </summary>
    private async Task<BelegUploadResult> ExistingAsync(Beleg existing, Buchung? buchung, CancellationToken cancellationToken)
    {
        if (buchung is not null && existing.BuchungId is null && existing.VerworfenAm is null)
        {
            existing.LinkTo(buchung);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Changed by someone else meanwhile: answer with the Beleg as it is now.
                context.ChangeTracker.Clear();
                existing = await context.Set<Beleg>().AsNoTracking().SingleAsync(beleg => beleg.Id == existing.Id, cancellationToken);
            }
        }

        LogDuplicate(logger, existing.Id);
        return BelegUploadResult.Existing(existing);
    }

    private Task<Buchung?> FindBuchungAsync(Guid id, CancellationToken cancellationToken) =>
        context.Set<Buchung>().AsNoTracking().IgnoreAutoIncludes().SingleOrDefaultAsync(buchung => buchung.Id == id, cancellationToken);

    private static BelegFailure Failure(RuleViolation violation) => violation switch
    {
        RuleViolation.BelegDiscarded => BelegFailure.Discarded,
        RuleViolation.BelegNotDiscarded => BelegFailure.NotDiscarded,
        RuleViolation.BelegLinked => BelegFailure.Linked,
        RuleViolation.OtherMandant => BelegFailure.BuchungNotFound,
        _ => throw new InvalidOperationException($"A Beleg does not refuse with {violation}."),
    };

    // Log lines carry identifiers and sizes, never the name or content of a file.
    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} stored ({Size} bytes).")]
    private static partial void LogStored(ILogger logger, Guid belegId, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "Upload matched the stored Beleg {BelegId}; nothing new was stored.")]
    private static partial void LogDuplicate(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stored file {DocumentId} has no Beleg: the same file was saved by a parallel upload.")]
    private static partial void LogStoredWithoutRow(ILogger logger, string documentId);
}
