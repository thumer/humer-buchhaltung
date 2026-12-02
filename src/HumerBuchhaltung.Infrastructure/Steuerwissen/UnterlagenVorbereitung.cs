using System.Diagnostics;
using System.Threading.Channels;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <summary>The Unterlagen waiting for their vectors: the Mandant (none for a general one) and the ID.</summary>
internal sealed class UnterlagenWarteschlange
{
    private readonly Channel<(Guid? MandantId, Guid UnterlageId)> _kanal = Channel.CreateUnbounded<(Guid?, Guid)>();

    public void Einreihen(Guid? mandantId, Guid unterlageId) => _kanal.Writer.TryWrite((mandantId, unterlageId));

    public IAsyncEnumerable<(Guid? MandantId, Guid UnterlageId)> LesenAsync(CancellationToken cancellationToken) => _kanal.Reader.ReadAllAsync(cancellationToken);

    /// <summary>One preparation at a time in this process, so that a Unterlage prepared directly (demo) and from the queue is embedded once.</summary>
    public SemaphoreSlim Sperre { get; } = new(1, 1);
}

/// <summary>
/// Makes the vectors of Unterlagen in the background, one at a time, each in a scope of its own: for a Unterlage of a Mandant
/// with that Mandant open (its use counts there), for a general one without (the general limit). The queue lives in memory;
/// at the start every version that is not replaced and still waits – or has a vector of another length than set – is put
/// in it again, so that a restart leaves nothing „wird vorbereitet“ for good.
/// </summary>
internal sealed partial class UnterlagenVorbereitung(
    UnterlagenWarteschlange warteschlange,
    IServiceScopeFactory scopeFactory,
    IOptions<AssistentOptions> options,
    ILogger<UnterlagenVorbereitung> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WiederEinreihenAsync(stoppingToken);
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
            when (!stoppingToken.IsCancellationRequested)
        {
            // The database may not be there yet; then what waits is prepared when someone starts it again.
            LogRequeueFailed(logger, exception.GetType().Name);
        }

        try
        {
            await foreach (var (mandantId, unterlageId) in warteschlange.LesenAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    if (mandantId is { } mandant)
                    {
                        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant);
                    }

                    await scope.ServiceProvider.GetRequiredService<UnterlagenEinbettung>().VorbereitenAsync(mandantId is not null, unterlageId, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // Nothing may end the loop or the application: the Unterlage stays where it was and can be prepared again.
                    LogFailed(logger, unterlageId, exception.GetType().Name);
                }
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: a save cut off by the cancellation comes as a database error, not as a cancellation; what was not
            // finished waits and is put into the queue again at the next start.
        }
    }

    /// <summary>
    /// Puts the versions that wait into the queue again: the general ones without a Mandant, then those of each Mandant with
    /// that Mandant open – the filter of the Mandant stays as everywhere, nothing is read past it.
    /// </summary>
    private async Task WiederEinreihenAsync(CancellationToken cancellationToken)
    {
        var laenge = options.Value.EmbeddingDimensionen * sizeof(float);
        List<Guid> mandanten;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var id in await context.Set<Unterlage>()
                .Where(unterlage => (unterlage.ErsetztDurchId == null
                    && (unterlage.Vorbereitung == UnterlageVorbereitung.Wartet
                        || context.Set<UnterlageAbschnitt>().Any(abschnitt => abschnitt.UnterlageId == unterlage.Id && abschnitt.Einbettung != null && abschnitt.Einbettung.Length != laenge)))
                    || unterlage.Texterkennung == UnterlageTexterkennung.Wartet)
                .Select(unterlage => unterlage.Id)
                .ToListAsync(cancellationToken))
            {
                warteschlange.Einreihen(null, id);
                LogRequeued(logger, id);
            }

            mandanten = await context.Mandanten.Select(mandant => mandant.Id).ToListAsync(cancellationToken);
        }

        foreach (var mandant in mandanten)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandant);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var id in await context.Set<MandantUnterlage>()
                .Where(unterlage => (unterlage.ErsetztDurchId == null
                    && (unterlage.Vorbereitung == UnterlageVorbereitung.Wartet
                        || context.Set<MandantUnterlageAbschnitt>().Any(abschnitt => abschnitt.UnterlageId == unterlage.Id && abschnitt.Einbettung != null && abschnitt.Einbettung.Length != laenge)))
                    || unterlage.Texterkennung == UnterlageTexterkennung.Wartet)
                .Select(unterlage => unterlage.Id)
                .ToListAsync(cancellationToken))
            {
                warteschlange.Einreihen(mandant, id);
                LogRequeued(logger, id);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Preparing Unterlage {UnterlageId} failed with {ExceptionType}; it is searched by words and can be prepared again.")]
    private static partial void LogFailed(ILogger logger, Guid unterlageId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} put into the queue again at the start.")]
    private static partial void LogRequeued(ILogger logger, Guid unterlageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Unterlagen that wait could not be put into the queue again at the start ({ExceptionType}).")]
    private static partial void LogRequeueFailed(ILogger logger, string exceptionType);
}

/// <summary>
/// Makes the missing vectors of one Unterlage through the metered model, in batches, saving after each, and records how far
/// it got: ready by meaning, ready by words (no model set up), or failed (limit, service) – then it can be repeated. A vector
/// of another length than set (<see cref="AssistentOptions.EmbeddingDimensionen"/>, changed or from another model) counts as
/// missing and is made again; the service giving one is a failure, nothing of it is stored.
/// </summary>
internal sealed partial class UnterlagenEinbettung(
    AppDbContext context,
    IAssistentModell modell,
    UnterlagenWarteschlange warteschlange,
    IOptions<AssistentOptions> options,
    TimeProvider time,
    ILogger<UnterlagenEinbettung> logger,
    Texterkennung.UnterlagenTexterkennung texterkennung)
{
    /// <summary>
    /// Sections per request: far below the limits of the service (2,048 inputs, 300,000 tokens), and at most about 6,400
    /// tokens, so that several requests fit into the tokens per minute of the deployment.
    /// </summary>
    private const int JeAufruf = 16;

    /// <summary>How often a request refused as busy (429) is tried again, a minute apart, before the preparation fails.</summary>
    private const int MaxWarten = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    public async Task VorbereitenAsync(bool mandant, Guid unterlageId, CancellationToken cancellationToken)
    {
        await warteschlange.Sperre.WaitAsync(cancellationToken);
        try
        {
            await VorbereitenGesperrtAsync(mandant, unterlageId, cancellationToken);
        }
        finally
        {
            warteschlange.Sperre.Release();
        }
    }

    private async Task VorbereitenGesperrtAsync(bool mandant, Guid unterlageId, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        UnterlageFassung? unterlage = mandant
            ? await context.Set<MandantUnterlage>().SingleOrDefaultAsync(entry => entry.Id == unterlageId, cancellationToken)
            : await context.Set<Unterlage>().SingleOrDefaultAsync(entry => entry.Id == unterlageId, cancellationToken);
        if (unterlage is null)
        {
            return;
        }

        // A scan first gets its text in sections; without it there is nothing to prepare, and a failure stays visible.
        if (unterlage.Texterkennung == UnterlageTexterkennung.Wartet && !await texterkennung.ErkennenAsync(unterlage, cancellationToken))
        {
            return;
        }

        if (unterlage.Texterkennung == UnterlageTexterkennung.Fehlgeschlagen)
        {
            return;
        }

        var dimensionen = options.Value.EmbeddingDimensionen;
        var laenge = dimensionen * sizeof(float);
        List<UnterlagenAbschnitt> offen = mandant
            ? [.. await context.Set<MandantUnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == unterlageId && (abschnitt.Einbettung == null || abschnitt.Einbettung.Length != laenge)).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)]
            : [.. await context.Set<UnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == unterlageId && (abschnitt.Einbettung == null || abschnitt.Einbettung.Length != laenge)).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)];

        ModellProblem? problem = null;
        foreach (var teil in offen.Chunk(JeAufruf))
        {
            var anfrage = new EinbettungsAnfrage(SteuerwissenService.Zweck, [.. teil.Select(Eingabe)]);
            var antwort = await modell.EinbettenAsync(anfrage, cancellationToken);

            // A long Unterlage can reach the tokens per minute of the deployment; in the background there is time to wait.
            for (var warten = 1; antwort.Problem == ModellProblem.Ausgelastet && warten <= MaxWarten; warten++)
            {
                await Task.Delay(Pause, time, cancellationToken);
                antwort = await modell.EinbettenAsync(anfrage, cancellationToken);
            }

            if (antwort.Vektoren is not { } vektoren || vektoren.Count != teil.Length)
            {
                problem = antwort.Problem ?? ModellProblem.NichtErreichbar;
                break;
            }

            if (vektoren.Any(vektor => vektor.Length != dimensionen))
            {
                // The deployment ignored the length asked for: an administrator has to look at the settings.
                LogWrongLength(logger, unterlageId, vektoren[0].Length, dimensionen);
                problem = ModellProblem.Abgelehnt;
                break;
            }

            for (var i = 0; i < teil.Length; i++)
            {
                teil[i].Einbetten(SuchRegeln.AlsBytes(vektoren[i]));
            }

            if (!await GespeichertAsync(mandant, unterlageId, cancellationToken))
            {
                return;
            }
        }

        // Without a model there are no vectors, and that is no failure: the search goes by words.
        var eingebettet = problem is null;
        unterlage.Vorbereitet(eingebettet, problem is not null and not ModellProblem.NichtEingerichtet, time.GetUtcNow());
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (await GeloeschtAsync(mandant, unterlageId, cancellationToken))
            {
                return;
            }

            // Changed by a person meanwhile (title, active): the state is set on the newer version.
            await context.Entry(unterlage).ReloadAsync(cancellationToken);
            unterlage.Vorbereitet(eingebettet, problem is not null and not ModellProblem.NichtEingerichtet, time.GetUtcNow());
            await context.SaveChangesAsync(cancellationToken);
        }

        LogPrepared(logger, unterlageId, offen.Count, problem?.ToString() ?? "Embedded", watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Saves the vectors made so far; false when the Unterlage was deleted for good meanwhile (its sections are gone, so the
    /// save changes nothing): then there is nothing left to prepare, and that is no failure.
    /// </summary>
    private async Task<bool> GespeichertAsync(bool mandant, Guid unterlageId, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            if (await GeloeschtAsync(mandant, unterlageId, cancellationToken))
            {
                return false;
            }

            throw;
        }
    }

    /// <summary>Whether the Unterlage is no longer there – deleted for good while it was being prepared; noted in the log.</summary>
    private async Task<bool> GeloeschtAsync(bool mandant, Guid unterlageId, CancellationToken cancellationToken)
    {
        var da = mandant
            ? await context.Set<MandantUnterlage>().AsNoTracking().AnyAsync(entry => entry.Id == unterlageId, cancellationToken)
            : await context.Set<Unterlage>().AsNoTracking().AnyAsync(entry => entry.Id == unterlageId, cancellationToken);
        if (!da)
        {
            context.ChangeTracker.Clear();
            LogGone(logger, unterlageId);
        }

        return !da;
    }

    /// <summary>What a section is embedded as: its heading with its text, so that a heading helps to find what stands under it.</summary>
    private static string Eingabe(UnterlagenAbschnitt abschnitt) =>
        abschnitt.Ueberschrift is { Length: > 0 } ueberschrift ? $"{ueberschrift}\n{abschnitt.Text}" : abschnitt.Text;

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} prepared: {Sections} sections, outcome {Outcome}, {ElapsedMs} ms.")]
    private static partial void LogPrepared(ILogger logger, Guid unterlageId, int sections, string outcome, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Preparing Unterlage {UnterlageId}: the service gave vectors of length {Length} instead of {Expected}; nothing is stored.")]
    private static partial void LogWrongLength(ILogger logger, Guid unterlageId, int length, int expected);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} was deleted while it was being prepared; nothing left to prepare.")]
    private static partial void LogGone(ILogger logger, Guid unterlageId);
}
