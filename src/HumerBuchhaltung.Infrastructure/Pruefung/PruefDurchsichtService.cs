using System.Collections.Concurrent;
using System.Diagnostics;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>One review by the language model at a time per Mandant: a second click while one runs is refused, not charged twice.</summary>
internal sealed class PruefDurchsichtSperre
{
    private readonly ConcurrentDictionary<Guid, byte> _laufend = new();

    public bool TryEnter(Guid mandantId) => _laufend.TryAdd(mandantId, 0);

    public void Exit(Guid mandantId) => _laufend.TryRemove(mandantId, out _);

    public bool Laeuft(Guid mandantId) => _laufend.ContainsKey(mandantId);
}

/// <remarks>
/// Uses the model every part of the application gets (<see cref="IAssistentModell"/>): behind the monthly limit of the Mandant,
/// with the tokens recorded under <see cref="PruefDurchsichtFormat.SchemaName"/>. Once the lock is taken, nothing listens to the
/// request any more: a review that was paid for is stored even when the page was closed. The log names the Mandant, the scope,
/// figures and the outcome – never a text of the books, the input or the answer.
/// </remarks>
internal sealed partial class PruefDurchsichtService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    PruefGrundlagenLader lader,
    IAssistentModell modell,
    PruefDurchsichtSperre sperre,
    ILogger<PruefDurchsichtService> logger) : IPruefDurchsichtService
{
    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<PruefungResult<PruefDurchsichtErgebnis>> DurchsehenAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var (anfrage, fehler) = await lader.AnfrageAsync(jahr, zeitraum, cancellationToken);
        if (anfrage is null)
        {
            return PruefungResult<PruefDurchsichtErgebnis>.Invalid(fehler!);
        }

        if (!modell.IsAvailable)
        {
            return Problem(ModellProblem.NichtEingerichtet);
        }

        if (!sperre.TryEnter(mandantId))
        {
            return PruefungResult<PruefDurchsichtErgebnis>.Failed(PruefungFailure.Laeuft);
        }

        try
        {
            return await RunAsync(anfrage.Umfang);
        }
        finally
        {
            sperre.Exit(mandantId);
        }
    }

    /// <summary>The review itself; deliberately without the token of the request.</summary>
    private async Task<PruefungResult<PruefDurchsichtErgebnis>> RunAsync(PruefUmfang umfang)
    {
        var watch = Stopwatch.StartNew();
        var grundlagen = await lader.LadenAsync(umfang, CancellationToken.None);
        var auswahl = PruefDurchsichtRegeln.Auswaehlen(grundlagen, Pruefregeln.Pruefe(grundlagen));
        if (auswahl.Gesamt == 0)
        {
            return PruefungResult<PruefDurchsichtErgebnis>.Ok(new PruefDurchsichtErgebnis("Im gewählten Zeitraum gibt es keine Buchungen zum Durchsehen.", null));
        }

        var antwort = await modell.StrukturiertAsync(
            new StrukturierteAnfrage(PruefDurchsichtFormat.Anweisungen, PruefDurchsichtFormat.Eingabe(auswahl), PruefDurchsichtFormat.SchemaName, PruefDurchsichtFormat.Schema, PruefDurchsichtFormat.MaxAusgabeTokens),
            CancellationToken.None);
        if (antwort.Problem is { } problem)
        {
            LogEnded(logger, MandantId, umfang.Kennung, problem.ToString(), auswahl.Durchgesehen, auswahl.Gesamt, 0, 0, watch.ElapsedMilliseconds);
            return Problem(problem);
        }

        if (PruefDurchsichtFormat.Lesen(antwort.Json) is not { } roh)
        {
            LogEnded(logger, MandantId, umfang.Kennung, "Unreadable", auswahl.Durchgesehen, auswahl.Gesamt, 0, 0, watch.ElapsedMilliseconds);
            return PruefungResult<PruefDurchsichtErgebnis>.Ok(new PruefDurchsichtErgebnis(
                "Die Antwort der KI ließ sich nicht lesen; es wurde nichts übernommen. Bitte in ein paar Minuten noch einmal versuchen.", null));
        }

        var uebernahme = PruefDurchsichtRegeln.Uebernehmen(auswahl, roh);
        var wer = BuchungChecks.Confirm(actors, time);
        var durchsicht = await context.Set<PruefDurchsicht>().SingleOrDefaultAsync(entry => entry.Umfang == umfang.Kennung, CancellationToken.None);
        if (durchsicht is null)
        {
            durchsicht = PruefDurchsicht.Create(Guid.CreateVersion7(), MandantId, umfang.Kennung);
            context.Add(durchsicht);
        }

        durchsicht.Erfassen(wer, PruefDurchsichtRegeln.DatenStand(grundlagen), auswahl.Durchgesehen, auswahl.Gesamt, uebernahme.Vermutungen.Count, PruefDurchsichtFormat.Speichern(uebernahme.Vermutungen));
        try
        {
            await context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // A review of the same scope was stored at the same moment from elsewhere; that one stands.
            context.ChangeTracker.Clear();
            LogEnded(logger, MandantId, umfang.Kennung, "Conflict", auswahl.Durchgesehen, auswahl.Gesamt, uebernahme.Vermutungen.Count, uebernahme.Verworfen, watch.ElapsedMilliseconds);
            return PruefungResult<PruefDurchsichtErgebnis>.Ok(new PruefDurchsichtErgebnis(
                "Gleichzeitig wurde eine andere Durchsicht dieses Zeitraums gespeichert; sie gilt. Bitte die Seite neu laden.", null));
        }

        LogEnded(logger, MandantId, umfang.Kennung, "Stored", auswahl.Durchgesehen, auswahl.Gesamt, uebernahme.Vermutungen.Count, uebernahme.Verworfen, watch.ElapsedMilliseconds);
        var name = await context.Set<AppUser>().AsNoTracking().Where(user => user.Id == wer.UserId).Select(user => user.DisplayName).SingleOrDefaultAsync(CancellationToken.None);
        return PruefungResult<PruefDurchsichtErgebnis>.Ok(new PruefDurchsichtErgebnis(
            null,
            new PruefDurchsichtLetzte(durchsicht.DurchgesehenAm, name, durchsicht.Durchgesehen, durchsicht.Gesamt, durchsicht.Anzahl, false)));
    }

    private static PruefungResult<PruefDurchsichtErgebnis> Problem(ModellProblem problem) =>
        PruefungResult<PruefDurchsichtErgebnis>.Ok(new PruefDurchsichtErgebnis(Satz(problem), null));

    /// <summary>The calm sentence when the review gave nothing; the fixed rules are untouched by it.</summary>
    internal static string Satz(ModellProblem problem) => problem switch
    {
        ModellProblem.NichtEingerichtet => "Die KI-Durchsicht ist nicht eingerichtet. Die festen Regeln prüfen wie gewohnt.",
        ModellProblem.LimitErreicht => "Das Monatslimit für die KI ist erreicht; die Durchsicht ging nicht an das Sprachmodell. Im nächsten Monat geht es wieder; die festen Regeln prüfen wie gewohnt.",
        ModellProblem.Ausgelastet => "Das Sprachmodell ist gerade ausgelastet. Bitte in einer Minute noch einmal versuchen.",
        ModellProblem.Abgelehnt => "Das Sprachmodell hat die Anfrage abgelehnt. Bitte der Verwaltung Bescheid geben.",
        ModellProblem.Gefiltert => "Der Inhaltsfilter des Sprachmodells hat die Durchsicht zurückgehalten. Die festen Regeln sind davon nicht berührt.",
        ModellProblem.ZuLang => "Die Antwort der KI wurde zu lang. Bitte einen kürzeren Zeitraum durchsehen lassen, etwa ein Quartal.",
        _ => "Das Sprachmodell antwortet gerade nicht oder hat zu lange gebraucht. Bitte in ein paar Minuten noch einmal versuchen.",
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Review by the language model for Mandant {MandantId}, scope {Umfang}, ended with {Outcome}: {Durchgesehen} of {Gesamt} Buchungen sent, {Vermutungen} conjectures taken over, {Verworfen} dropped, {ElapsedMs} ms.")]
    private static partial void LogEnded(ILogger logger, Guid mandantId, string umfang, string outcome, int durchgesehen, int gesamt, int vermutungen, int verworfen, long elapsedMs);
}
