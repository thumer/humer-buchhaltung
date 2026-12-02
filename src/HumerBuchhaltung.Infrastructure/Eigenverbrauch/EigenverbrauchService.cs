using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Eigenverbrauch;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself. The calculation is never stored
/// while the year is open: <see cref="EigenverbrauchRechner"/> makes it from the sources and invoice lines
/// every time. Once taken over, the screen shows the calculation kept in the snapshot.
/// </para>
/// <para>
/// A year is stored with its first change, starting with last year's settings (else the standard). Every
/// change names the version of the year it is based on; the version is the concurrency token of the year,
/// and every change of a source or invoice line raises it.
/// </para>
/// <para>
/// The transfer runs in one database transaction: the Einnahme through <see cref="IBuchungService"/> with
/// all the rules of the books, the PDF annex through <see cref="IBelegService"/> as the Beleg of that
/// Buchung, then the result and the snapshot. If anything fails, nothing of it stays – except the file of
/// the annex in the document store, which is never deleted and without its row is seen by nobody (as with
/// every upload, see <c>BelegService</c>). Taking back removes the result first, then lays the annex off
/// the Buchung and discards it (it stays with its file among the discarded Belege), and lets the books
/// decide whether the Buchung may still go.
/// </para>
/// </remarks>
internal sealed class EigenverbrauchService(
    AppDbContext context,
    MandantScope scope,
    IBuchungService buchungen,
    IBelegService belege,
    IActorProvider actors,
    TimeProvider time) : IEigenverbrauchService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>The time zone of the family; the annex prints when it was taken over in it.</summary>
    private static readonly TimeZoneInfo Wien = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<EigenverbrauchResult?> GetAsync(int jahr, Guid? standortId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return null;
        }

        if (!Regelwerke.Exists(jahr))
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.KeinRegelwerk, jahr);
        }

        var standorte = await StandorteAsync(cancellationToken);
        if (standorte.Count == 0)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.KeinStandort, jahr);
        }

        var id = standortId ?? standorte[0].Id;
        return standorte.Any(standort => standort.Id == id)
            ? EigenverbrauchResult.Ok(await ViewAsync(jahr, id, standorte, cancellationToken))
            : EigenverbrauchResult.Failed(EigenverbrauchFailure.NotFound, jahr);
    }

    public Task<EigenverbrauchResult> ChangeEinstellungenAsync(int jahr, Guid standortId, EigenverbrauchEinstellungenEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        return ChangeAsync(jahr, standortId, eingabe.Version, record =>
        {
            var data = eingabe.ToData();
            var errors = EigenverbrauchJahr.Validate(data).ToList();
            if (data.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig
                && Checker.Clean(data.Steuerschluessel) is { } code
                && SteuerschluesselCode.IsWellFormed(code)
                && !SteuerpflichtigeSchluessel(jahr).Any(key => key.Code == code))
            {
                errors.Add(new FieldError("steuerschluessel", FieldErrorCode.NotInRegelwerk));
            }

            if (errors.Count == 0)
            {
                record.Change(data);
            }

            return Task.FromResult<IReadOnlyList<FieldError>>(errors);
        },
        cancellationToken);
    }

    public Task<EigenverbrauchResult> AddQuelleAsync(int jahr, Guid standortId, EigenverbrauchQuelleEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        return ChangeAsync(jahr, standortId, eingabe.Version, record =>
        {
            var errors = EigenverbrauchQuelle.Validate(eingabe.ToData(), jahr);
            if (errors.Count == 0)
            {
                context.Add(record.AddQuelle(Guid.CreateVersion7(), eingabe.ToData()));
            }

            return Task.FromResult(errors);
        },
        cancellationToken);
    }

    public Task<EigenverbrauchResult> ChangeQuelleAsync(int jahr, Guid standortId, Guid quelleId, EigenverbrauchQuelleEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        return ChangeAsync(jahr, standortId, eingabe.Version, record =>
        {
            var errors = EigenverbrauchQuelle.Validate(eingabe.ToData(), jahr);
            if (errors.Count == 0)
            {
                record.ChangeQuelle(quelleId, eingabe.ToData());
            }

            return Task.FromResult(errors);
        },
        cancellationToken);
    }

    public Task<EigenverbrauchResult> RemoveQuelleAsync(int jahr, Guid standortId, Guid quelleId, int? version, CancellationToken cancellationToken) =>
        ChangeAsync(jahr, standortId, version, record =>
        {
            var quelle = record.Quellen.FirstOrDefault(candidate => candidate.Id == quelleId);
            record.RemoveQuelle(quelleId);
            context.Remove(quelle!);
            return Task.FromResult<IReadOnlyList<FieldError>>([]);
        },
        cancellationToken);

    public Task<EigenverbrauchResult> WaehleQuelleAsync(int jahr, Guid standortId, Guid quelleId, int? version, CancellationToken cancellationToken) =>
        ChangeAsync(jahr, standortId, version, record =>
        {
            record.WaehleQuelle(quelleId);
            return Task.FromResult<IReadOnlyList<FieldError>>([]);
        },
        cancellationToken);

    public Task<EigenverbrauchResult> AddRechnungAsync(int jahr, Guid standortId, EigenverbrauchRechnungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        return ChangeAsync(jahr, standortId, eingabe.Version, async record =>
        {
            var errors = await CheckRechnungAsync(eingabe.ToData(), jahr, cancellationToken);
            if (errors.Count == 0)
            {
                context.Add(record.AddRechnungszeile(Guid.CreateVersion7(), eingabe.ToData()));
            }

            return errors;
        },
        cancellationToken);
    }

    public Task<EigenverbrauchResult> ChangeRechnungAsync(int jahr, Guid standortId, Guid zeileId, EigenverbrauchRechnungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        return ChangeAsync(jahr, standortId, eingabe.Version, async record =>
        {
            var errors = await CheckRechnungAsync(eingabe.ToData(), jahr, cancellationToken);
            if (errors.Count == 0)
            {
                record.ChangeRechnungszeile(zeileId, eingabe.ToData());
            }

            return errors;
        },
        cancellationToken);
    }

    public Task<EigenverbrauchResult> RemoveRechnungAsync(int jahr, Guid standortId, Guid zeileId, int? version, CancellationToken cancellationToken) =>
        ChangeAsync(jahr, standortId, version, record =>
        {
            var zeile = record.Rechnungszeilen.FirstOrDefault(candidate => candidate.Id == zeileId);
            record.RemoveRechnungszeile(zeileId);
            context.Remove(zeile!);
            return Task.FromResult<IReadOnlyList<FieldError>>([]);
        },
        cancellationToken);

    public async Task<EigenverbrauchResult> UebernehmenAsync(int jahr, Guid standortId, EigenverbrauchUebernahmeEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        if (await CheckJahrUndStandortAsync(jahr, standortId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var kategorien = await KategorienAsync(jahr, cancellationToken);
        if (kategorien.Count == 0)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.KeineKategorie, jahr);
        }

        var errors = new List<FieldError>();
        var kategorieId = eingabe.KategorieId ?? (kategorien.Count == 1 ? kategorien[0].Id : null);
        if (kategorieId is null)
        {
            errors.Add(new FieldError("kategorieId", FieldErrorCode.Required));
        }
        else if (kategorien.All(kategorie => kategorie.Id != kategorieId))
        {
            errors.Add(new FieldError("kategorieId", FieldErrorCode.NotInRegelwerk));
        }

        if (eingabe.GeschaeftspartnerId is not { } partnerId)
        {
            errors.Add(new FieldError("geschaeftspartnerId", FieldErrorCode.Required));
        }
        else if (!await context.Set<Geschaeftspartner>().AnyAsync(partner => partner.Id == partnerId, cancellationToken))
        {
            errors.Add(new FieldError("geschaeftspartnerId", FieldErrorCode.UnknownReference));
        }

        if (eingabe.Version is null)
        {
            errors.Add(new FieldError("version", FieldErrorCode.Required));
        }

        if (errors.Count > 0)
        {
            return EigenverbrauchResult.Invalid(errors, jahr);
        }

        var confirmation = Confirm();
        var kategorie = kategorien.First(candidate => candidate.Id == kategorieId);
        var outcome = await context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
            TransferAsync(jahr, standortId, eingabe.GeschaeftspartnerId!.Value, kategorie, eingabe.Version!.Value, confirmation, cancellationToken));
        context.ChangeTracker.Clear();
        return outcome ?? EigenverbrauchResult.Ok(await ViewAsync(jahr, standortId, null, cancellationToken));
    }

    public async Task<EigenverbrauchResult> UebernahmeZuruecknehmenAsync(int jahr, Guid standortId, CancellationToken cancellationToken)
    {
        if (await CheckJahrUndStandortAsync(jahr, standortId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var outcome = await context.Database.CreateExecutionStrategy().ExecuteAsync(() => UndoAsync(jahr, standortId, cancellationToken));
        context.ChangeTracker.Clear();
        return outcome ?? EigenverbrauchResult.Ok(await ViewAsync(jahr, standortId, null, cancellationToken));
    }

    /// <summary>Buchung, annex and transfer in one transaction; returns the refusal, or null when all are stored.</summary>
    private async Task<EigenverbrauchResult?> TransferAsync(
        int jahr,
        Guid standortId,
        Guid partnerId,
        EigenverbrauchAuswahl kategorie,
        int version,
        Confirmation confirmation,
        CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var record = await FindAsync(jahr, standortId, tracking: true, cancellationToken);
        var partnerNamen = await PartnerNamenAsync(cancellationToken);
        if (record is null)
        {
            var leer = EigenverbrauchRechner.Berechnen(await GrundlagenAsync(null, await StartwerteAsync(jahr, standortId, cancellationToken), jahr, standortId, partnerNamen, cancellationToken));
            return EigenverbrauchResult.Unvollstaendig(leer.Fehlt, jahr);
        }

        if (record.IsUebernommen)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Uebernommen, jahr);
        }

        if (record.Version != version)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
        }

        var berechnung = EigenverbrauchRechner.Berechnen(await GrundlagenAsync(record, record.ToData(), jahr, standortId, partnerNamen, cancellationToken));
        if (berechnung.Ergebnis is not { } ergebnis || berechnung.Fehlt.Count > 0)
        {
            return EigenverbrauchResult.Unvollstaendig(berechnung.Fehlt, jahr);
        }

        var steuerschluessel = Steuerschluessel(record);
        if (!Regelwerke.ForJahr(jahr).TryGetSteuerschluessel(steuerschluessel, out var key))
        {
            return EigenverbrauchResult.Invalid([new FieldError("steuerschluessel", FieldErrorCode.NotInRegelwerk)], jahr);
        }

        var standort = await context.Set<Standort>().AsNoTracking().SingleAsync(candidate => candidate.Id == standortId, cancellationToken);
        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking()
            .Where(anlage => anlage.StandortId == standortId && anlage.Kind == AnlageKind.Photovoltaik)
            .Select(anlage => anlage.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        var belegnummer = await Buchhaltung.Jahresuebernahmen.BelegnummerAsync(context, await BelegnummerGrundformAsync(jahr, standort, cancellationToken), cancellationToken);
        var eingabe = BuchungFor(record, ergebnis, belegnummer, partnerId, kategorie.Id, steuerschluessel, standort.Name, anlagen.Count == 1 ? anlagen[0] : null);

        // Without Umsatzsteuer the Buchung touches no Kennzahl and goes into its year whether the last period is reported
        // or not. With Umsatzsteuer into a reported period it goes there as a Nachtrag: the UVA page shows the difference,
        // and the Berichtigung reports it.
        var perioden = await Buchhaltung.BuchungenQuery.PeriodenAsync(context, cancellationToken);
        var stichtag = perioden.Stichtag(BuchungArt.Einnahme, eingabe.Belegdatum!.Value, eingabe.Leistungsdatum, eingabe.Zahlungsdatum);
        var gemeldet = key.UvaZuordnungen.Count > 0 && perioden.GemeldetIn(stichtag) is not null ? perioden.ZeitraumOf(stichtag.Tag) : null;
        var buchung = gemeldet is null
            ? await buchungen.CreateAsync(eingabe, cancellationToken)
            : await buchungen.CreateNachtragAsync(eingabe, gemeldet, cancellationToken);
        if (buchung.Value is not { } view)
        {
            await transaction.RollbackAsync(cancellationToken);
            return EigenverbrauchResult.Refused(buchung, jahr);
        }

        var anhang = EigenverbrauchAnhangInhalt.Erstellen(
            new EigenverbrauchAnhangDaten(
                await context.Mandanten.AsNoTracking().Where(mandant => mandant.Id == record.MandantId).Select(mandant => mandant.Name).SingleAsync(cancellationToken),
                standort.Name,
                record.ToData(),
                berechnung,
                view.Belegnummer,
                view.Belegdatum,
                kategorie.Name,
                view.PartnerName,
                key.Label,
                confirmation.At,
                await NameAsync(confirmation.UserId, cancellationToken) ?? "unbekannt"),
            Wien);
        // The Buchung's identifier in the PDF's properties: a transfer made anew never repeats an earlier file byte for byte.
        var pdf = EigenverbrauchAnhangPdf.Render(anhang, confirmation.At, Wien, string.Create(CultureInfo.InvariantCulture, $"Buchung {view.Id:D}"));
        await using var content = new MemoryStream(pdf, writable: false);
        var upload = await belege.ErzeugtAblegenAsync(content, EigenverbrauchAnhangInhalt.Dateiname(jahr), view.Id, cancellationToken);
        if (upload.Beleg is not { } beleg || beleg.BuchungId != view.Id)
        {
            await transaction.RollbackAsync(cancellationToken);
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Anhang, jahr);
        }

        var documentId = await context.Set<Beleg>().AsNoTracking().Where(candidate => candidate.Id == beleg.Id).Select(candidate => candidate.DocumentId).SingleAsync(cancellationToken);
        record.Uebernehmen(berechnung, view.Id, confirmation, standort.Name, id => partnerNamen.GetValueOrDefault(id));
        record.AnhangAblegen(documentId);
        context.Entry(record).Property(entity => entity.Version).OriginalValue = version;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Result, annex and Buchung go in one transaction; returns the refusal, or null when the year is open again. A transfer
    /// whose Buchung was reported and then cancelled is only released: Buchung, Storno and annex stay as they are.
    /// </summary>
    private async Task<EigenverbrauchResult?> UndoAsync(int jahr, Guid standortId, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var record = await FindAsync(jahr, standortId, tracking: true, cancellationToken);
        if (record is not { IsUebernommen: true, BuchungId: { } buchungId })
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.NichtUebernommen, jahr);
        }

        var ruecknahme = Jahresuebernahme.Ruecknahme(await buchungen.GetAsync(buchungId, cancellationToken));
        var documentId = record.AnhangDocumentId;
        record.UebernahmeZuruecknehmen();
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back (or changed) at the same moment elsewhere.
            await transaction.RollbackAsync(cancellationToken);
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.NichtUebernommen, jahr);
        }

        if (ruecknahme == UebernahmeRuecknahme.Freigeben)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        // Belege a person laid to the Buchung go back to the Belegprüfung; they do not block taking it back.
        var weitere = await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => beleg.BuchungId == buchungId && beleg.DocumentId != documentId)
            .Select(beleg => beleg.Id)
            .ToListAsync(cancellationToken);
        foreach (var weiterer in weitere)
        {
            if ((await belege.UnlinkAsync(weiterer, cancellationToken)).Failure is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return EigenverbrauchResult.Failed(EigenverbrauchFailure.Anhang, jahr);
            }
        }

        // The annex no longer proves anything; it stays with its file among the discarded Belege.
        var anhang = documentId is null
            ? null
            : await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.DocumentId == documentId).Select(beleg => new { beleg.Id, beleg.BuchungId, beleg.VerworfenAm }).SingleOrDefaultAsync(cancellationToken);
        if (anhang is not null)
        {
            var unlinked = anhang.BuchungId == buchungId ? await belege.UnlinkAsync(anhang.Id, cancellationToken) : null;
            var discarded = unlinked is { Failure: not null } || anhang.VerworfenAm is not null || anhang.BuchungId is { } other && other != buchungId
                ? null
                : await belege.DiscardAsync(anhang.Id, cancellationToken);
            if (unlinked is { Failure: not null } || discarded is { Failure: not null })
            {
                await transaction.RollbackAsync(cancellationToken);
                return EigenverbrauchResult.Failed(EigenverbrauchFailure.Anhang, jahr);
            }
        }

        // The books decide whether their Buchung can still be taken back: not once its period is reported.
        var buchung = await buchungen.DeleteAsync(buchungId, null, cancellationToken);
        if (buchung.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return EigenverbrauchResult.Refused(buchung, jahr);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Loads the year for a change, or starts it; refuses a stale version and a year taken over; applies
    /// <paramref name="change"/> and saves. A refusal of the year (a source not of this year) becomes an answer.
    /// </summary>
    private async Task<EigenverbrauchResult> ChangeAsync(
        int jahr,
        Guid standortId,
        int? version,
        Func<EigenverbrauchJahr, Task<IReadOnlyList<FieldError>>> change,
        CancellationToken cancellationToken)
    {
        if (await CheckJahrUndStandortAsync(jahr, standortId, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (version is not { } expected)
        {
            return EigenverbrauchResult.Invalid([new FieldError("version", FieldErrorCode.Required)], jahr);
        }

        var record = await FindAsync(jahr, standortId, tracking: true, cancellationToken);
        if (record is null)
        {
            if (expected != 0)
            {
                return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
            }

            record = EigenverbrauchJahr.Create(Guid.CreateVersion7(), MandantId, jahr, standortId, await StartwerteAsync(jahr, standortId, cancellationToken));
            context.Add(record);
        }
        else if (record.IsUebernommen)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Uebernommen, jahr);
        }
        else if (record.Version != expected)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
        }
        else
        {
            context.Entry(record).Property(entity => entity.Version).OriginalValue = expected;
        }

        try
        {
            var errors = await change(record);
            if (errors.Count > 0)
            {
                return EigenverbrauchResult.Invalid(errors, jahr);
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        catch (EigenverbrauchException exception) when (exception.Violation == EigenverbrauchViolation.Unbekannt)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.NotFound, jahr);
        }
        catch (DbUpdateConcurrencyException)
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Someone else started the same year a moment earlier.
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.Stale, jahr);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }

        return EigenverbrauchResult.Ok(await ViewAsync(jahr, standortId, null, cancellationToken));
    }

    private async Task<EigenverbrauchResult?> CheckJahrUndStandortAsync(int jahr, Guid standortId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (jahr is < 2000 or > 2100)
        {
            return EigenverbrauchResult.Invalid([new FieldError("jahr", FieldErrorCode.InvalidYear)], jahr);
        }

        if (!Regelwerke.Exists(jahr))
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.KeinRegelwerk, jahr);
        }

        if (!await context.Set<Standort>().AnyAsync(standort => standort.Id == standortId, cancellationToken))
        {
            return EigenverbrauchResult.Failed(EigenverbrauchFailure.NotFound, jahr);
        }

        // A closed year (S1-14): its Eigenverbrauch, transferred or not, stays as it is.
        return await Jahresabschluss.Jahresabschluesse.IstAbgeschlossenAsync(context, jahr, cancellationToken)
            ? EigenverbrauchResult.Failed(EigenverbrauchFailure.JahrAbgeschlossen, jahr)
            : null;
    }

    private async Task<IReadOnlyList<FieldError>> CheckRechnungAsync(EigenverbrauchRechnungszeileData data, int jahr, CancellationToken cancellationToken)
    {
        var errors = EigenverbrauchRechnungszeile.Validate(data, jahr).ToList();
        foreach (var reference in EigenverbrauchRechnungszeile.References(data))
        {
            var exists = reference.EntityType == typeof(Geschaeftspartner)
                ? await context.Set<Geschaeftspartner>().AnyAsync(partner => partner.Id == reference.Id, cancellationToken)
                : reference.EntityType == typeof(Buchung)
                    ? await context.Set<Buchung>().IgnoreAutoIncludes().AnyAsync(buchung => buchung.Id == reference.Id, cancellationToken)
                    : await context.Set<Beleg>().AnyAsync(beleg => beleg.Id == reference.Id, cancellationToken);
            if (!exists)
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        return errors;
    }

    private Task<EigenverbrauchJahr?> FindAsync(int jahr, Guid standortId, bool tracking, CancellationToken cancellationToken)
    {
        var query = context.Set<EigenverbrauchJahr>().AsQueryable();
        return (tracking ? query : query.AsNoTracking()).SingleOrDefaultAsync(entry => entry.Jahr == jahr && entry.StandortId == standortId, cancellationToken);
    }

    /// <summary>
    /// What a new year starts with: last year's settings of the site – an own value proposed again, to be checked for this
    /// year –, else the standard.
    /// </summary>
    private async Task<EigenverbrauchJahrData> StartwerteAsync(int jahr, Guid standortId, CancellationToken cancellationToken) =>
        (await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Where(entry => entry.StandortId == standortId && entry.Jahr < jahr)
            .OrderByDescending(entry => entry.Jahr)
            .FirstOrDefaultAsync(cancellationToken))?.ToData().FuerFolgejahr() ?? EigenverbrauchJahrData.Standard;

    /// <summary>The sites, the one with the house meter (a meter for electricity bought) first, then by name.</summary>
    private async Task<List<EigenverbrauchStandort>> StandorteAsync(CancellationToken cancellationToken)
    {
        var standorte = await context.Set<Standort>().AsNoTracking().ToListAsync(cancellationToken);
        var mitBezug = (await context.Set<Zaehlpunkt>().AsNoTracking()
                .Where(zaehlpunkt => zaehlpunkt.Direction == ZaehlpunktDirection.Bezug)
                .Select(zaehlpunkt => zaehlpunkt.StandortId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        return
        [
            .. standorte
                .Select(standort => new EigenverbrauchStandort(standort.Id, standort.Name, mitBezug.Contains(standort.Id)))
                .OrderByDescending(standort => standort.Hauszaehler)
                .ThenBy(standort => standort.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    private async Task<Dictionary<Guid, string>> PartnerNamenAsync(CancellationToken cancellationToken) =>
        await context.Set<Geschaeftspartner>().AsNoTracking().ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);

    /// <summary>The Kategorien that feed the line „Eigenverbrauch“ in the year.</summary>
    private async Task<List<EigenverbrauchAuswahl>> KategorienAsync(int jahr, CancellationToken cancellationToken) =>
        [
            .. (await context.Set<Kategorie>().AsNoTracking().ToListAsync(cancellationToken))
                .Where(kategorie => EigenverbrauchJahr.IstEigenverbrauchKategorie(kategorie, jahr))
                .OrderBy(kategorie => kategorie.SortKey, StringComparer.CurrentCultureIgnoreCase)
                .Select(kategorie => new EigenverbrauchAuswahl(kategorie.Id, kategorie.Name)),
        ];

    /// <summary>The keys of the year a taxable Eigenverbrauch can carry: those reserved for its line, with a rate.</summary>
    private static IEnumerable<Steuerschluessel> SteuerpflichtigeSchluessel(int jahr) =>
        Regelwerke.ForJahr(jahr).SteuerschluesselFor(KategorieKind.Einnahme)
            .Where(key => key.RatePercent > 0m && key.NurFuerZeile == EigenverbrauchJahr.Auswertungszeile);

    /// <summary>
    /// „Eigenverbrauch 2026“; with the site's name when the Mandant keeps the Eigenverbrauch of more than one site, so
    /// that the Buchungen of two sites are told apart and do not count as the same document.
    /// </summary>
    private async Task<string> BelegnummerGrundformAsync(int jahr, Standort standort, CancellationToken cancellationToken)
    {
        var standorte = await context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Select(entry => entry.StandortId)
            .Distinct()
            .CountAsync(cancellationToken);
        if (standorte <= 1)
        {
            return Belegnummer(jahr);
        }

        var mitStandort = $"{Belegnummer(jahr)} {standort.Name}";
        return mitStandort.Length <= Limits.Number - 4 ? mitStandort : mitStandort[..(Limits.Number - 4)];
    }

    /// <summary>The key of the Buchung: the chosen one when taxable, otherwise the stated choice without Umsatzsteuer.</summary>
    private static string Steuerschluessel(EigenverbrauchJahr record) =>
        record.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig ? record.Steuerschluessel! : EigenverbrauchJahr.SteuerschluesselOhneUmsatzsteuer;

    private async Task<EigenverbrauchGrundlagen> GrundlagenAsync(
        EigenverbrauchJahr? record,
        EigenverbrauchJahrData einstellungen,
        int jahr,
        Guid standortId,
        IReadOnlyDictionary<Guid, string> partnerNamen,
        CancellationToken cancellationToken)
    {
        // A taxable treatment counts only with a key of the year marked for the Eigenverbrauch; a key carried over from last
        // year that this year lacks gives no rate and therefore no result, never a silent 0 %.
        var code = Checker.Clean(einstellungen.Steuerschluessel);
        decimal? satz = einstellungen.Umsatzsteuer != EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig
            ? 0m
            : SteuerpflichtigeSchluessel(jahr).FirstOrDefault(key => key.Code == code)?.RatePercent;
        var anlagen = await context.Set<TechnischeAnlage>().AsNoTracking().ToListAsync(cancellationToken);
        return new EigenverbrauchGrundlagen(
            jahr,
            einstellungen.Umsatzsteuer ?? EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer,
            satz,
            [.. (record?.Quellen ?? []).Select(quelle => quelle.ToSnapshot())],
            [.. (record?.Rechnungszeilen ?? []).Select(zeile => zeile.ToSnapshot(partnerNamen.GetValueOrDefault(zeile.LieferantId)))],
            [
                .. anlagen.Select(anlage => new EigenverbrauchAnlage(
                    anlage.Name,
                    anlage.StandortId == standortId,
                    anlage.Kind == AnlageKind.Speicher,
                    anlage.Kind == AnlageKind.Photovoltaik ? anlage.PowerKwp : null,
                    anlage.InOperationSince)),
            ],
            await VorjahrAsync(jahr - 1, standortId, partnerNamen, cancellationToken),
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Wien).DateTime),
            code,
            einstellungen.Methode ?? Bewertungsmethode.EigenerWert,
            einstellungen.EigenerWert);
    }

    /// <summary>Last year's figures of the site: as taken over, else as they stand.</summary>
    private async Task<EigenverbrauchVorjahr?> VorjahrAsync(int jahr, Guid standortId, IReadOnlyDictionary<Guid, string> partnerNamen, CancellationToken cancellationToken)
    {
        var record = await FindAsync(jahr, standortId, tracking: false, cancellationToken);
        if (record is null)
        {
            return null;
        }

        if (record is { IsUebernommen: true, Snapshot: { } snapshot })
        {
            decimal? Gewaehlt(EigenverbrauchMenge menge) => snapshot.Quellen.FirstOrDefault(quelle => quelle.Menge == menge && quelle.Gewaehlt)?.Kwh;
            return new EigenverbrauchVorjahr(jahr, Gewaehlt(EigenverbrauchMenge.Zukauf), Gewaehlt(EigenverbrauchMenge.Erzeugung), Gewaehlt(EigenverbrauchMenge.Verkauf), snapshot.Ergebnis.Durchschnittspreis, Uebernommen: true);
        }

        // As it stands: valued with its own value, else with the purchase price of its invoices.
        var preis = record.Methode == Bewertungsmethode.EigenerWert
            ? record.EigenerWert?.Cent / 100m
            : EigenverbrauchRechner.Preis([.. record.Rechnungszeilen.Select(zeile => EigenverbrauchRechner.Anteil(zeile.ToSnapshot(partnerNamen.GetValueOrDefault(zeile.LieferantId)), jahr))]).Gerundet;
        return new EigenverbrauchVorjahr(
            jahr,
            record.MengeKwh(EigenverbrauchMenge.Zukauf),
            record.MengeKwh(EigenverbrauchMenge.Erzeugung),
            record.MengeKwh(EigenverbrauchMenge.Verkauf),
            preis,
            Uebernommen: false);
    }

    private async Task<EigenverbrauchView> ViewAsync(int jahr, Guid standortId, List<EigenverbrauchStandort>? standorte, CancellationToken cancellationToken)
    {
        standorte ??= await StandorteAsync(cancellationToken);
        var record = await FindAsync(jahr, standortId, tracking: false, cancellationToken);
        var einstellungen = record?.ToData() ?? await StartwerteAsync(jahr, standortId, cancellationToken);
        var partnerNamen = await PartnerNamenAsync(cancellationToken);
        var berechnung = record is { IsUebernommen: true, Snapshot.Berechnung: { } taken }
            ? taken
            : EigenverbrauchRechner.Berechnen(await GrundlagenAsync(record, einstellungen, jahr, standortId, partnerNamen, cancellationToken));
        var kategorien = await KategorienAsync(jahr, cancellationToken);
        return new EigenverbrauchView(
            jahr,
            standortId,
            standorte.First(standort => standort.Id == standortId).Name,
            record is not null,
            record?.Version ?? 0,
            einstellungen,
            berechnung,
            berechnung.Rundungsregel ?? EigenverbrauchRechner.RundungsregelFuer(berechnung.Methode),
            record is { IsUebernommen: true } ? await UebernahmeViewAsync(record, cancellationToken) : null,
            standorte,
            [.. partnerNamen.Select(entry => new EigenverbrauchAuswahl(entry.Key, entry.Value)).OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)],
            kategorien,
            [.. SteuerpflichtigeSchluessel(jahr).Select(key => new EigenverbrauchSteuerschluessel(key.Code, key.Label, key.RatePercent))],
            await VorgeschlagenerPartnerAsync(jahr, kategorien, cancellationToken));
    }

    private async Task<EigenverbrauchUebernahmeView> UebernahmeViewAsync(EigenverbrauchJahr record, CancellationToken cancellationToken)
    {
        var buchungId = record.BuchungId!.Value;
        var buchung = await buchungen.GetAsync(buchungId, cancellationToken);
        Guid? anhangId = record.AnhangDocumentId is { } documentId
            ? await context.Set<Beleg>().AsNoTracking().Where(beleg => beleg.DocumentId == documentId).Select(beleg => (Guid?)beleg.Id).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new EigenverbrauchUebernahmeView(
            record.UebernommenAm!.Value,
            await NameAsync(record.UebernommenVon!.Value, cancellationToken),
            buchungId,
            buchung?.Belegnummer ?? Belegnummer(record.Jahr),
            buchung?.Belegdatum,
            anhangId,
            Jahresuebernahme.Ruecknahme(buchung),
            buchung?.GemeldetIn);
    }

    private Task<string?> NameAsync(Guid userId, CancellationToken cancellationToken) =>
        context.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.DisplayName).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The partner of this or the latest earlier transfer of the Eigenverbrauch, else the only partner whose usual
    /// Kategorie is an Eigenverbrauch Kategorie, else the partner of the latest Fahrtenliste taken over (the
    /// Beteiligten, who consume privately). Null when none of these says it.
    /// </summary>
    private async Task<Guid?> VorgeschlagenerPartnerAsync(int jahr, IReadOnlyList<EigenverbrauchAuswahl> kategorien, CancellationToken cancellationToken)
    {
        var buchungIds = context.Set<EigenverbrauchJahr>().IgnoreAutoIncludes().AsNoTracking()
            .Where(entry => entry.Jahr <= jahr && entry.BuchungId != null)
            .OrderByDescending(entry => entry.Jahr)
            .Select(entry => entry.BuchungId);
        if (await PartnerDerBuchungAsync(await buchungIds.FirstOrDefaultAsync(cancellationToken), cancellationToken) is { } frueher)
        {
            return frueher;
        }

        var ids = kategorien.Select(kategorie => (Guid?)kategorie.Id).ToList();
        var passend = await context.Set<Geschaeftspartner>().AsNoTracking()
            .Where(partner => ids.Contains(partner.DefaultKategorieId))
            .Select(partner => partner.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        if (passend.Count == 1)
        {
            return passend[0];
        }

        var fahrten = await context.Set<FahrtenJahresuebernahme>().AsNoTracking()
            .OrderByDescending(entry => entry.Jahr)
            .Select(entry => (Guid?)entry.BuchungId)
            .FirstOrDefaultAsync(cancellationToken);
        return await PartnerDerBuchungAsync(fahrten, cancellationToken);
    }

    private async Task<Guid?> PartnerDerBuchungAsync(Guid? buchungId, CancellationToken cancellationToken) =>
        buchungId is { } id
            ? await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking().Where(buchung => buchung.Id == id).Select(buchung => (Guid?)buchung.GeschaeftspartnerId).FirstOrDefaultAsync(cancellationToken)
            : null;

    private static string Belegnummer(int jahr) => string.Create(CultureInfo.InvariantCulture, $"Eigenverbrauch {jahr}");

    /// <summary>
    /// One Einnahme for the year: dated 31.12., „paid“ that day as an Entnahme (no money flows), its origin in
    /// Belegnummer and text, the Steuerschlüssel of the stated treatment, the plant of the site when there is one.
    /// </summary>
    private static BuchungEingabe BuchungFor(EigenverbrauchJahr record, EigenverbrauchErgebnis ergebnis, string belegnummer, Guid partnerId, Guid kategorieId, string steuerschluessel, string standortName, Guid? anlageId)
    {
        var jahr = record.Jahr.ToString(CultureInfo.InvariantCulture);
        var datum = new DateOnly(record.Jahr, 12, 31);
        var teile = record.Preisbestandteile == Preisbestandteile.Energiepreis ? "nur Energiepreis" : $"Preisbestandteile: {record.Preisbestandteile}";
        var bewertung = record is { Methode: Bewertungsmethode.EigenerWert, EigenerWert: { } wert }
            ? $"eigener Wert, {wert.Quelle}"
            : $"Zukaufspreis aus den Lieferantenrechnungen, {teile}";
        var umsatzsteuer = record.Umsatzsteuer == EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig
            ? $"Mit Umsatzsteuer ({steuerschluessel})."
            : "Ohne Umsatzsteuer: gewählte Behandlung, offene Frage an den Steuerberater.";
        var begruendung =
            $"Aus der Berechnung Eigenverbrauch {jahr} übernommen: {EigenverbrauchRechner.Kwh(ergebnis.Kwh)} selbst verbrauchter Photovoltaikstrom am Standort {standortName} " +
            $"× {EigenverbrauchRechner.Cent(ergebnis.Durchschnittspreis)} je kWh ({bewertung}; {EigenverbrauchRechner.BewertungHinweis}). {umsatzsteuer}";
        return new BuchungEingabe(
            BuchungArt.Einnahme,
            partnerId,
            belegnummer,
            datum,
            datum,
            datum,
            Zahlungsweg.Entnahme,
            anlageId,
            begruendung,
            [new BuchungPositionData($"Eigenverbrauch {jahr} laut Berechnung", kategorieId, steuerschluessel, ergebnis.BetragNetto, ergebnis.Umsatzsteuer, ergebnis.BetragBrutto, null)],
            Herkunft.Manuell);
    }

    /// <summary>The signed-in person takes the year over and so confirms its Buchung.</summary>
    private Confirmation Confirm()
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A year is taken over by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }
}
