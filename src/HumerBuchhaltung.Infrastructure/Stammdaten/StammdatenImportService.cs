using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Stammdaten;

/// <remarks>
/// Works with a context in which no Mandant is open: it can add records for the new Mandanten
/// but cannot read the data of any existing one. Everything is stored in one transaction, and
/// a trial run rolls that transaction back, so that it meets the same checks as the real import.
/// </remarks>
internal sealed class StammdatenImportService(AppDbContext context, TimeProvider time) : IStammdatenImportService
{
    public async Task<ImportReport> ImportAsync(SeedFile file, bool trialRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var mandanten = file.Mandanten ?? [];

        return await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var existingNames = await context.Mandanten.Select(mandant => mandant.Name).ToListAsync(cancellationToken);
            var taken = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
            var results = new List<ImportedMandant>();
            foreach (var mandant in mandanten)
            {
                results.Add(await AddAsync(mandant, taken, cancellationToken));
            }

            var valid = results.All(result => result.Outcome != ImportOutcome.Invalid);
            if (!valid)
            {
                context.ChangeTracker.Clear();
                return new ImportReport(trialRun, Stored: false, results);
            }

            await context.SaveChangesAsync(cancellationToken);
            if (trialRun)
            {
                await transaction.RollbackAsync(cancellationToken);
                context.ChangeTracker.Clear();
            }
            else
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return new ImportReport(trialRun, Stored: !trialRun, results);
        });
    }

    private async Task<ImportedMandant> AddAsync(SeedMandant seed, HashSet<string> taken, CancellationToken cancellationToken)
    {
        var errors = new List<ImportError>();
        var name = Mandant.NormalizeName(seed.Name);
        if (name is null)
        {
            errors.Add(new ImportError("name", FieldErrorCode.Required));
        }

        if (seed.Type is not { } type || !Enum.IsDefined(type))
        {
            errors.Add(new ImportError("type", FieldErrorCode.Required));
            type = default;
        }

        if (name is not null && !taken.Add(name))
        {
            return new ImportedMandant(name, ImportOutcome.Skipped, 0, [], [], []);
        }

        var now = time.GetUtcNow();
        var mandantId = Guid.CreateVersion7();
        var records = new List<object>();

        if (seed.Stammdaten is { } stammdaten)
        {
            Collect(errors, "stammdaten", MandantStammdaten.Validate(stammdaten));
            records.Add(MandantStammdaten.Create(mandantId, mandantId, stammdaten));
        }

        var persons = AddKeyed<Person, PersonData>(seed.Personen, "personen", mandantId, errors, records);
        var categories = AddKeyed<Kategorie, KategorieData>(seed.Kategorien, "kategorien", mandantId, errors, records);
        var sites = AddKeyed<Standort, StandortData>(seed.Standorte, "standorte", mandantId, errors, records);

        Each(seed.Steuerprofile, (profile, index) => Add<Steuerprofil, SteuerprofilData>(profile, $"steuerprofile[{index}]", mandantId, errors, records));
        Each(seed.Bankkonten, (account, index) => Add<Bankkonto, BankkontoData>(account, $"bankkonten[{index}]", mandantId, errors, records));
        Each(seed.GsvgAusnahmen, (ausnahme, index) => Add<GsvgAusnahme, GsvgAusnahmeData>(ausnahme, $"gsvgAusnahmen[{index}]", mandantId, errors, records));
        Unique(seed.Steuerprofile?.Select(profile => profile.ValidFrom), "steuerprofile", errors);
        Unique(seed.GsvgAusnahmen?.Select(ausnahme => ausnahme.Von), "gsvgAusnahmen", errors);
        Unique(seed.Verteilungen?.Select(key => key.ValidFrom), "verteilungen", errors);

        Each(seed.Verteilungen, (key, index) =>
        {
            var path = $"verteilungen[{index}]";
            var anteile = (key.Anteile ?? [])
                .Select((anteil, position) => new Anteil(Resolve(persons, anteil.Person, $"{path}.anteile[{position}].person", errors), anteil.SharePercent))
                .ToList();
            var data = new VerteilungData(key.ValidFrom, anteile);
            if (anteile.All(anteil => anteil.PersonId is not null) && Collect(errors, path, Beteiligung.Validate(data)))
            {
                records.AddRange(anteile.Select(anteil => Beteiligung.Create(Guid.CreateVersion7(), mandantId, anteil.PersonId!.Value, key.ValidFrom!.Value, anteil.SharePercent!.Value)));
            }
        });

        var partners = new Dictionary<string, Guid>(StringComparer.Ordinal);
        Each(seed.Geschaeftspartner, (partner, index) =>
        {
            var path = $"geschaeftspartner[{index}]";
            if (partner.Data is null)
            {
                errors.Add(new ImportError($"{path}.data", FieldErrorCode.Required));
                return;
            }

            var category = partner.DefaultKategorie is null ? null : Resolve(categories, partner.DefaultKategorie, $"{path}.defaultKategorie", errors);
            var id = Add<Geschaeftspartner, GeschaeftspartnerData>(partner.Data with { DefaultKategorieId = category }, path, mandantId, errors, records);
            Register(partners, partner.Key, id, $"{path}.key", errors);
        });

        var plants = new Dictionary<string, Guid>(StringComparer.Ordinal);
        Each(seed.Anlagen, (plant, index) =>
        {
            var path = $"anlagen[{index}]";
            if (plant.Data is null)
            {
                errors.Add(new ImportError($"{path}.data", FieldErrorCode.Required));
                return;
            }

            var site = Resolve(sites, plant.Standort, $"{path}.standort", errors);
            var id = Add<TechnischeAnlage, TechnischeAnlageData>(plant.Data with { StandortId = site }, path, mandantId, errors, records);
            Register(plants, plant.Key, id, $"{path}.key", errors);
        });

        Each(seed.Zaehlpunkte, (meter, index) =>
        {
            var path = $"zaehlpunkte[{index}]";
            if (meter.Data is null)
            {
                errors.Add(new ImportError($"{path}.data", FieldErrorCode.Required));
                return;
            }

            var site = Resolve(sites, meter.Standort, $"{path}.standort", errors);
            var plant = meter.Anlage is null ? null : Resolve(plants, meter.Anlage, $"{path}.anlage", errors);
            Add<Zaehlpunkt, ZaehlpunktData>(meter.Data with { StandortId = site, TechnischeAnlageId = plant }, path, mandantId, errors, records);
        });

        Each(seed.Vorlagen, (vorlage, index) =>
        {
            var path = $"vorlagen[{index}]";
            if (vorlage.Data is null)
            {
                errors.Add(new ImportError($"{path}.data", FieldErrorCode.Required));
                return;
            }

            var partner = Resolve(partners, vorlage.Geschaeftspartner, $"{path}.geschaeftspartner", errors);
            var category = Resolve(categories, vorlage.Kategorie, $"{path}.kategorie", errors);
            var plant = vorlage.Anlage is null ? null : Resolve(plants, vorlage.Anlage, $"{path}.anlage", errors);
            Add<Vorlage, VorlageData>(vorlage.Data with { GeschaeftspartnerId = partner, KategorieId = category, TechnischeAnlageId = plant }, path, mandantId, errors, records);
        });

        var (assigned, unknown) = await FindUsersAsync(seed.Users ?? [], cancellationToken);
        var label = name ?? seed.Name ?? string.Empty;
        if (errors.Count > 0)
        {
            return new ImportedMandant(label, ImportOutcome.Invalid, 0, [], unknown, errors);
        }

        context.Add(Mandant.Create(mandantId, name!, type, now));
        context.AddRange(records);
        context.AddRange(assigned.Select(user => MandantAccess.Grant(mandantId, user.Id, now)));
        return new ImportedMandant(label, ImportOutcome.Created, records.Count, [.. assigned.Select(user => user.Email)], unknown, []);
    }

    /// <summary>Users are matched by e-mail address. Unknown ones are reported, not created: accounts come from the administration.</summary>
    private async Task<(List<(Guid Id, string Email)> Assigned, List<string> Unknown)> FindUsersAsync(IReadOnlyList<string> emails, CancellationToken cancellationToken)
    {
        var assigned = new List<(Guid, string)>();
        var unknown = new List<string>();
        foreach (var email in emails.Select(email => email.Trim()).Where(email => email.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var normalized = email.ToUpperInvariant();
            var user = await context.Users
                .Where(candidate => candidate.NormalizedEmail == normalized)
                .Select(candidate => new { candidate.Id, candidate.Email })
                .SingleOrDefaultAsync(cancellationToken);
            if (user is null)
            {
                unknown.Add(email);
            }
            else
            {
                assigned.Add((user.Id, user.Email ?? email));
            }
        }

        return (assigned, unknown);
    }

    private static Dictionary<string, Guid> AddKeyed<TEntity, TData>(
        IReadOnlyList<SeedItem<TData>>? items,
        string path,
        Guid mandantId,
        List<ImportError> errors,
        List<object> records)
        where TEntity : class, IStammdaten<TEntity, TData>
        where TData : class
    {
        var keys = new Dictionary<string, Guid>(StringComparer.Ordinal);
        Each(items, (item, index) =>
        {
            var itemPath = $"{path}[{index}]";
            if (item.Data is null)
            {
                errors.Add(new ImportError($"{itemPath}.data", FieldErrorCode.Required));
                return;
            }

            var id = Add<TEntity, TData>(item.Data, itemPath, mandantId, errors, records);
            Register(keys, item.Key, id, $"{itemPath}.key", errors);
        });
        return keys;
    }

    private static Guid? Add<TEntity, TData>(TData data, string path, Guid mandantId, List<ImportError> errors, List<object> records)
        where TEntity : class, IStammdaten<TEntity, TData>
    {
        if (!Collect(errors, path, TEntity.Validate(data)))
        {
            return null;
        }

        var entity = TEntity.Create(Guid.CreateVersion7(), mandantId, data);
        records.Add(entity);
        return entity.Id;
    }

    private static void Register(Dictionary<string, Guid> keys, string? key, Guid? id, string path, List<ImportError> errors)
    {
        if (string.IsNullOrWhiteSpace(key) || id is null)
        {
            return;
        }

        if (!keys.TryAdd(key.Trim(), id.Value))
        {
            errors.Add(new ImportError(path, FieldErrorCode.Duplicate));
        }
    }

    private static Guid? Resolve(Dictionary<string, Guid> keys, string? key, string path, List<ImportError> errors)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            errors.Add(new ImportError(path, FieldErrorCode.Required));
            return null;
        }

        if (keys.TryGetValue(key.Trim(), out var id))
        {
            return id;
        }

        errors.Add(new ImportError(path, FieldErrorCode.UnknownReference));
        return null;
    }

    private static void Unique(IEnumerable<DateOnly?>? dates, string path, List<ImportError> errors)
    {
        if (dates is not null && dates.Where(date => date is not null).GroupBy(date => date).Any(group => group.Count() > 1))
        {
            errors.Add(new ImportError($"{path}.validFrom", FieldErrorCode.Duplicate));
        }
    }

    /// <summary>Adds the field errors below <paramref name="path"/>. Returns whether there were none.</summary>
    private static bool Collect(List<ImportError> errors, string path, IReadOnlyList<FieldError> found)
    {
        // IDs are filled in from the keys of the file. A missing ID is the consequence of a key
        // that was already reported, not a second mistake of the person who wrote the file.
        errors.AddRange(found
            .Where(error => !error.Field.EndsWith("Id", StringComparison.Ordinal))
            .Select(error => new ImportError($"{path}.{error.Field}", error.Code, error.Limit)));
        return found.Count == 0;
    }

    private static void Each<T>(IReadOnlyList<T>? items, Action<T, int> action)
    {
        for (var index = 0; index < (items?.Count ?? 0); index++)
        {
            action(items![index], index);
        }
    }
}
