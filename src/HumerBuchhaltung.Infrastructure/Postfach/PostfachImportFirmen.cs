using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// The firms a judgement of an attachment chooses among (<see cref="PostfachFirma"/>), for one fetch: their name, their kind,
/// and the marks the application looks for in the text of a document – the name of the Mandant and its official name, its
/// UID, and the names of its persons. No address, no bank account.
/// </summary>
/// <remarks>
/// What belongs to a Mandant (its master data, its folders) is read in a unit of work of its own with only that Mandant open,
/// never past the Mandantentrennung. The list of Mandanten, the shared folders and their members belong to none and are read
/// directly. Everything is kept for the fetch it was made for.
/// </remarks>
internal sealed class PostfachImportFirmen(AppDbContext context, IServiceScopeFactory scopes)
{
    private readonly Dictionary<Guid, PostfachFirma> _firmen = [];
    private readonly Dictionary<Guid, IReadOnlySet<Guid>> _amPostfach = [];

    /// <summary>
    /// For a folder of one Mandant: every Mandant that has a folder of its own or a shared one in the same mailbox, the folder's
    /// own first. Empty when there is no other – then the judgement only says whether it is a Beleg.
    /// </summary>
    public async Task<IReadOnlyList<PostfachFirma>> FuerOrdnerAsync(Guid verbindungId, Guid ordnerMandantId, CancellationToken cancellationToken)
    {
        var mandanten = await AmPostfachAsync(verbindungId, cancellationToken);
        if (mandanten.All(mandantId => mandantId == ordnerMandantId))
        {
            return [];
        }

        var firmen = new List<PostfachFirma> { await FirmaAsync(ordnerMandantId, cancellationToken) };
        foreach (var mandantId in mandanten.Where(mandantId => mandantId != ordnerMandantId))
        {
            firmen.Add(await FirmaAsync(mandantId, cancellationToken));
        }

        return [firmen[0], .. firmen.Skip(1).OrderBy(firma => firma.Name, StringComparer.CurrentCulture).ThenBy(firma => firma.MandantId)];
    }

    /// <summary>For a shared folder: its Mandanten in the administrator's order.</summary>
    public async Task<IReadOnlyList<PostfachFirma>> FuerSammelordnerAsync(PostfachSammelordner sammelordner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sammelordner);
        var firmen = new List<PostfachFirma>();
        foreach (var teilnehmer in sammelordner.Mandanten.OrderBy(teilnehmer => teilnehmer.Reihenfolge))
        {
            firmen.Add(await FirmaAsync(teilnehmer.MandantId, cancellationToken));
        }

        return firmen;
    }

    /// <summary>
    /// The Mandanten with an active folder of their own or an active shared folder in the mailbox. The folders of a Mandant
    /// are asked for Mandant by Mandant, each in its own unit of work (there are a handful of Mandanten).
    /// </summary>
    private async Task<IReadOnlySet<Guid>> AmPostfachAsync(Guid verbindungId, CancellationToken cancellationToken)
    {
        if (_amPostfach.TryGetValue(verbindungId, out var bekannt))
        {
            return bekannt;
        }

        var gefunden = (await context.Set<PostfachSammelordner>().AsNoTracking()
            .Where(sammelordner => sammelordner.VerbindungId == verbindungId && sammelordner.GeloestAm == null)
            .SelectMany(sammelordner => sammelordner.Mandanten.Select(teilnehmer => teilnehmer.MandantId))
            .ToListAsync(cancellationToken)).ToHashSet();
        var alle = await context.Mandanten.AsNoTracking().Select(mandant => mandant.Id).ToListAsync(cancellationToken);
        foreach (var mandantId in alle.Where(mandantId => !gefunden.Contains(mandantId)))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
            if (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<PostfachOrdner>()
                .AnyAsync(ordner => ordner.VerbindungId == verbindungId && ordner.GeloestAm == null, cancellationToken))
            {
                gefunden.Add(mandantId);
            }
        }

        _amPostfach[verbindungId] = gefunden;
        return gefunden;
    }

    private async Task<PostfachFirma> FirmaAsync(Guid mandantId, CancellationToken cancellationToken)
    {
        if (_firmen.TryGetValue(mandantId, out var bekannt))
        {
            return bekannt;
        }

        var mandant = await context.Mandanten.AsNoTracking().SingleAsync(entry => entry.Id == mandantId, cancellationToken);
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var eigene = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stammdaten = await eigene.Set<MandantStammdaten>().AsNoTracking()
            .Select(entry => new { entry.OfficialName, entry.Uid })
            .FirstOrDefaultAsync(cancellationToken);
        var personen = await eigene.Set<Person>().AsNoTracking()
            .OrderBy(person => person.LastName).ThenBy(person => person.FirstName)
            .Select(person => new { person.FirstName, person.LastName })
            .ToListAsync(cancellationToken);

        string?[] merkmale =
        [
            mandant.Name,
            stammdaten?.OfficialName,
            stammdaten?.Uid,
            .. personen.Select(person => string.IsNullOrWhiteSpace(person.FirstName) ? person.LastName : $"{person.FirstName.Trim()} {person.LastName.Trim()}"),
        ];
        var firma = new PostfachFirma(
            mandantId,
            mandant.Name,
            Art(mandant.Type),
            [.. merkmale.Where(merkmal => !string.IsNullOrWhiteSpace(merkmal)).Select(merkmal => merkmal!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)]);
        _firmen[mandantId] = firma;
        return firma;
    }

    /// <summary>The kind of a Mandant as the pages name it.</summary>
    private static string Art(MandantType type) => type switch
    {
        MandantType.Personengemeinschaft => "Personengemeinschaft",
        MandantType.Einzelunternehmen => "Einzelunternehmen",
        MandantType.Privatperson => "Privatperson",
        _ => type.ToString(),
    };
}
