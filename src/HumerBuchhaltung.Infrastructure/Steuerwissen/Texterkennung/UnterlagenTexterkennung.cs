using System.Diagnostics;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Bank;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>
/// The first step of preparing a scanned Unterlage, in the background before its vectors: its file is read by
/// <see cref="ITexterkennung"/>, the pages it was charged are recorded, its text is cut into sections like every text and
/// stored, and it is marked as recognised. Without text (limit, service, nothing read) it is marked as failed with the
/// reason; „Neu vorbereiten“ tries again. A Unterlage deleted meanwhile is skipped without a word.
/// </summary>
/// <remarks>
/// Runs in the scope of the preparation (<see cref="UnterlagenEinbettung"/>), under its lock, with the Mandant of the Unterlage
/// open; the limit of the month is checked once more right before the service is called, because uploads may have used it
/// meanwhile. The log gets IDs, page and section counts and durations – never text.
/// </remarks>
internal sealed partial class UnterlagenTexterkennung(
    AppDbContext context,
    IDocumentStore documents,
    ITexterkennung texterkennung,
    AssistentVerbrauchService verbrauch,
    IOptions<AssistentOptions> options,
    TimeProvider time,
    ILogger<UnterlagenTexterkennung> logger)
{
    /// <summary>
    /// Reads the text of <paramref name="unterlage"/> (tracked by this scope's context) and stores its sections. True when it
    /// has its text now and can be prepared for the search; false when it failed or is gone.
    /// </summary>
    public async Task<bool> ErkennenAsync(UnterlageFassung unterlage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unterlage);
        var watch = Stopwatch.StartNew();
        var mandantId = (unterlage as MandantUnterlage)?.MandantId;
        byte[] inhalt;
        await using (var datei = await documents.OpenReadAsync(unterlage.Datei, cancellationToken))
        {
            if (datei is null)
            {
                // Deleted with its file meanwhile – nothing to say –, or a file missing in the store: a matter for the administrator.
                if (await context.Entry(unterlage).GetDatabaseValuesAsync(cancellationToken) is not null)
                {
                    await GespeichertAsync(unterlage, () => unterlage.TexterkennungFehlgeschlagen(TexterkennungProblem.Abgelehnt, time.GetUtcNow()), cancellationToken);
                    LogFailed(logger, unterlage.Id, "FileMissing", 0, 0, watch.ElapsedMilliseconds);
                }
                else
                {
                    LogGone(logger, unterlage.Id);
                }

                return false;
            }

            using var puffer = new MemoryStream();
            await datei.CopyToAsync(puffer, cancellationToken);
            inhalt = puffer.ToArray();
        }

        var seiten = PdfTextschicht.Lesen(inhalt, cancellationToken, out _)?.Count ?? PdfSeiten.Schaetzen(inhalt);
        var maxSeiten = options.Value.TexterkennungMaxSeiten;
        TexterkennungProblem? problem = null;
        TexterkennungAntwort? antwort = null;
        if (seiten > maxSeiten)
        {
            problem = TexterkennungProblem.ZuVieleSeiten;
        }
        else if (await verbrauch.TexterkennungMonatAsync(mandantId is null, cancellationToken) is var (verbraucht, limit) && verbraucht + Math.Max(seiten, 1) > limit)
        {
            problem = TexterkennungProblem.LimitErreicht;
        }
        else
        {
            antwort = await texterkennung.ErkennenAsync(new TexterkennungEingabe(unterlage.Id, unterlage.MediaType, inhalt, maxSeiten), cancellationToken);

            // Charged is charged, also when nothing came of it.
            await verbrauch.TexterkennungErfassenAsync(mandantId, antwort.BerechneteSeiten);
            problem = antwort.Problem;
        }

        // Once the service was called, what it gave is stored to the end, also when the application is stopping: else it would be read and charged again.
        var speichern = antwort is null ? cancellationToken : CancellationToken.None;
        IReadOnlyList<TextAbschnitt> abschnitte = [];
        if (problem is null)
        {
            abschnitte = UnterlagenText.AusSeiten(antwort!.Seiten);
            problem = abschnitte.Count == 0 ? TexterkennungProblem.KeinText
                : abschnitte.Count > UnterlagenText.MaxAbschnitte ? TexterkennungProblem.ZuUmfangreich
                : null;
        }

        if (problem is { } fehlschlag)
        {
            await GespeichertAsync(unterlage, () => unterlage.TexterkennungFehlgeschlagen(fehlschlag, time.GetUtcNow()), speichern);
            LogFailed(logger, unterlage.Id, fehlschlag.ToString(), seiten, antwort?.BerechneteSeiten ?? 0, watch.ElapsedMilliseconds);
            return false;
        }

        // A Unterlage that waits for its text has no sections; should a run have stored them already, they stay as they are.
        var vorhanden = unterlage is MandantUnterlage
            ? await context.Set<MandantUnterlageAbschnitt>().AnyAsync(abschnitt => abschnitt.UnterlageId == unterlage.Id, speichern)
            : await context.Set<UnterlageAbschnitt>().AnyAsync(abschnitt => abschnitt.UnterlageId == unterlage.Id, speichern);
        IReadOnlyList<TextAbschnitt> neu = vorhanden ? [] : abschnitte;
        if (await GespeichertAsync(unterlage, () => Abschnitte(unterlage, neu), speichern))
        {
            LogRecognised(logger, unterlage.Id, antwort!.Seiten.Count, antwort.BerechneteSeiten, abschnitte.Count, watch.ElapsedMilliseconds);
            return true;
        }

        return false;
    }

    /// <summary>Adds the sections and marks the text as recognised – once, also when the save is repeated.</summary>
    private void Abschnitte(UnterlageFassung unterlage, IReadOnlyList<TextAbschnitt> abschnitte)
    {
        if (context.ChangeTracker.Entries<UnterlagenAbschnitt>().All(entry => entry.State != EntityState.Added))
        {
            if (unterlage is MandantUnterlage eigene)
            {
                context.AddRange(abschnitte.Select((abschnitt, index) => MandantUnterlageAbschnitt.Create(Guid.CreateVersion7(), eigene.MandantId, eigene.Id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }
            else
            {
                context.AddRange(abschnitte.Select((abschnitt, index) => UnterlageAbschnitt.Create(Guid.CreateVersion7(), unterlage.Id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }
        }

        unterlage.TextErkannt();
    }

    /// <summary>
    /// Applies <paramref name="aenderung"/> and saves. Changed by a person meanwhile (title, active): applied again on the
    /// newer version. Deleted meanwhile, or no longer waiting for its text: nothing is saved, and the answer is false.
    /// </summary>
    private async Task<bool> GespeichertAsync(UnterlageFassung unterlage, Action aenderung, CancellationToken cancellationToken)
    {
        for (var versuch = 1; ; versuch++)
        {
            if (unterlage.Texterkennung != UnterlageTexterkennung.Wartet)
            {
                context.ChangeTracker.Clear();
                return false;
            }

            aenderung();
            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateException) when (versuch < 3)
            {
                // A concurrency conflict, or the sections of a Unterlage deleted meanwhile: read it again and decide.
                foreach (var entry in context.ChangeTracker.Entries<UnterlagenAbschnitt>().Where(entry => entry.State == EntityState.Added).ToList())
                {
                    entry.State = EntityState.Detached;
                }

                var eintrag = context.Entry(unterlage);
                if (await eintrag.GetDatabaseValuesAsync(cancellationToken) is null)
                {
                    LogGone(logger, unterlage.Id);
                    context.ChangeTracker.Clear();
                    return false;
                }

                await eintrag.ReloadAsync(cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Text of Unterlage {UnterlageId} recognised: {Pages} pages, {ChargedPages} charged, {Sections} sections, {ElapsedMs} ms.")]
    private static partial void LogRecognised(ILogger logger, Guid unterlageId, int pages, int chargedPages, int sections, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition of Unterlage {UnterlageId} failed with {Problem}: {Pages} pages in the file, {ChargedPages} charged, {ElapsedMs} ms.")]
    private static partial void LogFailed(ILogger logger, Guid unterlageId, string problem, int pages, int chargedPages, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} was deleted during its text recognition; nothing is stored.")]
    private static partial void LogGone(ILogger logger, Guid unterlageId);
}
