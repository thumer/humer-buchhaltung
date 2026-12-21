using System.Diagnostics;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Backup;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself; the connections (which belong to no Mandant) are read
/// only through the folders of this Mandant. A fetch holds <see cref="PostfachImportSperre"/> for the Mandant.
/// </para>
/// <para>
/// A mail is recorded in one save together with its attachments, after their files are stored. A failure in the middle of a
/// mail records nothing of it: the next run fetches it again, and what was stored already is found again by its checksum.
/// The Belege are stored through <see cref="IBelegService"/>, which may clear the tracked state of the shared context; so
/// rows of this service are loaded right before they change and saved at once.
/// </para>
/// <para>
/// Log lines carry the IDs of own rows, counts, durations and short codes of the provider, never a subject, sender, file
/// name, folder, account or identifier of the provider.
/// </para>
/// </remarks>
internal sealed partial class PostfachImportService(
    AppDbContext context,
    MandantScope scope,
    IBelegService belege,
    IBelegerkennungService erkennung,
    IEnumerable<IPostfach> postfaecher,
    IPostfachAnmeldung anmeldung,
    IPostfachImportVorpruefung vorpruefung,
    IMandantAccessService mandanten,
    IServiceScopeFactory scopes,
    IActorProvider actors,
    PostfachImportAnstoesse anstoesse,
    DatabaseConnectionString datenbank,
    IOptions<PostfachOptions> options,
    TimeProvider time,
    ILogger<PostfachImportService> logger) : IPostfachImportService
{
    /// <summary>How many mails „zu klären“ and „zuletzt abgeholt“ show at most.</summary>
    private const int MaxZuKlaeren = 50;
    private const int MaxZuletzt = 20;

    /// <summary>„Abholen ab“ and the month of the limit are days in Austria.</summary>
    internal static readonly TimeZoneInfo Wien =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Vienna", out var vienna) ? vienna
        : TimeZoneInfo.TryFindSystemTimeZoneById("W. Europe Standard Time", out var westEurope) ? westEurope
        : TimeZoneInfo.Utc;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    private PostfachOptions Einstellungen => options.Value;

    // --- Overview ---------------------------------------------------------------------------------------------------------

    public async Task<PostfachUebersicht> UebersichtAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        var ordner = await context.Set<PostfachOrdner>().AsNoTracking()
            .Where(entry => entry.GeloestAm == null)
            .OrderBy(entry => entry.Pfad).ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);
        var verbindungIds = ordner.Select(entry => entry.VerbindungId).Distinct().ToList();
        var verbindungen = await context.Set<PostfachVerbindung>().AsNoTracking()
            .Where(verbindung => verbindungIds.Contains(verbindung.Id))
            .ToDictionaryAsync(verbindung => verbindung.Id, cancellationToken);

        var stand = ordner.Select(entry =>
        {
            var verbindung = verbindungen[entry.VerbindungId];
            var hinweis = !verbindung.IstVerbunden ? PostfachTexte.NeuVerbinden
                : entry.LetzterFehler is not null ? PostfachTexte.OrdnerNichtLesbar
                : verbindung.LetzterFehler is not null ? PostfachTexte.NichtErreicht
                : null;
            return new PostfachOrdnerStand(entry.Id, verbindung.Konto, entry.Pfad, entry.AbholenAb, entry.LetzterAbrufAm, hinweis);
        }).ToList();

        var zuKlaeren = await context.Set<PostfachNachricht>().AsNoTracking()
            .Where(nachricht => nachricht.ErledigtAm == null
                && (!context.Set<PostfachAnhang>().Any(anhang => anhang.NachrichtId == nachricht.Id)
                    || context.Set<PostfachAnhang>().Any(anhang => anhang.NachrichtId == nachricht.Id
                        && (anhang.Ergebnis == PostfachAnhangErgebnis.KeinBeleg
                            || anhang.Ergebnis == PostfachAnhangErgebnis.NichtUnterstuetzt
                            || anhang.Ergebnis == PostfachAnhangErgebnis.ZuGross
                            || anhang.Ergebnis == PostfachAnhangErgebnis.ZuViele
                            || anhang.Ergebnis == PostfachAnhangErgebnis.NichtLesbar))))
            .OrderBy(nachricht => nachricht.EmpfangenAm).ThenBy(nachricht => nachricht.Id)
            .Take(MaxZuKlaeren)
            .ToListAsync(cancellationToken);
        var zuletzt = await context.Set<PostfachNachricht>().AsNoTracking()
            .OrderByDescending(nachricht => nachricht.AbgeholtAm).ThenByDescending(nachricht => nachricht.EmpfangenAm).ThenByDescending(nachricht => nachricht.Id)
            .Take(MaxZuletzt)
            .ToListAsync(cancellationToken);
        var views = await ViewsAsync([.. zuKlaeren.Concat(zuletzt).DistinctBy(nachricht => nachricht.Id)], cancellationToken);

        var ausstehend = await context.Set<PostfachAnhang>().CountAsync(anhang => anhang.Erkennung == PostfachErkennung.Ausstehend, cancellationToken);
        var hinweis = verbindungen.Values.Any(verbindung => !verbindung.IstVerbunden) ? PostfachTexte.NeuVerbinden
            : ausstehend > 0 && await GelesenImMonatAsync(cancellationToken) >= Einstellungen.MonatslimitErkennungen ? PostfachTexte.Monatslimit(Einstellungen.MonatslimitErkennungen)
            : null;
        return new PostfachUebersicht(
            ordner.Count > 0,
            stand,
            [.. zuKlaeren.Select(nachricht => views[nachricht.Id])],
            [.. zuletzt.Select(nachricht => views[nachricht.Id])],
            ausstehend,
            hinweis);
    }

    // --- Fetching -----------------------------------------------------------------------------------------------------------

    /// <summary>What one fetch found so far, over all folders of the Mandant.</summary>
    private sealed class Lauf
    {
        public int Nachrichten { get; set; }

        public int Belege { get; set; }

        public int NichtUebernommen { get; set; }

        public int OrdnerGelesen { get; set; }

        public bool Weitere { get; set; }

        public bool Gestoert { get; set; }

        public bool NichtErreichbar { get; set; }

        public bool OrdnerFehler { get; set; }
    }

    /// <summary>A problem of the mailbox that ends the reading of a folder; nothing of the current mail is recorded.</summary>
    private sealed record Abbruch(PostfachProblem Problem, string? Code);

    /// <summary>What became of an attachment that was loaded.</summary>
    private sealed record Geladen(PostfachAnhangErgebnis Ergebnis, PostfachBelegArt? Art, Guid? BelegId);

    public async Task<PostfachImportResult<PostfachAbholErgebnis>> AbholenAsync(CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var ordnerIds = await context.Set<PostfachOrdner>().AsNoTracking()
            .Where(entry => entry.GeloestAm == null)
            .OrderBy(entry => entry.ZugeordnetAm).ThenBy(entry => entry.Id)
            .Select(entry => entry.Id)
            .ToListAsync(cancellationToken);
        if (ordnerIds.Count == 0)
        {
            return PostfachImportResult<PostfachAbholErgebnis>.Failed(PostfachImportFailure.KeinOrdner);
        }

        await using var sperre = await PostfachImportSperre.TryAsync(datenbank, mandantId, cancellationToken);
        if (sperre is null)
        {
            return PostfachImportResult<PostfachAbholErgebnis>.Failed(PostfachImportFailure.LaeuftGerade);
        }

        var watch = Stopwatch.StartNew();
        var lauf = new Lauf();
        foreach (var ordnerId in ordnerIds)
        {
            await OrdnerAbholenAsync(mandantId, ordnerId, lauf, cancellationToken);
        }

        if (lauf.Belege > 0)
        {
            anstoesse.Erkennungen(mandantId);
        }

        LogFetched(logger, mandantId, ordnerIds.Count, lauf.OrdnerGelesen, lauf.Nachrichten, lauf.Belege, lauf.NichtUebernommen, watch.ElapsedMilliseconds);

        // Nothing could be read at all: the reason, so that „Jetzt abholen“ does not claim there was nothing new.
        if (lauf.OrdnerGelesen == 0 && lauf.Nachrichten == 0)
        {
            if (lauf.Gestoert)
            {
                return PostfachImportResult<PostfachAbholErgebnis>.Failed(PostfachImportFailure.PostfachGestoert);
            }

            if (lauf.NichtErreichbar)
            {
                return PostfachImportResult<PostfachAbholErgebnis>.Failed(PostfachImportFailure.NichtErreichbar);
            }
        }

        var hinweise = new List<string>();
        if (lauf.Gestoert)
        {
            hinweise.Add(PostfachTexte.NeuVerbinden);
        }

        if (lauf.OrdnerFehler)
        {
            hinweise.Add(PostfachTexte.OrdnerNichtLesbar);
        }

        if (lauf.NichtErreichbar)
        {
            hinweise.Add(PostfachTexte.NichtErreicht);
        }

        if (lauf.Weitere)
        {
            hinweise.Add(PostfachTexte.Weitere);
        }

        return PostfachImportResult<PostfachAbholErgebnis>.Ok(new PostfachAbholErgebnis(
            lauf.Nachrichten,
            lauf.Belege,
            lauf.NichtUebernommen,
            lauf.Weitere,
            PostfachTexte.Abgeholt(lauf.Nachrichten, lauf.Belege, lauf.NichtUebernommen),
            hinweise.Count == 0 ? null : string.Join(" ", hinweise)));
    }

    /// <summary>Reads the new mails of one folder, as far as the mailbox answers; a problem ends this folder, not the run.</summary>
    private async Task OrdnerAbholenAsync(Guid mandantId, Guid ordnerId, Lauf lauf, CancellationToken cancellationToken)
    {
        var ordner = await context.Set<PostfachOrdner>().AsNoTracking().SingleAsync(entry => entry.Id == ordnerId, cancellationToken);
        var verbindung = await context.Set<PostfachVerbindung>().AsNoTracking().SingleAsync(entry => entry.Id == ordner.VerbindungId, cancellationToken);
        if (!verbindung.IstVerbunden)
        {
            lauf.Gestoert = true;
            return;
        }

        var (postfach, zugriff, problem) = await OeffnenAsync(verbindung, cancellationToken);
        if (problem is not null)
        {
            await ProblemAsync(lauf, verbindung.Id, ordner.Id, problem, ordnerEbene: false, cancellationToken);
            return;
        }

        var liste = await postfach!.NachrichtenAsync(zugriff!, ordner.OrdnerKennung, PostfachAnhangRegeln.Ab(ordner.AbholenAb, Wien), Einstellungen.MaxNachrichtenJeOrdner, cancellationToken);
        if (liste.Wert is not { } kennungen)
        {
            await ProblemAsync(lauf, verbindung.Id, ordner.Id, new Abbruch(liste.Problem!.Value, liste.Fehlercode), ordnerEbene: true, cancellationToken);
            return;
        }

        var bekannt = (await context.Set<PostfachNachricht>().AsNoTracking()
            .Where(nachricht => nachricht.OrdnerId == ordner.Id)
            .Select(nachricht => nachricht.NachrichtKennung)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var neu = kennungen
            .Where(kennung => PostfachAnhangRegeln.KennungPasst(kennung, PostfachNachricht.NachrichtKennungMaxLength) && !bekannt.Contains(kennung))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (neu.Count > Einstellungen.MaxNachrichtenJeLauf)
        {
            lauf.Weitere = true;
        }

        foreach (var kennung in neu.Take(Einstellungen.MaxNachrichtenJeLauf))
        {
            if (await NachrichtAbholenAsync(mandantId, ordner.Id, postfach, zugriff!, kennung, lauf, cancellationToken) is { } abbruch)
            {
                await ProblemAsync(lauf, verbindung.Id, ordner.Id, abbruch, ordnerEbene: false, cancellationToken);
                return;
            }
        }

        var jetzt = time.GetUtcNow();
        await AendernAsync<PostfachOrdner>(ordner.Id, entry => entry.Abgerufen(jetzt), cancellationToken);
        await AendernAsync<PostfachVerbindung>(verbindung.Id, entry => entry.Erfolg(jetzt), cancellationToken);
        lauf.OrdnerGelesen++;
    }

    /// <summary>The mailbox of a connection with short-lived access to it, or why there is none.</summary>
    private async Task<(IPostfach? Postfach, PostfachZugriff? Zugriff, Abbruch? Problem)> OeffnenAsync(PostfachVerbindung verbindung, CancellationToken cancellationToken)
    {
        var postfach = postfaecher.FirstOrDefault(candidate => candidate.Anbieter == verbindung.Anbieter);
        if (postfach is null)
        {
            return (null, null, new Abbruch(PostfachProblem.NichtEingerichtet, null));
        }

        PostfachAntwort<PostfachZugriff> zugriff;
        try
        {
            zugriff = await anmeldung.ZugriffAsync(verbindung.Id, verbindung.Anbieter, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            return (null, null, new Abbruch(PostfachProblem.Voruebergehend, PostfachFehlercode.Kurz(exception.Code)));
        }

        return zugriff.Wert is { } wert ? (postfach, wert, null) : (null, null, new Abbruch(zugriff.Problem!.Value, zugriff.Fehlercode));
    }

    /// <summary>
    /// Records a problem where it belongs: a consent that no longer holds disturbs the connection until it is connected again;
    /// a folder that is gone or refused is the folder's; everything else is a passing error of the connection.
    /// </summary>
    private async Task ProblemAsync(Lauf lauf, Guid verbindungId, Guid ordnerId, Abbruch abbruch, bool ordnerEbene, CancellationToken cancellationToken)
    {
        var code = abbruch.Code ?? abbruch.Problem.ToString();
        var jetzt = time.GetUtcNow();
        switch (abbruch.Problem)
        {
            case PostfachProblem.AnmeldungUngueltig:
                await AendernAsync<PostfachVerbindung>(verbindungId, verbindung => verbindung.Stoeren(code, jetzt), cancellationToken);
                lauf.Gestoert = true;
                LogConnectionDisturbed(logger, verbindungId, code);
                break;
            case PostfachProblem.NichtGefunden or PostfachProblem.Abgelehnt when ordnerEbene:
                await AendernAsync<PostfachOrdner>(ordnerId, ordner => ordner.Fehler(code), cancellationToken);
                lauf.OrdnerFehler = true;
                LogFolderFailed(logger, ordnerId, abbruch.Problem.ToString(), code);
                break;
            default:
                await AendernAsync<PostfachVerbindung>(verbindungId, verbindung => verbindung.Fehler(code, jetzt), cancellationToken);
                lauf.NichtErreichbar = true;
                LogConnectionFailed(logger, verbindungId, ordnerId, abbruch.Problem.ToString(), code);
                break;
        }
    }

    /// <summary>
    /// Fetches one mail and stores what of it becomes a Beleg, then records the mail with all its attachments in one save.
    /// Answers the problem that ended it; then nothing of it is recorded.
    /// </summary>
    private async Task<Abbruch?> NachrichtAbholenAsync(Guid mandantId, Guid ordnerId, IPostfach postfach, PostfachZugriff zugriff, string kennung, Lauf lauf, CancellationToken cancellationToken)
    {
        var antwort = await postfach.NachrichtAsync(zugriff, kennung, cancellationToken);
        if (antwort.Wert is not { } inhalt)
        {
            if (antwort.Problem == PostfachProblem.NichtGefunden)
            {
                // Gone between listing and reading (deleted or moved by its owner): nothing to record.
                LogMailGone(logger, ordnerId);
                return null;
            }

            return new Abbruch(antwort.Problem!.Value, antwort.Fehlercode);
        }

        var nachrichtId = Guid.CreateVersion7();
        var zeilen = new List<PostfachAnhang>();
        var belegeDieserNachricht = new HashSet<Guid>();
        foreach (var auswahl in PostfachAnhangRegeln.Waehlen(inhalt.Anhaenge, Einstellungen.MaxAnhaengeJeNachricht, BelegFiles.MaxBytes))
        {
            Geladen ergebnis;
            if (auswahl.Ergebnis is { } vorab)
            {
                ergebnis = new Geladen(vorab, null, null);
            }
            else
            {
                var (geladen, abbruch) = await AnhangLadenAsync(postfach, zugriff, kennung, auswahl.Eintrag, inhalt, belegeDieserNachricht, cancellationToken);
                if (abbruch is not null)
                {
                    return abbruch;
                }

                ergebnis = geladen!;
            }

            if (ergebnis.BelegId is { } belegId)
            {
                belegeDieserNachricht.Add(belegId);
            }

            zeilen.Add(PostfachAnhang.Create(
                Guid.CreateVersion7(), mandantId, nachrichtId, auswahl.Nr, auswahl.Eintrag.Kennung, auswahl.Eintrag.Dateiname, auswahl.Eintrag.Groesse, ergebnis.Ergebnis, ergebnis.Art, ergebnis.BelegId));
        }

        context.Add(PostfachNachricht.Create(nachrichtId, mandantId, ordnerId, kennung, inhalt.EmpfangenAm, inhalt.Absender, inhalt.Betreff, time.GetUtcNow()));
        context.AddRange(zeilen);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            context.ChangeTracker.Clear();
            throw;
        }

        context.ChangeTracker.Clear();
        lauf.Nachrichten++;
        lauf.Belege += zeilen.Count(zeile => zeile.Ergebnis == PostfachAnhangErgebnis.Uebernommen);
        lauf.NichtUebernommen += zeilen.Count(zeile => PostfachAnhangRegeln.ZuKlaeren(zeile.Ergebnis));
        return null;
    }

    /// <summary>Loads one attachment and lets the Beleg path decide on it; a problem of the mailbox ends the mail.</summary>
    private async Task<(Geladen? Geladen, Abbruch? Abbruch)> AnhangLadenAsync(
        IPostfach postfach,
        PostfachZugriff zugriff,
        string nachrichtKennung,
        PostfachAnhangEintrag eintrag,
        PostfachNachrichtInhalt nachricht,
        IReadOnlySet<Guid> belegeDieserNachricht,
        CancellationToken cancellationToken)
    {
        var geoeffnet = await postfach.AnhangOeffnenAsync(zugriff, nachrichtKennung, eintrag.Kennung, BelegFiles.MaxBytes, cancellationToken);
        if (geoeffnet.Wert is not { } inhalt)
        {
            return geoeffnet.Problem switch
            {
                PostfachProblem.NichtGefunden => (new Geladen(PostfachAnhangErgebnis.NichtLesbar, null, null), null),

                // The mailbox refuses an attachment once it turns out longer than asked for (IPostfach.AnhangOeffnenAsync).
                PostfachProblem.Abgelehnt => (new Geladen(PostfachAnhangErgebnis.ZuGross, null, null), null),
                _ => (null, new Abbruch(geoeffnet.Problem!.Value, geoeffnet.Fehlercode)),
            };
        }

        await using (inhalt)
        {
            try
            {
                return (await AblegenAsync(inhalt, eintrag.Dateiname, nachricht.Betreff, nachricht.Absender, vorpruefen: true, belegeDieserNachricht, cancellationToken), null);
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException)
            {
                // The connection broke while the content came in: a passing problem, the next run tries again.
                return (null, new Abbruch(PostfachProblem.Voruebergehend, exception.GetType().Name));
            }
        }
    }

    /// <summary>
    /// The way of an attachment to a Beleg: read once and checked by its content as an upload, recognised when the Mandant
    /// holds the same file already, asked „Beleg oder nicht“ (only <paramref name="vorpruefen"/>, never for a file that is a
    /// Beleg already), and stored through the Beleg path. A Beleg from the mailbox that no attachment names yet was stored by
    /// a run that broke off before it recorded the mail; it counts as taken over now.
    /// </summary>
    private async Task<Geladen> AblegenAsync(
        Stream inhalt,
        string? dateiname,
        string? betreff,
        string? absender,
        bool vorpruefen,
        IReadOnlySet<Guid> belegeDieserNachricht,
        CancellationToken cancellationToken)
    {
        await using var spool = await UploadSpool.ReadAsync(inhalt, BelegFiles.MaxBytes, cancellationToken);
        if (spool.IsTooLarge)
        {
            return new Geladen(PostfachAnhangErgebnis.ZuGross, null, null);
        }

        var check = UploadCheck.Inspect(dateiname, spool.Length, spool.Header);
        if (check.Problem == UploadProblem.Empty)
        {
            return new Geladen(PostfachAnhangErgebnis.NichtLesbar, null, null);
        }

        if (check.Problem is not null || check.Kind is not { } kind || BelegFiles.MediaType(kind) is not { } mediaType)
        {
            return new Geladen(PostfachAnhangErgebnis.NichtUnterstuetzt, null, null);
        }

        var bestehend = await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => beleg.Sha256 == spool.Sha256)
            .Select(beleg => new { beleg.Id, beleg.Herkunft, beleg.Urheber })
            .SingleOrDefaultAsync(cancellationToken);
        if (bestehend is not null)
        {
            var unterbrochen = bestehend.Herkunft == Herkunft.Email
                && bestehend.Urheber == IBelegService.PostfachUrheber
                && !belegeDieserNachricht.Contains(bestehend.Id)
                && !await context.Set<PostfachAnhang>().AnyAsync(anhang => anhang.BelegId == bestehend.Id, cancellationToken);
            return new Geladen(unterbrochen ? PostfachAnhangErgebnis.Uebernommen : PostfachAnhangErgebnis.SchonVorhanden, null, bestehend.Id);
        }

        PostfachBelegArt? art = null;
        if (vorpruefen)
        {
            var pruefung = await vorpruefung.PruefenAsync(new PostfachVorpruefungDatei(betreff, absender, dateiname, mediaType, spool.OpenContent()), cancellationToken);
            if (pruefung.Zurueckhalten)
            {
                return new Geladen(PostfachAnhangErgebnis.KeinBeleg, pruefung.Art, null);
            }

            art = pruefung.Art;
        }

        var abgelegt = await belege.AusPostfachAblegenAsync(spool.OpenContent(), dateiname, eingegangenAm: null, cancellationToken);
        if (abgelegt.Beleg is { } neu)
        {
            // Stored by someone else at the same moment (an upload of the same file): it is a Beleg already.
            return new Geladen(abgelegt.Duplicate ? PostfachAnhangErgebnis.SchonVorhanden : PostfachAnhangErgebnis.Uebernommen, art, neu.Id);
        }

        return new Geladen(abgelegt.Problem == UploadProblem.Empty ? PostfachAnhangErgebnis.NichtLesbar : PostfachAnhangErgebnis.NichtUnterstuetzt, art, null);
    }

    // --- Recognition --------------------------------------------------------------------------------------------------------

    public async Task<int> ErkennungenNachholenAsync(CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        if (!erkennung.Status.Verfuegbar)
        {
            return 0;
        }

        var ausstehend = await context.Set<PostfachAnhang>().AsNoTracking()
            .Where(anhang => anhang.Erkennung == PostfachErkennung.Ausstehend && anhang.BelegId != null)
            .Join(context.Set<PostfachNachricht>().AsNoTracking(), anhang => anhang.NachrichtId, nachricht => nachricht.Id, (anhang, nachricht) => new { anhang.Id, BelegId = anhang.BelegId!.Value, nachricht.AbgeholtAm, nachricht.EmpfangenAm, anhang.Nr })
            .OrderBy(entry => entry.AbgeholtAm).ThenBy(entry => entry.EmpfangenAm).ThenBy(entry => entry.Nr)
            .ToListAsync(cancellationToken);
        if (ausstehend.Count == 0)
        {
            return 0;
        }

        var limit = Einstellungen.MonatslimitErkennungen;
        var gelesen = await GelesenImMonatAsync(cancellationToken);
        var jetztGelesen = 0;
        foreach (var anhang in ausstehend)
        {
            if (gelesen >= limit)
            {
                LogLimitReached(logger, mandantId, limit, ausstehend.Count - jetztGelesen);
                break;
            }

            if (!erkennung.Status.Verfuegbar)
            {
                break;
            }

            var ergebnis = await erkennung.ErkennenAsync(anhang.BelegId, ersetzen: false, cancellationToken);
            if (ergebnis.Fehler == BelegErkennungFehler.Laeuft)
            {
                // Someone started a recognition of this Mandant by hand; the rest waits for the next run.
                break;
            }

            var dienstFehler = ergebnis.Fehler == BelegErkennungFehler.Erkennung
                && ergebnis.Problem is BelegErkennungProblem.NichtErreichbar or BelegErkennungProblem.Abgelehnt
                    or BelegErkennungProblem.StandardwerteNichtGesetzt or BelegErkennungProblem.NichtEingerichtet;
            await AendernAsync<PostfachAnhang>(
                anhang.Id,
                zeile =>
                {
                    if (ergebnis.Value is not null)
                    {
                        zeile.ErkennungErledigt();
                    }
                    else if (dienstFehler)
                    {
                        zeile.ErkennungFehlgeschlagen();
                    }
                    else
                    {
                        // The Beleg is gone, discarded, booked, read already or goes with another Vorschlag: nothing left to read.
                        zeile.ErkennungEntfaellt();
                    }
                },
                cancellationToken);
            if (ergebnis.Value is not null)
            {
                gelesen++;
                jetztGelesen++;
            }
            else if (dienstFehler)
            {
                // The service has a problem; the others wait for the next run instead of failing one after the other.
                LogRecognitionFailed(logger, anhang.Id, ergebnis.Problem?.ToString() ?? nameof(BelegErkennungFehler.Erkennung));
                break;
            }
        }

        LogRecognised(logger, mandantId, jetztGelesen);
        return jetztGelesen;
    }

    /// <summary>
    /// How many fetched Belege of the open Mandant the recognition has read in the current calendar month (Austrian time): its
    /// kept results of Belege a mail attachment names, by the day they were read.
    /// </summary>
    private Task<int> GelesenImMonatAsync(CancellationToken cancellationToken)
    {
        var monatsbeginn = PostfachAnhangRegeln.Monatsbeginn(time.GetUtcNow(), Wien);
        return context.Set<BelegErkennung>().AsNoTracking()
            .CountAsync(
                gespeichert => gespeichert.ErkanntAm >= monatsbeginn
                    && context.Set<PostfachAnhang>().Any(anhang => anhang.BelegId == gespeichert.BelegId),
                cancellationToken);
    }

    // --- What a person decides ------------------------------------------------------------------------------------------------

    public async Task<PostfachImportResult<PostfachNachrichtView>> ErledigtAsync(Guid nachrichtId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var von = Person();
        var nachricht = await context.Set<PostfachNachricht>().SingleOrDefaultAsync(entry => entry.Id == nachrichtId, cancellationToken);
        if (nachricht is null)
        {
            return PostfachImportResult<PostfachNachrichtView>.Failed(PostfachImportFailure.NotFound);
        }

        nachricht.Erledigen(time.GetUtcNow(), von);
        await context.SaveChangesAsync(cancellationToken);
        return PostfachImportResult<PostfachNachrichtView>.Ok((await ViewsAsync([nachricht], cancellationToken))[nachricht.Id]);
    }

    public async Task<PostfachImportResult<BelegInfo>> DochUebernehmenAsync(Guid anhangId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var anhang = await context.Set<PostfachAnhang>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == anhangId, cancellationToken);
        if (anhang is null)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NotFound);
        }

        if (anhang.Ergebnis != PostfachAnhangErgebnis.KeinBeleg)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtUebernehmbar);
        }

        var nachricht = await context.Set<PostfachNachricht>().AsNoTracking().SingleAsync(entry => entry.Id == anhang.NachrichtId, cancellationToken);
        if (nachricht.OrdnerId is not { } ordnerId)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtMehrVorhanden);
        }

        var ordner = await context.Set<PostfachOrdner>().AsNoTracking().SingleAsync(entry => entry.Id == ordnerId, cancellationToken);
        var verbindung = await context.Set<PostfachVerbindung>().AsNoTracking().SingleAsync(entry => entry.Id == ordner.VerbindungId, cancellationToken);
        if (!verbindung.IstVerbunden)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.PostfachGestoert);
        }

        var (postfach, zugriff, problem) = await OeffnenAsync(verbindung, cancellationToken);
        if (problem is not null)
        {
            return await ZugriffsproblemAsync<BelegInfo>(verbindung.Id, problem, cancellationToken);
        }

        var geoeffnet = await postfach!.AnhangOeffnenAsync(zugriff!, nachricht.NachrichtKennung, anhang.AnhangKennung, BelegFiles.MaxBytes, cancellationToken);
        if (geoeffnet.Wert is not { } inhalt)
        {
            return geoeffnet.Problem switch
            {
                PostfachProblem.NichtGefunden => PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtMehrVorhanden),
                PostfachProblem.Abgelehnt => PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtUebernehmbar),
                _ => await ZugriffsproblemAsync<BelegInfo>(verbindung.Id, new Abbruch(geoeffnet.Problem!.Value, geoeffnet.Fehlercode), cancellationToken),
            };
        }

        Geladen geladen;
        await using (inhalt)
        {
            try
            {
                geladen = await AblegenAsync(inhalt, anhang.Dateiname, nachricht.Betreff, nachricht.Absender, vorpruefen: false, new HashSet<Guid>(), cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException)
            {
                return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtErreichbar);
            }
        }

        if (geladen.BelegId is not { } belegId)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NichtUebernehmbar);
        }

        var schonVorhanden = geladen.Ergebnis == PostfachAnhangErgebnis.SchonVorhanden;
        await AendernAsync<PostfachAnhang>(anhang.Id, zeile => zeile.Uebernehmen(belegId, schonVorhanden), cancellationToken);
        if (!schonVorhanden)
        {
            anstoesse.Erkennungen(MandantId);
        }

        LogTakenOver(logger, anhang.Id, belegId, schonVorhanden);
        return await belege.GetAsync(belegId, cancellationToken) is { } info
            ? PostfachImportResult<BelegInfo>.Ok(info)
            : PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NotFound);
    }

    /// <summary>A problem of access for a single request of a person: recorded like in a fetch, answered as a refusal.</summary>
    private async Task<PostfachImportResult<T>> ZugriffsproblemAsync<T>(Guid verbindungId, Abbruch abbruch, CancellationToken cancellationToken)
    {
        var code = abbruch.Code ?? abbruch.Problem.ToString();
        if (abbruch.Problem == PostfachProblem.AnmeldungUngueltig)
        {
            var jetzt = time.GetUtcNow();
            await AendernAsync<PostfachVerbindung>(verbindungId, verbindung => verbindung.Stoeren(code, jetzt), cancellationToken);
            LogConnectionDisturbed(logger, verbindungId, code);
            return PostfachImportResult<T>.Failed(PostfachImportFailure.PostfachGestoert);
        }

        LogConnectionFailed(logger, verbindungId, null, abbruch.Problem.ToString(), code);
        return PostfachImportResult<T>.Failed(PostfachImportFailure.NichtErreichbar);
    }

    // --- Moving to another Mandant --------------------------------------------------------------------------------------------

    /// <summary>The mail a Beleg came with, as far as it goes along to the other Mandant.</summary>
    private sealed record Mitgenommen(
        string NachrichtKennung,
        DateTimeOffset EmpfangenAm,
        string? Absender,
        string? Betreff,
        DateTimeOffset AbgeholtAm,
        string AnhangKennung,
        string? Dateiname,
        long Groesse,
        PostfachBelegArt? Art);

    public async Task<PostfachImportResult<PostfachVerschoben>> VerschiebenAsync(Guid belegId, PostfachBelegVerschieben eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var beleg = await belege.GetAsync(belegId, cancellationToken);
        if (beleg is null)
        {
            return PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NotFound);
        }

        if (beleg.Herkunft != Herkunft.Email)
        {
            return PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.KeinPostfachBeleg);
        }

        // The other Mandant only when the person works in it; this one or an unknown one gets the same answer.
        var ziel = eingabe.ZielMandantId != mandantId && actors.Current is { Kind: AuditActorKind.User, Id: { } userId }
            ? await mandanten.FindForUserAsync(userId, eingabe.ZielMandantId, cancellationToken)
            : null;
        if (ziel is null)
        {
            return PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.ZielNichtGefunden);
        }

        if (beleg.Version != eingabe.Version)
        {
            return PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.Conflict);
        }

        if (await belege.LoeschbarAsync(belegId, eingabe.MitVorschlag, cancellationToken) is { } grund)
        {
            return NichtVerschoben(grund);
        }

        var mail = await MitgenommenAsync(belegId, cancellationToken);
        var file = await belege.OpenFileAsync(belegId, cancellationToken);
        if (file is null)
        {
            return PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NotFound);
        }

        // Stored there first, deleted here after: an interruption in between leaves the file in both, and a second attempt
        // finds it there by its checksum and completes the move.
        Guid zielBelegId;
        await using (file.Content)
        {
            zielBelegId = await ImZielAblegenAsync(ziel.Id, file.Content, beleg, mail, cancellationToken);
        }

        var geloescht = await belege.DeleteAsync(belegId, eingabe.MitVorschlag, cancellationToken);
        if (geloescht.Failure is { } failure && failure != BelegFailure.NotFound)
        {
            return NichtVerschoben(failure);
        }

        var zeilen = await context.Set<PostfachAnhang>().Where(anhang => anhang.BelegId == belegId).ToListAsync(cancellationToken);
        zeilen.ForEach(zeile => zeile.Verschieben());
        await context.SaveChangesAsync(cancellationToken);
        LogMoved(logger, belegId, ziel.Id, zielBelegId);
        return PostfachImportResult<PostfachVerschoben>.Ok(new PostfachVerschoben(ziel.Id, zielBelegId));
    }

    private static PostfachImportResult<PostfachVerschoben> NichtVerschoben(BelegFailure grund) => grund switch
    {
        BelegFailure.NotFound => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NotFound),
        BelegFailure.Conflict => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.Conflict),
        BelegFailure.VorschlagDerErkennung => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.VorschlagDerErkennung),
        _ => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NichtVerschiebbar, PostfachTexte.NichtVerschiebbar(grund)),
    };

    /// <summary>The mail the Beleg was taken over from (or else the first one that named it), null when none did.</summary>
    private async Task<Mitgenommen?> MitgenommenAsync(Guid belegId, CancellationToken cancellationToken)
    {
        var gefunden = await context.Set<PostfachAnhang>().AsNoTracking()
            .Where(anhang => anhang.BelegId == belegId)
            .Join(
                context.Set<PostfachNachricht>().AsNoTracking(),
                anhang => anhang.NachrichtId,
                nachricht => nachricht.Id,
                (anhang, nachricht) => new { anhang, nachricht })
            .ToListAsync(cancellationToken);
        return gefunden
            .OrderBy(entry => entry.anhang.Ergebnis == PostfachAnhangErgebnis.Uebernommen ? 0 : 1)
            .ThenBy(entry => entry.nachricht.AbgeholtAm)
            .Select(entry => new Mitgenommen(
                entry.nachricht.NachrichtKennung,
                entry.nachricht.EmpfangenAm,
                entry.nachricht.Absender,
                entry.nachricht.Betreff,
                entry.nachricht.AbgeholtAm,
                entry.anhang.AnhangKennung,
                entry.anhang.Dateiname,
                entry.anhang.Groesse,
                entry.anhang.Art))
            .FirstOrDefault();
    }

    /// <summary>
    /// Stores the file as a Beleg of the other Mandant, in a unit of work of its own with only that Mandant open, and records
    /// the mail there (without a folder: it was fetched from one of this Mandant). The recognition does not read it anew.
    /// </summary>
    private async Task<Guid> ImZielAblegenAsync(Guid zielMandantId, Stream inhalt, BelegInfo beleg, Mitgenommen? mail, CancellationToken cancellationToken)
    {
        await using var zielScope = scopes.CreateAsyncScope();
        var provider = zielScope.ServiceProvider;
        provider.GetRequiredService<MandantScope>().Open(zielMandantId);
        var abgelegt = await provider.GetRequiredService<IBelegService>().AusPostfachAblegenAsync(inhalt, beleg.FileName, beleg.EingegangenAm, cancellationToken);
        if (abgelegt.Beleg is not { } zielBeleg)
        {
            throw new InvalidOperationException($"Beleg {beleg.Id} was refused by the other Mandant ({abgelegt.Failure}, {abgelegt.Problem}).");
        }

        if (mail is null)
        {
            return zielBeleg.Id;
        }

        var zielContext = provider.GetRequiredService<AppDbContext>();
        var nachricht = await zielContext.Set<PostfachNachricht>()
            .FirstOrDefaultAsync(entry => entry.OrdnerId == null && entry.NachrichtKennung == mail.NachrichtKennung, cancellationToken);
        if (nachricht is null)
        {
            nachricht = PostfachNachricht.Create(Guid.CreateVersion7(), zielMandantId, null, mail.NachrichtKennung, mail.EmpfangenAm, mail.Absender, mail.Betreff, mail.AbgeholtAm);
            zielContext.Add(nachricht);
        }
        else if (await zielContext.Set<PostfachAnhang>().AnyAsync(anhang => anhang.NachrichtId == nachricht.Id && anhang.BelegId == zielBeleg.Id, cancellationToken))
        {
            // A first attempt recorded it already.
            return zielBeleg.Id;
        }

        var nr = (await zielContext.Set<PostfachAnhang>().Where(anhang => anhang.NachrichtId == nachricht.Id).MaxAsync(anhang => (int?)anhang.Nr, cancellationToken) ?? 0) + 1;
        var schonDa = abgelegt.Duplicate
            && (zielBeleg.Herkunft != Herkunft.Email || await zielContext.Set<PostfachAnhang>().AnyAsync(anhang => anhang.BelegId == zielBeleg.Id, cancellationToken));
        var zeile = PostfachAnhang.Create(
            Guid.CreateVersion7(),
            zielMandantId,
            nachricht.Id,
            nr,
            mail.AnhangKennung,
            mail.Dateiname,
            mail.Groesse,
            schonDa ? PostfachAnhangErgebnis.SchonVorhanden : PostfachAnhangErgebnis.Uebernommen,
            mail.Art,
            zielBeleg.Id);
        zeile.ErkennungEntfaellt();
        zielContext.Add(zeile);
        await zielContext.SaveChangesAsync(cancellationToken);
        return zielBeleg.Id;
    }

    // --- Shared ---------------------------------------------------------------------------------------------------------------

    /// <summary>The mails as the page shows them, each with its attachments in order, by ID.</summary>
    private async Task<Dictionary<Guid, PostfachNachrichtView>> ViewsAsync(IReadOnlyList<PostfachNachricht> nachrichten, CancellationToken cancellationToken)
    {
        var ids = nachrichten.Select(nachricht => nachricht.Id).ToList();
        var anhaenge = ids.Count == 0
            ? []
            : await context.Set<PostfachAnhang>().AsNoTracking()
                .Where(anhang => ids.Contains(anhang.NachrichtId))
                .OrderBy(anhang => anhang.Nr)
                .ToListAsync(cancellationToken);
        var belegIds = anhaenge.Select(anhang => anhang.BelegId).OfType<Guid>().Distinct().ToList();
        var vorhanden = belegIds.Count == 0
            ? []
            : (await context.Set<Beleg>().AsNoTracking().Where(beleg => belegIds.Contains(beleg.Id)).Select(beleg => beleg.Id).ToListAsync(cancellationToken)).ToHashSet();
        var jeNachricht = anhaenge.ToLookup(anhang => anhang.NachrichtId);
        return nachrichten.ToDictionary(
            nachricht => nachricht.Id,
            nachricht =>
            {
                var eigene = jeNachricht[nachricht.Id].ToList();
                var views = eigene.Select(anhang => new PostfachAnhangView(
                    anhang.Id,
                    anhang.Nr,
                    anhang.Dateiname,
                    anhang.Groesse,
                    anhang.Ergebnis,
                    PostfachTexte.Ergebnis(anhang.Ergebnis, anhang.Art),
                    anhang.BelegId is { } belegId && vorhanden.Contains(belegId) ? belegId : null,
                    anhang.Ergebnis == PostfachAnhangErgebnis.KeinBeleg && nachricht.OrdnerId is not null)).ToList();
                var erledigt = nachricht.ErledigtAm is not null;
                return new PostfachNachrichtView(
                    nachricht.Id,
                    nachricht.EmpfangenAm,
                    nachricht.Absender,
                    nachricht.Betreff,
                    nachricht.AbgeholtAm,
                    erledigt,
                    !erledigt && (eigene.Count == 0 || eigene.Any(anhang => PostfachAnhangRegeln.ZuKlaeren(anhang.Ergebnis))),
                    eigene.Count == 0 ? PostfachTexte.OhneAnhang : null,
                    views);
            });
    }

    /// <summary>Loads one row of this service, lets it change and saves it at once (see the remarks on this class).</summary>
    private async Task AendernAsync<TEntity>(Guid id, Action<TEntity> aendern, CancellationToken cancellationToken)
        where TEntity : class
    {
        var zeile = await context.Set<TEntity>().SingleAsync(entry => EF.Property<Guid>(entry, "Id") == id, cancellationToken);
        aendern(zeile);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The person acting; changes of a person are never made by the system.</summary>
    private Guid Person() =>
        actors.Current is { Kind: AuditActorKind.User, Id: { } id } ? id : throw new InvalidOperationException("Only a signed-in person ticks a mail off.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach of Mandant {MandantId} fetched: {Folders} folders, {FoldersRead} read to their end, {Mails} new mails, {Belege} Belege, {NotTakenOver} not taken over, {ElapsedMs} ms.")]
    private static partial void LogFetched(ILogger logger, Guid mandantId, int folders, int foldersRead, int mails, int belege, int notTakenOver, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId} no longer accepts the consent ({Code}); it waits to be connected again.")]
    private static partial void LogConnectionDisturbed(ILogger logger, Guid verbindungId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId} gave no answer for folder {OrdnerId}: {Problem} ({Code}); the next run tries again.")]
    private static partial void LogConnectionFailed(ILogger logger, Guid verbindungId, Guid? ordnerId, string problem, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach folder {OrdnerId} could not be read: {Problem} ({Code}).")]
    private static partial void LogFolderFailed(ILogger logger, Guid ordnerId, string problem, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "A mail listed in Postfach folder {OrdnerId} was gone when it was read; nothing recorded.")]
    private static partial void LogMailGone(ILogger logger, Guid ordnerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of fetched Belege of Mandant {MandantId}: {Count} read.")]
    private static partial void LogRecognised(ILogger logger, Guid mandantId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of fetched Belege of Mandant {MandantId} reached its monthly limit of {Limit}; {Waiting} wait.")]
    private static partial void LogLimitReached(ILogger logger, Guid mandantId, int limit, int waiting);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of the Beleg of Postfach attachment {AnhangId} failed ({Problem}); it is tried again later.")]
    private static partial void LogRecognitionFailed(ILogger logger, Guid anhangId, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach attachment {AnhangId} taken over by a person as Beleg {BelegId} (there already: {Existing}).")]
    private static partial void LogTakenOver(ILogger logger, Guid anhangId, Guid belegId, bool existing);

    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} from the Postfach moved to Mandant {ZielMandantId} as Beleg {ZielBelegId}.")]
    private static partial void LogMoved(ILogger logger, Guid belegId, Guid zielMandantId, Guid zielBelegId);
}
