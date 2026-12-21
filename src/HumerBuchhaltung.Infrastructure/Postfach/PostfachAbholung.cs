using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Fetches the folders of every Mandant in the background, every <see cref="PostfachOptions.AbholenAlleMinuten"/> minutes
/// (0: never; the first run a minute after the start), and lets the recognition read what was fetched. A Mandant whose fetch
/// took over a Beleg asks for its recognition at once (<see cref="PostfachImportAnstoesse"/>), so that „Jetzt abholen“ does
/// not wait for it.
/// </summary>
/// <remarks>
/// One thing at a time, each Mandant in a unit of work of its own with only that Mandant open; nobody is signed in there, so
/// the change log names the system. Nothing may end the loop or the application: a failure is logged with the Mandant and
/// the kind of error, and the next run tries again.
/// </remarks>
internal sealed partial class PostfachAbholung(
    PostfachImportAnstoesse anstoesse,
    IServiceScopeFactory scopes,
    IOptions<PostfachOptions> options,
    TimeProvider time,
    ILogger<PostfachAbholung> logger) : BackgroundService
{
    /// <summary>How long after the start the first run waits, so that the start itself is not slowed.</summary>
    internal static readonly TimeSpan ErsterLauf = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minuten = options.Value.AbholenAlleMinuten;
        DateTimeOffset? faellig = minuten > 0 ? time.GetUtcNow() + ErsterLauf : null;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (faellig is { } wann && wann <= time.GetUtcNow())
                {
                    await AlleAsync(stoppingToken);
                    faellig = time.GetUtcNow() + TimeSpan.FromMinutes(minuten);
                }

                await WartenAsync(faellig, stoppingToken);
                var angestossen = new HashSet<Guid>();
                while (anstoesse.TryLesen(out var mandantId))
                {
                    angestossen.Add(mandantId);
                }

                foreach (var mandantId in angestossen)
                {
                    await MandantAsync(mandantId, abholen: false, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: what was not read waits for the next start.
        }
    }

    /// <summary>Until a Mandant asks for its recognition, or the next run is due.</summary>
    private async Task WartenAsync(DateTimeOffset? faellig, CancellationToken stoppingToken)
    {
        if (faellig is not { } wann)
        {
            await anstoesse.WartenAsync(stoppingToken);
            return;
        }

        var bis = wann - time.GetUtcNow();
        if (bis <= TimeSpan.Zero)
        {
            return;
        }

        using var uhr = new CancellationTokenSource(bis, time);
        using var beides = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, uhr.Token);
        try
        {
            await anstoesse.WartenAsync(beides.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // The run is due.
        }
    }

    /// <summary>Every Mandant in turn: the list of Mandanten belongs to none of them and is read without one open.</summary>
    /// <remarks>
    /// While no mailbox was ever connected, no Mandant can have a folder or a Beleg waiting for its recognition: the run
    /// then costs one query and opens no Mandant.
    /// </remarks>
    internal async Task AlleAsync(CancellationToken cancellationToken)
    {
        List<Guid> mandanten;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (!await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<PostfachVerbindung>().AnyAsync(cancellationToken))
            {
                return;
            }

            mandanten = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Mandanten.AsNoTracking()
                .OrderBy(mandant => mandant.Id)
                .Select(mandant => mandant.Id)
                .ToListAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogListFailed(logger, exception.GetType().Name);
            return;
        }

        foreach (var mandantId in mandanten)
        {
            await MandantAsync(mandantId, abholen: true, cancellationToken);
        }
    }

    /// <summary>Fetches (when asked) and lets the recognition read for one Mandant; a Mandant without a folder costs one query.</summary>
    private async Task MandantAsync(Guid mandantId, bool abholen, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            provider.GetRequiredService<MandantScope>().Open(mandantId);
            var context = provider.GetRequiredService<AppDbContext>();
            // A Mandant with a folder of its own or one that takes part in a shared folder.
            if (abholen
                && (await context.Set<PostfachOrdner>().AnyAsync(ordner => ordner.GeloestAm == null, cancellationToken)
                    || await context.Set<PostfachSammelordner>().AnyAsync(sammelordner => sammelordner.GeloestAm == null && sammelordner.Mandanten.Any(teilnehmer => teilnehmer.MandantId == mandantId), cancellationToken)))
            {
                var ergebnis = await provider.GetRequiredService<IPostfachImportService>().AbholenAsync(cancellationToken);
                if (ergebnis.Failure is { } failure)
                {
                    LogNotFetched(logger, mandantId, failure.ToString());
                }
            }

            if (await context.Set<PostfachAnhang>().AnyAsync(anhang => anhang.Erkennung == PostfachErkennung.Ausstehend, cancellationToken))
            {
                await provider.GetRequiredService<IPostfachImportService>().ErkennungenNachholenAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, mandantId, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach of Mandant {MandantId} was not fetched in the background: {Failure}.")]
    private static partial void LogNotFetched(ILogger logger, Guid mandantId, string failure);

    [LoggerMessage(Level = LogLevel.Error, Message = "Postfach of Mandant {MandantId} failed in the background with {ExceptionType}; the next run tries again.")]
    private static partial void LogFailed(ILogger logger, Guid mandantId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Mandanten could not be listed for fetching the Postfach ({ExceptionType}); the next run tries again.")]
    private static partial void LogListFailed(ILogger logger, string exceptionType);
}
