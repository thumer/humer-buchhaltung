using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Anlagen;

/// <remarks>
/// Every query is limited to the open Mandant by the context itself, and whatever an input refers
/// to must be found within that limit. Amounts come from <see cref="Abschreibungsplan"/> alone;
/// this class only loads, checks, saves and puts the domain's results side by side.
/// </remarks>
internal sealed class AnlagenverzeichnisService(AppDbContext context, MandantScope scope) : IAnlagenverzeichnisService
{
    private const int ReferenceViolation = 547;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<AnlagenverzeichnisResult<AnlagenverzeichnisJahr>> GetVerzeichnisAsync(int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (!Regelwerke.Exists(jahr))
        {
            return AnlagenverzeichnisResult<AnlagenverzeichnisJahr>.Failed(AnlagenverzeichnisFailure.NoRegelwerk, jahr);
        }

        var regeln = Regelwerke.ForJahr(jahr).Abschreibung;
        var gueter = await context.Set<Wirtschaftsgut>().AsNoTracking().ToListAsync(cancellationToken);
        var lieferanten = await LabelsAsync<Geschaeftspartner>(gueter.Select(gut => gut.LieferantId), cancellationToken);

        var eintraege = new List<(AnlagenverzeichnisEintrag Eintrag, Abschreibungsplan Plan)>();
        foreach (var gut in gueter)
        {
            var plan = Abschreibungsplan.Berechnen(gut.ToAbschreibungInput(), regeln);
            var zeile = plan.ZeileIm(jahr);
            if (!zeile.ImVerzeichnis)
            {
                continue;
            }

            var lieferant = gut.LieferantId is { } id ? lieferanten.GetValueOrDefault(id) : null;
            eintraege.Add((
                new AnlagenverzeichnisEintrag(
                    gut.Id,
                    gut.Bezeichnung,
                    lieferant,
                    gut.Inbetriebnahme,
                    gut.NutzungsdauerJahre,
                    zeile,
                    plan.LetztesJahr,
                    plan.EndetDurchAbgang,
                    gut.AbgangDatum,
                    plan.Abweichung is not null,
                    VeranlagungBehandlung(gut)),
                plan));
        }

        // As on the sheet: those still depreciating first, in the order they were put into operation.
        var sortiert = eintraege
            .OrderBy(entry => entry.Eintrag.Zeile.Verlauf == AnlageVerlauf.Abgeschrieben)
            .ThenBy(entry => entry.Eintrag.Inbetriebnahme)
            .ThenBy(entry => entry.Eintrag.Bezeichnung, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var abgeschlossen = (await ClosedYearsAsync(cancellationToken)).Contains(jahr);
        return AnlagenverzeichnisResult<AnlagenverzeichnisJahr>.Ok(new AnlagenverzeichnisJahr(
            jahr,
            abgeschlossen,
            [.. sortiert.Select(entry => entry.Eintrag)],
            AnlagenverzeichnisSummen.Von(jahr, sortiert.Select(entry => entry.Eintrag.Zeile)),
            [.. sortiert.Where(entry => entry.Plan.EndetBald(jahr)).Select(entry => new EndetBaldEintrag(entry.Eintrag.Id, entry.Eintrag.Bezeichnung, entry.Plan.LetztesJahr))]));
    }

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutDetail>> GetAsync(Guid id, int jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var gut = await context.Set<Wirtschaftsgut>().AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (gut is null)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutDetail>.Failed(AnlagenverzeichnisFailure.NotFound);
        }

        if (!Regelwerke.Exists(jahr))
        {
            return AnlagenverzeichnisResult<WirtschaftsgutDetail>.Failed(AnlagenverzeichnisFailure.NoRegelwerk, jahr);
        }

        var plan = Abschreibungsplan.Berechnen(gut.ToAbschreibungInput(), Regelwerke.ForJahr(jahr).Abschreibung);
        return AnlagenverzeichnisResult<WirtschaftsgutDetail>.Ok(new WirtschaftsgutDetail(
            StandOf(gut),
            await TechnischeAnlageAsync(gut.TechnischeAnlageId, cancellationToken),
            gut.LieferantId is { } lieferantId && await context.Set<Geschaeftspartner>().AsNoTracking().SingleOrDefaultAsync(partner => partner.Id == lieferantId, cancellationToken) is { } partner
                ? new Verweis(partner.Id, partner.DisplayLabel)
                : null,
            await BuchungAsync(gut.BuchungId, cancellationToken),
            await BuchungAsync(gut.AbgangBuchungId, cancellationToken),
            new WirtschaftsgutPlan(
                jahr,
                plan.Jahresbetrag,
                plan.HalbeAbschreibungImErstenJahr,
                plan.ErstesJahr,
                plan.LetztesJahr,
                plan.EndetDurchAbgang,
                plan.Jahre,
                plan.SummeAbschreibung,
                plan.Abweichung,
                plan.Abgang,
                plan.ZeileIm(jahr),
                VeranlagungBehandlung(gut))));
    }

    /// <summary>
    /// How work equipment counts in the Arbeitnehmerveranlagung, by the rules of the year it was put into use; null for a
    /// Wirtschaftsgut without line and for a year without rules. Decided by the Fachkern, as its calculation decides it.
    /// </summary>
    private static Domain.Veranlagung.ArbeitsmittelBehandlung? VeranlagungBehandlung(Wirtschaftsgut gut) =>
        gut.VeranlagungZeile is { } zeile && Regelwerke.Exists(gut.Inbetriebnahme.Year)
            ? Domain.Veranlagung.ArbeitsmittelBehandlungen.Fuer(Regelwerke.ForJahr(gut.Inbetriebnahme.Year), zeile, gut.Anschaffungskosten, gut.NutzungsdauerJahre)
            : null;

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> CreateAsync(WirtschaftsgutInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var mandantId = MandantId;
        var data = ToData(input);
        if (await CheckAsync(data, abgangDatum: null, cancellationToken) is { Count: > 0 } errors)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Invalid(errors);
        }

        if (await ClosedYearsChangedAsync(null, Wirtschaftsgut.AbschreibungInputFor(data, null), cancellationToken) is { Count: > 0 } closed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.YearClosed, closed);
        }

        var gut = Wirtschaftsgut.Create(Guid.CreateVersion7(), mandantId, data);
        context.Add(gut);
        await context.SaveChangesAsync(cancellationToken);
        return AnlagenverzeichnisResult<WirtschaftsgutStand>.Ok(StandOf(gut));
    }

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> UpdateAsync(Guid id, VersionedInput<WirtschaftsgutInput> input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (gut, failure) = await LoadForChangeAsync(id, input.Version, cancellationToken);
        if (gut is null)
        {
            return failure!;
        }

        var data = ToData(input.Data ?? Empty);
        if (await CheckAsync(data, gut.AbgangDatum, cancellationToken) is { Count: > 0 } errors)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Invalid(errors);
        }

        if (await ClosedYearsChangedAsync(gut.ToAbschreibungInput(), Wirtschaftsgut.AbschreibungInputFor(data, gut.AbgangDatum), cancellationToken) is { Count: > 0 } closed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.YearClosed, closed);
        }

        gut.Change(data);
        return await SaveAsync(gut, cancellationToken);
    }

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        var (gut, failure) = await LoadForChangeAsync(id, version, cancellationToken);
        if (gut is null)
        {
            return failure!;
        }

        if (await ClosedYearsChangedAsync(gut.ToAbschreibungInput(), null, cancellationToken) is { Count: > 0 } closed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.YearClosed, closed);
        }

        var stand = StandOf(gut);
        context.Remove(gut);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.StaleVersion);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: ReferenceViolation })
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.InUse);
        }

        return AnlagenverzeichnisResult<WirtschaftsgutStand>.Ok(stand);
    }

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> RecordAbgangAsync(Guid id, VersionedInput<AbgangInput> input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (gut, failure) = await LoadForChangeAsync(id, input.Version, cancellationToken);
        if (gut is null)
        {
            return failure!;
        }

        if (gut.IsDisposed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.AlreadyDisposed);
        }

        var abgang = input.Data ?? new AbgangInput(null, null, null, null);
        var data = new AbgangData(abgang.Datum, abgang.Art, abgang.Erloes, abgang.BuchungId);
        var errors = Wirtschaftsgut.ValidateAbgang(data).ToList();
        if (errors.Count == 0)
        {
            // The plan says whether the day fits: after it was put into operation and taken over.
            errors.AddRange(Renamed(AbschreibungInput.Validate(gut.ToAbschreibungInput() with { Abgangsdatum = data.Datum }), ("abgangsdatum", "datum")));
        }

        if (errors.Count == 0 && data.BuchungId is { } buchungId)
        {
            errors.AddRange(await MissingReferencesAsync([new Reference("buchungId", typeof(Buchung), buchungId)], cancellationToken));
        }

        if (errors.Count > 0)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Invalid(errors);
        }

        if (await ClosedYearsChangedAsync(gut.ToAbschreibungInput(), gut.ToAbschreibungInput() with { Abgangsdatum = data.Datum }, cancellationToken) is { Count: > 0 } closed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.YearClosed, closed);
        }

        gut.RecordAbgang(data);
        return await SaveAsync(gut, cancellationToken);
    }

    public async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> RevokeAbgangAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        var (gut, failure) = await LoadForChangeAsync(id, version, cancellationToken);
        if (gut is null)
        {
            return failure!;
        }

        if (!gut.IsDisposed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.NotDisposed);
        }

        if (await ClosedYearsChangedAsync(gut.ToAbschreibungInput(), gut.ToAbschreibungInput() with { Abgangsdatum = null }, cancellationToken) is { Count: > 0 } closed)
        {
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.YearClosed, closed);
        }

        gut.RevokeAbgang();
        return await SaveAsync(gut, cancellationToken);
    }

    private static readonly WirtschaftsgutInput Empty = new(null, null, null, null, null, null, null, null, null, null);

    private static WirtschaftsgutData ToData(WirtschaftsgutInput input) =>
        new(
            input.Bezeichnung,
            input.TechnischeAnlageId,
            input.LieferantId,
            input.Anschaffungsdatum,
            input.Inbetriebnahme,
            input.Anschaffungskosten,
            input.NutzungsdauerJahre,
            input.BuchungId,
            input.Uebernahme is { } uebernahme ? UebernahmeData.MitBuchwert(uebernahme.Stichtag, uebernahme.Buchwert, input.Anschaffungskosten) : null,
            input.Note,
            input.PrivatanteilProzent,
            input.VeranlagungZeile);

    private static WirtschaftsgutStand StandOf(Wirtschaftsgut gut) =>
        new(
            gut.Id,
            gut.Version,
            new WirtschaftsgutInput(
                gut.Bezeichnung,
                gut.TechnischeAnlageId,
                gut.LieferantId,
                gut.Anschaffungsdatum,
                gut.Inbetriebnahme,
                gut.Anschaffungskosten,
                gut.NutzungsdauerJahre,
                gut.BuchungId,
                gut.UebernahmeStichtag is { } stichtag ? new UebernahmeInput(stichtag, gut.UebernahmeBuchwert) : null,
                gut.Note,
                gut.PrivatanteilProzent,
                gut.VeranlagungZeile?.ToString()),
            gut.AbgangDatum is { } datum ? new AbgangInput(datum, gut.AbgangArt, gut.AbgangErloes, gut.AbgangBuchungId) : null);

    /// <summary>The Wirtschaftsgut to change, tracked, when it exists and the change is based on its current version.</summary>
    private async Task<(Wirtschaftsgut? Gut, AnlagenverzeichnisResult<WirtschaftsgutStand>? Failure)> LoadForChangeAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (version is null)
        {
            return (null, AnlagenverzeichnisResult<WirtschaftsgutStand>.Invalid([new FieldError("version", FieldErrorCode.Required)]));
        }

        var gut = await context.Set<Wirtschaftsgut>().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (gut is null)
        {
            return (null, AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.NotFound));
        }

        return gut.Version == version
            ? (gut, null)
            : (null, AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.StaleVersion));
    }

    private async Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> SaveAsync(Wirtschaftsgut gut, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Saved by someone else between loading and saving.
            return AnlagenverzeichnisResult<WirtschaftsgutStand>.Failed(AnlagenverzeichnisFailure.StaleVersion);
        }

        return AnlagenverzeichnisResult<WirtschaftsgutStand>.Ok(StandOf(gut));
    }

    /// <summary>
    /// The checks of the entity, then whether what it refers to exists in the open Mandant, then
    /// whether a plan can be calculated from it, with the Abgang it already has.
    /// </summary>
    private async Task<IReadOnlyList<FieldError>> CheckAsync(WirtschaftsgutData data, DateOnly? abgangDatum, CancellationToken cancellationToken)
    {
        var errors = Wirtschaftsgut.Validate(data)
            .Select(error => error.Field == "uebernahme.afaBisher" ? error with { Field = "uebernahme.buchwert" } : error)

            // Without cost or book value the depreciation used cannot be told; the field that is missing says so.
            .Where(error => !(error.Field == "uebernahme.buchwert" && error.Code == FieldErrorCode.Required && data.Uebernahme?.Buchwert is not null))
            .Distinct()
            .ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        errors.AddRange(await MissingReferencesAsync(Wirtschaftsgut.References(data), cancellationToken));
        if (errors.Count > 0)
        {
            return errors;
        }

        return Renamed(
            AbschreibungInput.Validate(Wirtschaftsgut.AbschreibungInputFor(data, abgangDatum)),
            ("anfangsbestand.jahr", "uebernahme.stichtag"),
            ("anfangsbestand.buchwert", "uebernahme.buchwert"),
            ("abgangsdatum", "abgang"));
    }

    private static List<FieldError> Renamed(IReadOnlyList<FieldError> errors, params (string From, string To)[] names) =>
        [.. errors.Select(error => names.FirstOrDefault(name => name.From == error.Field) is { To: { } to } ? error with { Field = to } : error)];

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

    /// <summary>
    /// The years whose declaration is filed (<see cref="BuchungenQuery.AbgeschlosseneJahreAsync"/>, the same notion as for
    /// the Buchungen). Depreciation is not part of an UVA, so a reported UVA closes nothing here.
    /// </summary>
    private Task<IReadOnlySet<int>> ClosedYearsAsync(CancellationToken cancellationToken) =>
        BuchungenQuery.AbgeschlosseneJahreAsync(context, cancellationToken);

    /// <summary>
    /// The closed years whose register the change would alter. A closed year without a rule set
    /// cannot be recalculated; it counts as altered by any change of the depreciation.
    /// </summary>
    private async Task<IReadOnlyList<int>> ClosedYearsChangedAsync(AbschreibungInput? vorher, AbschreibungInput? nachher, CancellationToken cancellationToken)
    {
        var closed = await ClosedYearsAsync(cancellationToken);
        if (closed.Count == 0)
        {
            return [];
        }

        var regeln = closed.Where(Regelwerke.Exists).ToDictionary(jahr => jahr, jahr => Regelwerke.ForJahr(jahr).Abschreibung);
        var unknown = closed.Where(jahr => vorher != nachher && !Regelwerke.Exists(jahr));
        return [.. AbgeschlosseneJahre.GeaenderteJahre(vorher, nachher, regeln).Concat(unknown).Order()];
    }

    private async Task<Dictionary<Guid, string>> LabelsAsync<TEntity>(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var found = await context.Set<TEntity>().AsNoTracking().Where(entity => wanted.Contains(entity.Id)).ToListAsync(cancellationToken);
        return found.ToDictionary(entity => entity.Id, entity => entity.DisplayLabel);
    }

    /// <summary>The technical plant with its site, as people tell the plants apart: "PV Tracker, Musterwiese".</summary>
    private async Task<Verweis?> TechnischeAnlageAsync(Guid? id, CancellationToken cancellationToken)
    {
        if (id is not { } anlageId
            || await context.Set<TechnischeAnlage>().AsNoTracking().SingleOrDefaultAsync(anlage => anlage.Id == anlageId, cancellationToken) is not { } anlage)
        {
            return null;
        }

        var standort = await context.Set<Standort>().AsNoTracking().SingleOrDefaultAsync(site => site.Id == anlage.StandortId, cancellationToken);
        return new Verweis(anlage.Id, standort is null ? anlage.DisplayLabel : $"{anlage.DisplayLabel}, {standort.DisplayLabel}");
    }

    private async Task<BuchungVerweis?> BuchungAsync(Guid? id, CancellationToken cancellationToken) =>
        id is { } buchungId
            ? await context.Set<Buchung>().IgnoreAutoIncludes().AsNoTracking()
                .Where(buchung => buchung.Id == buchungId)
                .Select(buchung => new BuchungVerweis(buchung.Id, buchung.Belegnummer, buchung.Belegdatum))
                .SingleOrDefaultAsync(cancellationToken)
            : null;
}
