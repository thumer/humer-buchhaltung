using System.Diagnostics;
using System.Threading.Channels;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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
/// with that Mandant open (its use counts there), for a general one without (the general limit). A restart forgets what
/// waited; such a Unterlage stays „wird vorbereitet“ and is searched by words until someone starts the preparation again.
/// </summary>
internal sealed partial class UnterlagenVorbereitung(UnterlagenWarteschlange warteschlange, IServiceScopeFactory scopeFactory, ILogger<UnterlagenVorbereitung> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Preparing Unterlage {UnterlageId} failed with {ExceptionType}; it is searched by words and can be prepared again.")]
    private static partial void LogFailed(ILogger logger, Guid unterlageId, string exceptionType);
}

/// <summary>
/// Makes the missing vectors of one Unterlage through the metered model, in batches, saving after each, and records how far
/// it got: ready by meaning, ready by words (no model set up), or failed (limit, service) – then it can be repeated.
/// </summary>
internal sealed partial class UnterlagenEinbettung(AppDbContext context, IAssistentModell modell, UnterlagenWarteschlange warteschlange, TimeProvider time, ILogger<UnterlagenEinbettung> logger)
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

        List<UnterlagenAbschnitt> offen = mandant
            ? [.. await context.Set<MandantUnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == unterlageId && abschnitt.Einbettung == null).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)]
            : [.. await context.Set<UnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == unterlageId && abschnitt.Einbettung == null).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)];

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

            for (var i = 0; i < teil.Length; i++)
            {
                teil[i].Einbetten(SuchRegeln.AlsBytes(vektoren[i]));
            }

            await context.SaveChangesAsync(cancellationToken);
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
            // Changed by a person meanwhile (title, active): the state is set on the newer version.
            await context.Entry(unterlage).ReloadAsync(cancellationToken);
            unterlage.Vorbereitet(eingebettet, problem is not null and not ModellProblem.NichtEingerichtet, time.GetUtcNow());
            await context.SaveChangesAsync(cancellationToken);
        }

        LogPrepared(logger, unterlageId, offen.Count, problem?.ToString() ?? "Embedded", watch.ElapsedMilliseconds);
    }

    /// <summary>What a section is embedded as: its heading with its text, so that a heading helps to find what stands under it.</summary>
    private static string Eingabe(UnterlagenAbschnitt abschnitt) =>
        abschnitt.Ueberschrift is { Length: > 0 } ueberschrift ? $"{ueberschrift}\n{abschnitt.Text}" : abschnitt.Text;

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} prepared: {Sections} sections, outcome {Outcome}, {ElapsedMs} ms.")]
    private static partial void LogPrepared(ILogger logger, Guid unterlageId, int sections, string outcome, long elapsedMs);
}
