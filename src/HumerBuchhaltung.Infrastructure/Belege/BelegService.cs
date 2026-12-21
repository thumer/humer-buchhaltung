using System.Globalization;
using HumerBuchhaltung.Application.Audit;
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
/// like any other stored file. Such a file is simply kept. A file is deleted only with its Beleg, when
/// that is deleted for good (<see cref="DeleteAsync"/>): first the row, then the file.
/// </para>
/// </remarks>
internal sealed partial class BelegService(
    AppDbContext context,
    MandantScope scope,
    IDocumentStore documents,
    IVorschlagService vorschlaege,
    BelegerkennungSperre erkennungen,
    IActorProvider actors,
    IMandantAccessService zugriffe,
    TimeProvider time,
    ILogger<BelegService> logger) : IBelegService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ReferenceViolation = 547;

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

        return await StoreAsync(mandantId, upload, urheber: null, eingegangenAm: null, cancellationToken);
    }

    public async Task<BelegUploadResult> ErzeugtAblegenAsync(Stream content, string fileName, Guid buchungId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await StoreAsync(MandantId, new BelegUpload(content, fileName, Herkunft.Erzeugt, buchungId), urheber: null, eingegangenAm: null, cancellationToken);
    }

    public async Task<BelegUploadResult> AusPostfachAblegenAsync(Stream content, string? fileName, DateTimeOffset? eingegangenAm, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await StoreAsync(MandantId, new BelegUpload(content, fileName, Herkunft.Email, BuchungId: null), IBelegService.PostfachUrheber, eingegangenAm, cancellationToken);
    }

    /// <summary>
    /// Checks, writes and records a file of an allowed Herkunft (see the remarks on this class for the order).
    /// <paramref name="eingegangenAm"/> null: now.
    /// </summary>
    private async Task<BelegUploadResult> StoreAsync(Guid mandantId, BelegUpload upload, string? urheber, DateTimeOffset? eingegangenAm, CancellationToken cancellationToken)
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
            urheber,
            eingegangenAm ?? time.GetUtcNow());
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
                BelegFilter.Offen => query.Wartend(context)
                    .OrderBy(beleg => beleg.EingegangenAm).ThenBy(beleg => beleg.Id),
                BelegFilter.Zugeordnet => query.Zugeordnet(context)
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
    /// invoice whose PDF it is, the yearly transfer whose annex it is, the Lohnzettel whose PDF it is (then it is zugeordnet);
    /// and what its last recognition read.
    /// </summary>
    private async Task<List<BelegInfo>> InfosAsync(IReadOnlyList<Beleg> belege, CancellationToken cancellationToken)
    {
        var ids = belege.Select(beleg => beleg.Id).ToList();
        var lohnzettelFuer = await LohnzettelAsync(ids, cancellationToken);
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
        var erkannt = await ErkanntJeBeleg.LesenAsync(context, ids, cancellationToken);

        // For the hint of the mailbox, booked is a Beleg at a confirmed Buchung or a Lohnzettel. One lying at a Vorschlag of
        // the recognition – which reads every fetched Beleg by itself – still asks for a look at its Mandant.
        var perEmail = belege.Where(beleg => beleg is { Herkunft: Herkunft.Email, BuchungId: not null }).Select(beleg => beleg.BuchungId!.Value).Distinct().ToList();
        HashSet<Guid> vorschlaege = perEmail.Count == 0
            ? []
            : [.. await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(buchung => perEmail.Contains(buchung.Id) && buchung.Status == BuchungStatus.Vorschlag)
                .Select(buchung => buchung.Id)
                .ToListAsync(cancellationToken)];
        var gebucht = belege
            .Where(beleg => (beleg.BuchungId is { } buchungId && !vorschlaege.Contains(buchungId)) || lohnzettelFuer.ContainsKey(beleg.Id))
            .Select(beleg => beleg.Id)
            .ToHashSet();
        var postfach = await PostfachJeBeleg.LesenAsync(context, [.. belege.Where(beleg => beleg.Herkunft == Herkunft.Email).Select(beleg => beleg.Id)], gebucht, MeineMandantenAsync, cancellationToken);
        return
        [
            .. belege.Select(beleg => BelegInfo.From(beleg) with
            {
                Erkannt = erkannt.GetValueOrDefault(beleg.Id),
                Postfach = postfach.GetValueOrDefault(beleg.Id),
                Rechnung = rechnungFuer.GetValueOrDefault(beleg.Id),
                Jahresuebernahme = beleg is { Herkunft: Herkunft.Erzeugt, BuchungId: { } buchungId } ? uebernahmen.GetValueOrDefault(buchungId) : null,
                AufbewahrenBis = beleg.BuchungId is { } id && aufbewahren.TryGetValue(id, out var bis) ? bis : null,
            }).Select(info => lohnzettelFuer.TryGetValue(info.Id, out var lohnzettel) ? info with { Zustand = BelegZustand.Zugeordnet, Lohnzettel = lohnzettel } : info),
        ];
    }

    /// <summary>The Mandanten the signed-in person works in, with their names; none for a run without a person.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> MeineMandantenAsync(CancellationToken cancellationToken) =>
        actors.Current is { Kind: Domain.Audit.AuditActorKind.User, Id: { } userId }
            ? (await zugriffe.ListForUserAsync(userId, cancellationToken)).ToDictionary(mandant => mandant.Id, mandant => mandant.Name)
            : new Dictionary<Guid, string>();

    /// <summary>The Lohnzettel whose PDF is one of <paramref name="belegIds"/>, by Beleg.</summary>
    private async Task<Dictionary<Guid, Application.Veranlagung.LohnzettelVerweis>> LohnzettelAsync(IReadOnlyList<Guid> belegIds, CancellationToken cancellationToken)
    {
        if (belegIds.Count == 0)
        {
            return [];
        }

        var ids = belegIds.ToList();
        return await context.Set<Domain.Veranlagung.Lohnzettel>().AsNoTracking()
            .Where(lohnzettel => lohnzettel.BelegId != null && ids.Contains(lohnzettel.BelegId.Value))
            .ToDictionaryAsync(
                lohnzettel => lohnzettel.BelegId!.Value,
                lohnzettel => new Application.Veranlagung.LohnzettelVerweis(lohnzettel.Id, lohnzettel.Jahr, lohnzettel.BezugsauszahlendeStelle),
                cancellationToken);
    }

    /// <summary>The refusal for the PDF of a Lohnzettel: it stays there until it is taken out of the Lohnzettel.</summary>
    private async Task<BelegResult?> BeimLohnzettelAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        return await BelegZuordnung.BeimLohnzettel(context).AnyAsync(belegId => belegId == id, cancellationToken)
            ? BelegResult.Failed(BelegFailure.BeimLohnzettel)
            : null;
    }

    /// <summary>
    /// For the Buchungen among <paramref name="buchungIds"/> that a closed year locks (<see cref="GesperrtDurchAsync"/>): the
    /// last day their Belege are kept at least. One rule for every Beleg: seven years from the end of the latest year the
    /// Buchung counts in (§ 132 BAO), in the Einnahmen-Ausgaben-Rechnung or the UVA – the year whose closing festschreibt it.
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly>> AufbewahrenBisAsync(IReadOnlyList<Guid> buchungIds, CancellationToken cancellationToken)
    {
        if (buchungIds.Count == 0 || (await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken)).Count == 0)
        {
            return [];
        }

        var buchungen = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchungIds.Contains(buchung.Id) && buchung.Status != BuchungStatus.Vorschlag)
            .ToListAsync(cancellationToken);
        var perioden = await Buchhaltung.BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var aufbewahren = new Dictionary<Guid, DateOnly>();
        foreach (var buchung in buchungen)
        {
            if (await GesperrtDurchAsync(buchung, perioden, cancellationToken) && Application.Jahresabschluss.JahresabschlussRegel.Jahre(buchung, perioden) is { Count: > 0 } jahre)
            {
                aufbewahren[buchung.Id] = Domain.Jahresabschluss.AbgeschlossenesJahr.AufbewahrenBis(jahre.Max());
            }
        }

        return aufbewahren;
    }

    /// <summary>
    /// Whether a closed year locks the Buchung (S1-14): festgeschrieben, or counting in a closed year though it is festgeschrieben
    /// only with a later one – the same answer the books give for the Buchung itself.
    /// </summary>
    private async Task<bool> GesperrtDurchAsync(Buchung buchung, Application.Buchhaltung.BuchungPerioden perioden, CancellationToken cancellationToken) =>
        buchung.Status == BuchungStatus.Festgeschrieben
        || await new Buchhaltung.BuchungChecks(context).AbgeschlossenAsync(buchung, perioden, cancellationToken) is not null;

    /// <summary>The refusal for the Beleg of a Buchung a closed year locks: it stays with it and is kept (S1-14, J-04).</summary>
    private async Task<BelegResult?> FestgeschriebenAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var buchungId = await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.Id == id).Select(beleg => beleg.BuchungId).SingleOrDefaultAsync(cancellationToken);
        if (buchungId is not { } gesucht)
        {
            return null;
        }

        var buchung = await context.Set<Buchung>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == gesucht, cancellationToken);
        return buchung is not null && buchung.Status != BuchungStatus.Vorschlag
            && await GesperrtDurchAsync(buchung, await Buchhaltung.BuchungenQuery.PeriodenAsync(context, cancellationToken), cancellationToken)
            ? BelegResult.Failed(BelegFailure.Festgeschrieben)
            : null;
    }

    /// <summary>
    /// Whether the change log shows this Beleg laid to a Buchung a closed year locks now – also when the Beleg was laid off it
    /// before the year was closed. As <see cref="BelegteGemeldeteBuchungAsync"/>, by the label of the Buchung; when in doubt
    /// the Beleg is kept. This covers a Kleinunternehmer without UVA too, whose Buchungen are never reported.
    /// </summary>
    private async Task<bool> BelegteGesperrteBuchungAsync(Guid belegId, CancellationToken cancellationToken)
    {
        if ((await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken)).Count == 0
            || await BelegteLabelsAsync(belegId, cancellationToken) is not { Count: > 0 } labels)
        {
            return false;
        }

        // „RE-1 vom 14.08.2026“: the Belegnummer is what comes before the date, so that only those Buchungen are read.
        var nummern = labels.Where(label => label.Length > 15).Select(label => label[..^15]).Distinct().ToList();
        var buchungen = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag && nummern.Contains(buchung.Belegnummer))
            .ToListAsync(cancellationToken);
        var perioden = await Buchhaltung.BuchungenQuery.PeriodenAsync(context, cancellationToken);
        foreach (var buchung in buchungen.Where(buchung => labels.Contains(Buchung.LabelOf(buchung.Belegnummer, buchung.Belegdatum))))
        {
            if (await GesperrtDurchAsync(buchung, perioden, cancellationToken))
            {
                return true;
            }
        }

        return false;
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

    public async Task<BelegResult> LinkAsync(Guid id, Guid buchungId, CancellationToken cancellationToken) =>
        await BeimLohnzettelAsync(id, cancellationToken) ?? await ChangeAsync(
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
        await AnhangEinerUebernahmeAsync(id, cancellationToken) ?? await FestgeschriebenAsync(id, cancellationToken) ?? await BeimLohnzettelAsync(id, cancellationToken)
            ?? await ChangeAsync(id, beleg => Done(beleg.Unlink), cancellationToken);

    public async Task<BelegResult> DiscardAsync(Guid id, CancellationToken cancellationToken) =>
        await AnhangEinerUebernahmeAsync(id, cancellationToken) ?? await FestgeschriebenAsync(id, cancellationToken) ?? await BeimLohnzettelAsync(id, cancellationToken)
            ?? await ChangeAsync(id, beleg => Done(() => beleg.Discard(time.GetUtcNow())), cancellationToken);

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

    public async Task<BelegResult> DeleteAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;

        // A recognition stores its result for the Beleg when it ends: never both at once (one per Mandant runs at a time).
        if (!erkennungen.TryEnter(mandantId))
        {
            return BelegResult.Failed(BelegFailure.ErkennungLaeuft);
        }

        try
        {
            return await DeleteUnlockedAsync(id, mitVorschlag, cancellationToken);
        }
        finally
        {
            erkennungen.Exit(mandantId);
        }
    }

    public async Task<BelegFailure?> LoeschbarAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken)
    {
        _ = MandantId;
        return (await LoeschenPruefenAsync(id, mitVorschlag, cancellationToken)).Failure;
    }

    /// <summary>What <see cref="DeleteAsync"/> decides before it deletes: the Beleg as read, and the Vorschlag that goes with it.</summary>
    private sealed record Loeschpruefung(Beleg? Beleg, BelegFailure? Failure, VorschlagVersion? Vorschlag);

    /// <summary>
    /// The checks of <see cref="DeleteAsync"/>, in its order, without changing anything: what else points to the Beleg, its
    /// origin, its Buchung, and whether it ever proved a Buchung reported or locked by a closed year.
    /// </summary>
    private async Task<Loeschpruefung> LoeschenPruefenAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken)
    {
        var beleg = await context.Set<Beleg>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (beleg is null)
        {
            return new Loeschpruefung(null, BelegFailure.NotFound, null);
        }

        // What else points to the Beleg keeps it, each with its own reason; the database refuses the rest anyway (below).
        if (await VerwendetAsync(beleg.Id, cancellationToken) is { } verwendet)
        {
            return new Loeschpruefung(beleg, verwendet, null);
        }

        if (beleg.Herkunft == Herkunft.Erzeugt)
        {
            return new Loeschpruefung(beleg, BelegFailure.Erzeugt, null);
        }

        VorschlagVersion? vorschlag = null;
        if (beleg.BuchungId is { } buchungId)
        {
            var buchung = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(entry => entry.Id == buchungId)
                .Select(entry => new { entry.Status, entry.Herkunft, entry.Version })
                .SingleAsync(cancellationToken);
            if (buchung.Status != BuchungStatus.Vorschlag)
            {
                return new Loeschpruefung(beleg, BelegFailure.BelegtBuchung, null);
            }

            // Only the Vorschlag the recognition made of this one Beleg goes along; any other is rejected by a person first.
            var belegeDesVorschlags = await context.Set<Beleg>().CountAsync(entry => entry.BuchungId == buchungId, cancellationToken);
            if (buchung.Herkunft != Herkunft.Erkennung || belegeDesVorschlags != 1)
            {
                return new Loeschpruefung(beleg, BelegFailure.GehoertZuVorschlag, null);
            }

            if (!mitVorschlag)
            {
                return new Loeschpruefung(beleg, BelegFailure.VorschlagDerErkennung, null);
            }

            vorschlag = new VorschlagVersion(buchungId, buchung.Version);
        }

        if (await BelegteGemeldeteBuchungAsync(beleg.Id, cancellationToken))
        {
            return new Loeschpruefung(beleg, BelegFailure.BelegteGemeldeteBuchung, null);
        }

        // A Beleg that once proved a Buchung of a closed year is kept, also when it was laid off before the closing (S1-14).
        return await BelegteGesperrteBuchungAsync(beleg.Id, cancellationToken)
            ? new Loeschpruefung(beleg, BelegFailure.Festgeschrieben, null)
            : new Loeschpruefung(beleg, null, vorschlag);
    }

    private async Task<BelegResult> DeleteUnlockedAsync(Guid id, bool mitVorschlag, CancellationToken cancellationToken)
    {
        var (beleg, verweigert, vorschlag) = await LoeschenPruefenAsync(id, mitVorschlag, cancellationToken);
        if (verweigert is not null || beleg is null)
        {
            return BelegResult.Failed(verweigert ?? BelegFailure.NotFound);
        }

        // Rejecting the Vorschlag, removing the kept recognition and the row are one step; the file goes after it.
        var geloescht = await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (vorschlag is not null && await vorschlaege.RejectAsync([vorschlag], cancellationToken) is { Succeeded: false } abgelehnt)
            {
                // A Storno or Wirtschaftsgut on the Vorschlag keeps it; anything else changed it meanwhile.
                return abgelehnt.Problems.Any(problem => problem.Result.Failure == BuchungFailure.InUse)
                    ? BelegFailure.VorschlagInVerwendung
                    : BelegFailure.Conflict;
            }

            var row = await context.Set<Beleg>().SingleOrDefaultAsync(candidate => candidate.Id == beleg.Id, cancellationToken);
            if (row is null || row.Version != beleg.Version + (vorschlag is null ? 0 : 1) || row.BuchungId is not null)
            {
                // Laid to a Buchung, discarded or changed meanwhile: the person decides again with what is there now.
                return BelegFailure.Conflict;
            }

            context.RemoveRange(await context.Set<BelegErkennung>().Where(entry => entry.BelegId == beleg.Id).ToListAsync(cancellationToken));
            context.Remove(row);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ChangeTracker.Clear();
                return BelegFailure.Conflict;
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
            {
                // Something came to point to the Beleg after the checks above: name it if it is one we know.
                context.ChangeTracker.Clear();
                return await VerwendetAsync(beleg.Id, cancellationToken) ?? BelegFailure.Conflict;
            }

            await transaction.CommitAsync(cancellationToken);
            return (BelegFailure?)null;
        });
        if (geloescht is { } failure)
        {
            return BelegResult.Failed(failure);
        }

        // The row is gone; a file left behind would be one without a row (see the remarks on this class), so it goes now.
        try
        {
            await documents.DeleteAsync(beleg.DocumentId, CancellationToken.None);
        }
#pragma warning disable CA1031 // The Beleg is deleted; a file that could not be removed is only logged and stays unreachable.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogFileNotDeleted(logger, beleg.DocumentId, exception.GetType().Name);
        }

        LogDeleted(logger, beleg.Id);
        return new BelegResult(BelegInfo.From(beleg), null);
    }

    /// <summary>
    /// The refusal for a Beleg another record points to, besides its Buchung and its kept recognition (both handled by the
    /// rules of <see cref="DeleteAsync"/>): the PDF of an invoice, the PDF of a Lohnzettel, and the proof of an electricity
    /// bill in an Eigenverbrauch year. A new reference to <see cref="Beleg"/> in the model belongs here with its own refusal.
    /// </summary>
    private async Task<BelegFailure?> VerwendetAsync(Guid belegId, CancellationToken cancellationToken)
    {
        if (await context.Set<Domain.Rechnungen.Rechnung>().IgnoreAutoIncludes().AnyAsync(rechnung => rechnung.BelegId == belegId, cancellationToken))
        {
            return BelegFailure.BelegEinerRechnung;
        }

        if (await BelegZuordnung.BeimLohnzettel(context).AnyAsync(id => id == belegId, cancellationToken))
        {
            return BelegFailure.BeimLohnzettel;
        }

        return await context.Set<Domain.Eigenverbrauch.EigenverbrauchRechnungszeile>().AnyAsync(zeile => zeile.BelegId == belegId, cancellationToken)
            ? BelegFailure.BeimEigenverbrauch
            : null;
    }

    /// <summary>
    /// Whether the change log shows this Beleg laid to a Buchung that is reported or festgeschrieben now, or was once: a
    /// reported Buchung may be changed or deleted while its year is open, and the report it went into keeps its figures, so
    /// the Beleg behind them stays too. The log names a Buchung by its label („RE-2026-0219 vom 14.08.2026“); a Buchung with
    /// that label counts when it is reported now or its own log shows it reported. When in doubt, the rule stays on the side
    /// of keeping.
    /// </summary>
    private async Task<bool> BelegteGemeldeteBuchungAsync(Guid belegId, CancellationToken cancellationToken)
    {
        var labels = await BelegteLabelsAsync(belegId, cancellationToken);
        if (labels.Count == 0)
        {
            return false;
        }

        var reported = await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
            .Where(buchung => buchung.Status == BuchungStatus.Gemeldet || buchung.Status == BuchungStatus.Festgeschrieben)
            .Select(buchung => new { buchung.Belegnummer, buchung.Belegdatum })
            .ToListAsync(cancellationToken);
        if (reported.Any(buchung => labels.Contains(Buchung.LabelOf(buchung.Belegnummer, buchung.Belegdatum))))
        {
            return true;
        }

        // Once reported, then changed or deleted: its own log keeps the step to „Gemeldet“.
        var gemeldet = new[] { nameof(BuchungStatus.Gemeldet), nameof(BuchungStatus.Festgeschrieben) };
        var eintraege = await context.AuditEntries.AsNoTracking()
            .Where(entry => entry.EntityType == nameof(Buchung) && labels.Contains(entry.EntityLabel))
            .ToListAsync(cancellationToken);
        return eintraege
            .SelectMany(entry => entry.Changes)
            .Any(change => change.Field == nameof(Buchung.Status) && (gemeldet.Contains(change.After) || gemeldet.Contains(change.Before)));
    }

    /// <summary>The labels of every Buchung the change log shows this Beleg laid to („RE-2026-0219 vom 14.08.2026“).</summary>
    private async Task<HashSet<string>> BelegteLabelsAsync(Guid belegId, CancellationToken cancellationToken)
    {
        var key = belegId.ToString();
        var entries = await context.AuditEntries.AsNoTracking()
            .Where(entry => entry.EntityType == nameof(Beleg) && entry.EntityId == key)
            .ToListAsync(cancellationToken);
        return entries
            .SelectMany(entry => entry.Changes)
            .Where(change => change.Field == "Buchung")
            .SelectMany(change => new[] { change.Before, change.After })
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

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
    /// the Buchung asked for; one that is discarded, proves another Buchung or is the PDF of a Lohnzettel is left as it is.
    /// The answer names what the Beleg goes with, as a list does.
    /// </summary>
    private async Task<BelegUploadResult> ExistingAsync(Beleg existing, Buchung? buchung, CancellationToken cancellationToken)
    {
        if (buchung is not null && existing.BuchungId is null && existing.VerworfenAm is null
            && !await BelegZuordnung.BeimLohnzettel(context).AnyAsync(id => id == existing.Id, cancellationToken))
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
        return BelegUploadResult.Existing(existing) with { Beleg = (await InfosAsync([existing], cancellationToken))[0] };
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} deleted for good with its file.")]
    private static partial void LogDeleted(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Beleg deleted, but its file {DocumentId} could not be removed ({ErrorType}); it stays in the store without a row.")]
    private static partial void LogFileNotDeleted(ILogger logger, string documentId, string errorType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Upload matched the stored Beleg {BelegId}; nothing new was stored.")]
    private static partial void LogDuplicate(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stored file {DocumentId} has no Beleg: the same file was saved by a parallel upload.")]
    private static partial void LogStoredWithoutRow(ILogger logger, string documentId);
}
