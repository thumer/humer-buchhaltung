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
/// Every query of data of a Mandant is limited to the open Mandant by the context itself. The connections, the shared folders,
/// the mails looked at in them and the attachments that wait for a person belong to no Mandant (schema ops) and are read only
/// through what the open Mandant takes part in. A fetch holds <see cref="PostfachImportSperre"/> for the Mandant, and one per
/// shared folder while it reads that.
/// </para>
/// <para>
/// A mail is recorded in one save together with its attachments, after their files are stored. A failure in the middle of a
/// mail records nothing of it: the next run fetches it again, and what was stored already is found again by its checksum.
/// The Belege are stored through <see cref="IBelegService"/>, which may clear the tracked state of the shared context; so
/// rows of this service are loaded right before they change and saved at once. What goes to another Mandant than the open
/// one is stored in a unit of work with only that Mandant open (<see cref="PostfachImportAblage"/>).
/// </para>
/// <para>
/// A shared folder holds private mail too. Only PDFs and pictures are loaded from it; nothing is taken without a judgement;
/// what is no Beleg leaves no more than the identifier of its mail (<see cref="PostfachSichtung"/>); what waits for a person
/// is shown only to someone working in every Mandant of the folder, and to anyone else it does not exist.
/// </para>
/// <para>
/// Log lines carry the IDs of own rows, counts, durations and short codes of the provider, never a subject, sender, file
/// name, folder, account, identifier of the provider or the name of a Mandant.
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
    /// <summary>
    /// The mark a shared folder carries (<see cref="PostfachSammelordner.LetzterFehler"/>) while its mails cannot be judged;
    /// the next successful read clears it.
    /// </summary>
    internal const string KeineBeurteilung = "keine-beurteilung";

    /// <summary>How many mails „zu klären“ and „zuletzt abgeholt“, and attachments „zuordnen“ show at most.</summary>
    private const int MaxZuKlaeren = 50;
    private const int MaxZuletzt = 20;
    private const int MaxZuordnen = 50;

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
        var mandantId = MandantId;
        var ordner = await context.Set<PostfachOrdner>().AsNoTracking()
            .Where(entry => entry.GeloestAm == null)
            .OrderBy(entry => entry.Pfad).ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);
        var sammelordner = await SammelordnerAsync(mandantId, nurAktive: false, cancellationToken);
        var aktiveSammelordner = sammelordner.Where(entry => entry.Aktiv).OrderBy(entry => entry.Pfad).ThenBy(entry => entry.Id).ToList();
        var verbindungIds = ordner.Select(entry => entry.VerbindungId).Concat(aktiveSammelordner.Select(entry => entry.VerbindungId)).Distinct().ToList();
        var verbindungen = await context.Set<PostfachVerbindung>().AsNoTracking()
            .Where(verbindung => verbindungIds.Contains(verbindung.Id))
            .ToDictionaryAsync(verbindung => verbindung.Id, cancellationToken);

        List<PostfachOrdnerStand> stand =
        [
            .. ordner.Select(entry =>
            {
                var verbindung = verbindungen[entry.VerbindungId];
                return new PostfachOrdnerStand(entry.Id, verbindung.Konto, entry.Pfad, entry.AbholenAb, entry.LetzterAbrufAm, OrdnerHinweis(verbindung, entry.LetzterFehler));
            }),
            .. aktiveSammelordner.Select(entry =>
            {
                var verbindung = verbindungen[entry.VerbindungId];
                return new PostfachOrdnerStand(entry.Id, verbindung.Konto, entry.Pfad, entry.AbholenAb, entry.LetzterAbrufAm, OrdnerHinweis(verbindung, entry.LetzterFehler), Gemeinsam: true);
            }),
        ];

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

        // What waits in the shared folders: shown only where the person works in every Mandant of the folder; elsewhere a number.
        var meine = await MeineMandantenAsync(cancellationToken);
        var sichtbar = sammelordner.Where(entry => entry.Mandanten.All(teilnehmer => meine.Contains(teilnehmer.MandantId))).ToList();
        var sichtbarIds = sichtbar.Select(entry => entry.Id).ToList();
        var verborgenIds = sammelordner.Select(entry => entry.Id).Except(sichtbarIds).ToList();
        var zuordnen = sichtbarIds.Count == 0
            ? []
            : await context.Set<PostfachZuordnung>().AsNoTracking()
                .Where(zuordnung => zuordnung.Stand == PostfachZuordnungStand.Offen && sichtbarIds.Contains(zuordnung.SammelordnerId))
                .OrderBy(zuordnung => zuordnung.EmpfangenAm).ThenBy(zuordnung => zuordnung.ErfasstAm).ThenBy(zuordnung => zuordnung.Id)
                .Take(MaxZuordnen)
                .ToListAsync(cancellationToken);
        var verborgen = verborgenIds.Count == 0
            ? 0
            : await context.Set<PostfachZuordnung>().CountAsync(zuordnung => zuordnung.Stand == PostfachZuordnungStand.Offen && verborgenIds.Contains(zuordnung.SammelordnerId), cancellationToken);
        var zuordnenViews = await ZuordnungViewsAsync(zuordnen, sichtbar, cancellationToken);

        var ausstehend = await context.Set<PostfachAnhang>().CountAsync(anhang => anhang.Erkennung == PostfachErkennung.Ausstehend, cancellationToken);
        var hinweis = verbindungen.Values.Any(verbindung => !verbindung.IstVerbunden) ? PostfachTexte.NeuVerbinden
            : aktiveSammelordner.Any(entry => entry.LetzterFehler == KeineBeurteilung) ? PostfachTexte.NichtBeurteilt
            : ausstehend > 0 && await GelesenImMonatAsync(cancellationToken) >= Einstellungen.MonatslimitErkennungen ? PostfachTexte.Monatslimit(Einstellungen.MonatslimitErkennungen)
            : verborgen > 0 ? PostfachTexte.ZuordnenVerborgen(verborgen)
            : null;
        return new PostfachUebersicht(
            ordner.Count > 0 || aktiveSammelordner.Count > 0,
            stand,
            [.. zuKlaeren.Select(nachricht => views[nachricht.Id])],
            [.. zuletzt.Select(nachricht => views[nachricht.Id])],
            ausstehend,
            hinweis,
            zuordnenViews,
            verborgen);
    }

    public async Task<int> ZuordnenAnzahlAsync(CancellationToken cancellationToken)
    {
        var sammelordner = await SammelordnerAsync(MandantId, nurAktive: false, cancellationToken);
        if (sammelordner.Count == 0)
        {
            return 0;
        }

        // The same rule as the list in the overview: only folders whose every Mandant the person works in.
        var meine = await MeineMandantenAsync(cancellationToken);
        var sichtbarIds = sammelordner.Where(entry => entry.Mandanten.All(teilnehmer => meine.Contains(teilnehmer.MandantId))).Select(entry => entry.Id).ToList();
        return sichtbarIds.Count == 0
            ? 0
            : await context.Set<PostfachZuordnung>().CountAsync(zuordnung => zuordnung.Stand == PostfachZuordnungStand.Offen && sichtbarIds.Contains(zuordnung.SammelordnerId), cancellationToken);
    }

    /// <summary>The sentence for a folder that cannot be read as it should.</summary>
    private static string? OrdnerHinweis(PostfachVerbindung verbindung, string? letzterFehler) =>
        !verbindung.IstVerbunden ? PostfachTexte.NeuVerbinden
        : letzterFehler == KeineBeurteilung ? PostfachTexte.NichtBeurteilt
        : letzterFehler is not null ? PostfachTexte.OrdnerNichtLesbar
        : verbindung.LetzterFehler is not null ? PostfachTexte.NichtErreicht
        : null;

    /// <summary>The shared folders the Mandant takes part in, with all their Mandanten.</summary>
    private Task<List<PostfachSammelordner>> SammelordnerAsync(Guid mandantId, bool nurAktive, CancellationToken cancellationToken) =>
        context.Set<PostfachSammelordner>().AsNoTracking()
            .Include(entry => entry.Mandanten)
            .Where(entry => entry.Mandanten.Any(teilnehmer => teilnehmer.MandantId == mandantId) && (!nurAktive || entry.GeloestAm == null))
            .OrderBy(entry => entry.EingerichtetAm).ThenBy(entry => entry.Id)
            .ToListAsync(cancellationToken);

    /// <summary>The Mandanten the signed-in person works in; none for the background run.</summary>
    private async Task<IReadOnlySet<Guid>> MeineMandantenAsync(CancellationToken cancellationToken) =>
        actors.Current is { Kind: AuditActorKind.User, Id: { } userId }
            ? (await mandanten.ListForUserAsync(userId, cancellationToken)).Select(mandant => mandant.Id).ToHashSet()
            : new HashSet<Guid>();

    private async Task<IReadOnlyList<PostfachZuordnungView>> ZuordnungViewsAsync(IReadOnlyList<PostfachZuordnung> zuordnungen, IReadOnlyList<PostfachSammelordner> sammelordner, CancellationToken cancellationToken)
    {
        if (zuordnungen.Count == 0)
        {
            return [];
        }

        var mandantIds = sammelordner.SelectMany(entry => entry.Mandanten.Select(teilnehmer => teilnehmer.MandantId)).Distinct().ToList();
        var namen = await context.Mandanten.AsNoTracking()
            .Where(mandant => mandantIds.Contains(mandant.Id))
            .ToDictionaryAsync(mandant => mandant.Id, mandant => mandant.Name, cancellationToken);
        var wahl = sammelordner.ToDictionary(
            entry => entry.Id,
            entry => (IReadOnlyList<PostfachMandantWahl>)[.. entry.Mandanten.OrderBy(teilnehmer => teilnehmer.Reihenfolge).Select(teilnehmer => new PostfachMandantWahl(teilnehmer.MandantId, namen[teilnehmer.MandantId]))]);
        return
        [
            .. zuordnungen.Select(zuordnung => new PostfachZuordnungView(
                zuordnung.Id,
                zuordnung.EmpfangenAm,
                zuordnung.Absender,
                zuordnung.Betreff,
                zuordnung.Dateiname,
                zuordnung.Groesse,
                PostfachTexte.Zuordnung(zuordnung.Art),
                zuordnung.VorschlagMandantId,
                wahl[zuordnung.SammelordnerId])),
        ];
    }

    // --- Fetching -----------------------------------------------------------------------------------------------------------

    /// <summary>What one fetch found so far, over all folders of the Mandant. It counts only what concerns the open Mandant.</summary>
    private sealed class Lauf
    {
        public int Nachrichten { get; set; }

        public int Belege { get; set; }

        public int NichtUebernommen { get; set; }

        public int Zuzuordnen { get; set; }

        public int OrdnerGelesen { get; set; }

        public bool Weitere { get; set; }

        public bool Gestoert { get; set; }

        public bool NichtErreichbar { get; set; }

        public bool OrdnerFehler { get; set; }

        public bool NichtBeurteilt { get; set; }
    }

    /// <summary>A problem of the mailbox that ends the reading of a folder; nothing of the current mail is recorded.</summary>
    private sealed record Abbruch(PostfachProblem Problem, string? Code);

    /// <summary>
    /// What became of an attachment that was loaded. <see cref="HinweisMandantId"/>: the judgement confirmed another Mandant
    /// than the folder's.
    /// </summary>
    private sealed record Geladen(PostfachAnhangErgebnis Ergebnis, PostfachBelegArt? Art, Guid? BelegId, Guid? HinweisMandantId = null);

    public async Task<PostfachImportResult<PostfachAbholErgebnis>> AbholenAsync(CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var ordnerIds = await context.Set<PostfachOrdner>().AsNoTracking()
            .Where(entry => entry.GeloestAm == null)
            .OrderBy(entry => entry.ZugeordnetAm).ThenBy(entry => entry.Id)
            .Select(entry => entry.Id)
            .ToListAsync(cancellationToken);
        var sammelordnerIds = (await SammelordnerAsync(mandantId, nurAktive: true, cancellationToken)).Select(entry => entry.Id).ToList();
        if (ordnerIds.Count == 0 && sammelordnerIds.Count == 0)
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
        var firmen = new PostfachImportFirmen(context, scopes);
        foreach (var ordnerId in ordnerIds)
        {
            await OrdnerAbholenAsync(mandantId, ordnerId, lauf, firmen, cancellationToken);
        }

        foreach (var sammelordnerId in sammelordnerIds)
        {
            await SammelordnerAbholenAsync(mandantId, sammelordnerId, lauf, firmen, cancellationToken);
        }

        if (lauf.Belege > 0)
        {
            anstoesse.Erkennungen(mandantId);
        }

        LogFetched(logger, mandantId, ordnerIds.Count + sammelordnerIds.Count, lauf.OrdnerGelesen, lauf.Nachrichten, lauf.Belege, lauf.NichtUebernommen, lauf.Zuzuordnen, watch.ElapsedMilliseconds);

        // Nothing could be read at all: the reason, so that „Jetzt abholen“ does not claim there was nothing new.
        if (lauf.OrdnerGelesen == 0 && lauf.Nachrichten == 0 && lauf.Zuzuordnen == 0 && !lauf.NichtBeurteilt)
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

        if (lauf.NichtBeurteilt)
        {
            hinweise.Add(PostfachTexte.NichtBeurteilt);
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
            PostfachTexte.Abgeholt(lauf.Nachrichten, lauf.Belege, lauf.NichtUebernommen, lauf.Zuzuordnen),
            hinweise.Count == 0 ? null : string.Join(" ", hinweise),
            lauf.Zuzuordnen));
    }

    /// <summary>Reads the new mails of one folder, as far as the mailbox answers; a problem ends this folder, not the run.</summary>
    private async Task OrdnerAbholenAsync(Guid mandantId, Guid ordnerId, Lauf lauf, PostfachImportFirmen firmen, CancellationToken cancellationToken)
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
            await ProblemAsync(lauf, verbindung.Id, ordner.Id, sammelordner: false, problem, ordnerEbene: false, cancellationToken);
            return;
        }

        var liste = await postfach!.NachrichtenAsync(zugriff!, ordner.OrdnerKennung, PostfachAnhangRegeln.Ab(ordner.AbholenAb, Wien), Einstellungen.MaxNachrichtenJeOrdner, cancellationToken);
        if (liste.Wert is not { } kennungen)
        {
            await ProblemAsync(lauf, verbindung.Id, ordner.Id, sammelordner: false, new Abbruch(liste.Problem!.Value, liste.Fehlercode), ordnerEbene: true, cancellationToken);
            return;
        }

        var bekannt = (await context.Set<PostfachNachricht>().AsNoTracking()
            .Where(nachricht => nachricht.OrdnerId == ordner.Id)
            .Select(nachricht => nachricht.NachrichtKennung)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var neu = Neue(kennungen, bekannt, lauf);
        if (neu.Count == 0)
        {
            await GelesenAsync<PostfachOrdner>(ordner.Id, verbindung.Id, lauf, cancellationToken);
            return;
        }

        var auswahl = await firmen.FuerOrdnerAsync(verbindung.Id, mandantId, cancellationToken);
        foreach (var kennung in neu)
        {
            if (await NachrichtAbholenAsync(mandantId, ordner.Id, postfach, zugriff!, kennung, auswahl, lauf, cancellationToken) is { } abbruch)
            {
                await ProblemAsync(lauf, verbindung.Id, ordner.Id, sammelordner: false, abbruch, ordnerEbene: false, cancellationToken);
                return;
            }
        }

        await GelesenAsync<PostfachOrdner>(ordner.Id, verbindung.Id, lauf, cancellationToken);
    }

    /// <summary>The new identifiers of a listing, at most as many as one run takes; <see cref="Lauf.Weitere"/> when more wait.</summary>
    private List<string> Neue(IReadOnlyList<string> kennungen, HashSet<string> bekannt, Lauf lauf)
    {
        var neu = kennungen
            .Where(kennung => PostfachAnhangRegeln.KennungPasst(kennung, PostfachNachricht.NachrichtKennungMaxLength) && !bekannt.Contains(kennung))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (neu.Count > Einstellungen.MaxNachrichtenJeLauf)
        {
            lauf.Weitere = true;
        }

        return [.. neu.Take(Einstellungen.MaxNachrichtenJeLauf)];
    }

    /// <summary>A folder (of the Mandant or shared) was read to its end: when, and that its connection answers.</summary>
    private async Task GelesenAsync<TOrdner>(Guid ordnerId, Guid verbindungId, Lauf lauf, CancellationToken cancellationToken)
        where TOrdner : class
    {
        var jetzt = time.GetUtcNow();
        await AendernAsync<TOrdner>(
            ordnerId,
            entry =>
            {
                switch (entry)
                {
                    case PostfachOrdner ordner:
                        ordner.Abgerufen(jetzt);
                        break;
                    case PostfachSammelordner sammelordner:
                        sammelordner.Abgerufen(jetzt);
                        break;
                }
            },
            cancellationToken);
        await AendernAsync<PostfachVerbindung>(verbindungId, entry => entry.Erfolg(jetzt), cancellationToken);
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
    /// a folder that is gone or refused is the folder's (of the Mandant or shared); everything else is a passing error of the
    /// connection.
    /// </summary>
    private async Task ProblemAsync(Lauf lauf, Guid verbindungId, Guid ordnerId, bool sammelordner, Abbruch abbruch, bool ordnerEbene, CancellationToken cancellationToken)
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
                if (sammelordner)
                {
                    await AendernAsync<PostfachSammelordner>(ordnerId, entry => entry.Fehler(code), cancellationToken);
                }
                else
                {
                    await AendernAsync<PostfachOrdner>(ordnerId, entry => entry.Fehler(code), cancellationToken);
                }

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
    private async Task<Abbruch?> NachrichtAbholenAsync(
        Guid mandantId,
        Guid ordnerId,
        IPostfach postfach,
        PostfachZugriff zugriff,
        string kennung,
        IReadOnlyList<PostfachFirma> firmen,
        Lauf lauf,
        CancellationToken cancellationToken)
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
                var (geladen, abbruch) = await AnhangLadenAsync(postfach, zugriff, kennung, auswahl.Eintrag, inhalt, firmen, belegeDieserNachricht, cancellationToken);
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

            var zeile = PostfachAnhang.Create(
                Guid.CreateVersion7(), mandantId, nachrichtId, auswahl.Nr, auswahl.Eintrag.Kennung, auswahl.Eintrag.Dateiname, auswahl.Eintrag.Groesse, ergebnis.Ergebnis, ergebnis.Art, ergebnis.BelegId);
            if (ergebnis.HinweisMandantId is { } andererMandantId)
            {
                // Stored where the folder says; the page asks a person whether it belongs to the other Mandant.
                zeile.Hinweisen(andererMandantId);
            }

            zeilen.Add(zeile);
        }

        context.Add(PostfachNachricht.Create(nachrichtId, mandantId, ordnerId, kennung, inhalt.EmpfangenAm, inhalt.Absender, inhalt.Betreff, time.GetUtcNow()));
        context.AddRange(zeilen);
        await SpeichernAsync(cancellationToken);
        lauf.Nachrichten++;
        lauf.Belege += zeilen.Count(zeile => zeile.Ergebnis == PostfachAnhangErgebnis.Uebernommen);
        lauf.NichtUebernommen += zeilen.Count(zeile => PostfachAnhangRegeln.ZuKlaeren(zeile.Ergebnis));
        return null;
    }

    /// <summary>Saves what was added, and forgets it either way (see the remarks on this class).</summary>
    private async Task SpeichernAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>Loads one attachment and lets the Beleg path decide on it; a problem of the mailbox ends the mail.</summary>
    private async Task<(Geladen? Geladen, Abbruch? Abbruch)> AnhangLadenAsync(
        IPostfach postfach,
        PostfachZugriff zugriff,
        string nachrichtKennung,
        PostfachAnhangEintrag eintrag,
        PostfachNachrichtInhalt nachricht,
        IReadOnlyList<PostfachFirma> firmen,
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
                return (await AblegenAsync(inhalt, eintrag.Dateiname, nachricht.Betreff, nachricht.Absender, firmen, belegeDieserNachricht, cancellationToken), null);
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException)
            {
                // The connection broke while the content came in: a passing problem, the next run tries again.
                return (null, new Abbruch(PostfachProblem.Voruebergehend, exception.GetType().Name));
            }
        }
    }

    /// <summary>
    /// The way of an attachment of a folder of the Mandant to a Beleg: read once and checked by its content as an upload,
    /// recognised when the Mandant holds the same file already, judged (only with <paramref name="firmen"/>, never for a file
    /// that is a Beleg already) and stored through the Beleg path. Only a clear „no“ holds it back; without a judgement it is
    /// taken over. When the judgement confirms another Mandant, the Beleg is still stored here, with a hint. A Beleg from the
    /// mailbox that no attachment names yet was stored by a run that broke off before it recorded the mail; it counts as
    /// taken over now.
    /// </summary>
    /// <param name="firmen">The firms the judgement chooses among; null: not judged at all (a person takes it over).</param>
    private async Task<Geladen> AblegenAsync(
        Stream inhalt,
        string? dateiname,
        string? betreff,
        string? absender,
        IReadOnlyList<PostfachFirma>? firmen,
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
        Guid? hinweis = null;
        if (firmen is not null)
        {
            var urteil = await vorpruefung.BeurteilenAsync(new PostfachVorpruefungDatei(betreff, absender, dateiname, mediaType, spool.OpenContent()), firmen, ohneTextFragen: false, cancellationToken);
            if (urteil.Beurteilt)
            {
                if (urteil.Urteil == PostfachBelegUrteil.Nein)
                {
                    return new Geladen(PostfachAnhangErgebnis.KeinBeleg, urteil.Art, null);
                }

                art = urteil.Art;
                hinweis = urteil is { MandantBestaetigt: true, MandantId: { } bestaetigt } && bestaetigt != MandantId && firmen.Any(firma => firma.MandantId == bestaetigt)
                    ? bestaetigt
                    : null;
            }
        }

        var abgelegt = await belege.AusPostfachAblegenAsync(spool.OpenContent(), dateiname, eingegangenAm: null, cancellationToken);
        if (abgelegt.Beleg is { } neu)
        {
            // Stored by someone else at the same moment (an upload of the same file): it is a Beleg already.
            return abgelegt.Duplicate
                ? new Geladen(PostfachAnhangErgebnis.SchonVorhanden, art, neu.Id)
                : new Geladen(PostfachAnhangErgebnis.Uebernommen, art, neu.Id, hinweis);
        }

        return new Geladen(abgelegt.Problem == UploadProblem.Empty ? PostfachAnhangErgebnis.NichtLesbar : PostfachAnhangErgebnis.NichtUnterstuetzt, art, null);
    }

    // --- Fetching from a shared folder ----------------------------------------------------------------------------------------

    /// <summary>How the look at one mail of a shared folder ended for the run.</summary>
    private enum SammelAusgang
    {
        Erledigt,
        Abgebrochen,
        OhneUrteil,
    }

    /// <summary>
    /// Reads the new mails of a shared folder, when no other of its Mandanten reads it right now (then it is left for that
    /// one). A problem ends the folder, not the run; a mail without a judgement ends it too, and is looked at again later.
    /// </summary>
    private async Task SammelordnerAbholenAsync(Guid mandantId, Guid sammelordnerId, Lauf lauf, PostfachImportFirmen firmen, CancellationToken cancellationToken)
    {
        await using var sperre = await PostfachImportSperre.FuerSammelordnerAsync(datenbank, sammelordnerId, cancellationToken);
        if (sperre is null)
        {
            LogSharedFolderBusy(logger, sammelordnerId);
            return;
        }

        var sammelordner = await context.Set<PostfachSammelordner>().AsNoTracking()
            .Include(entry => entry.Mandanten)
            .SingleAsync(entry => entry.Id == sammelordnerId, cancellationToken);
        var verbindung = await context.Set<PostfachVerbindung>().AsNoTracking().SingleAsync(entry => entry.Id == sammelordner.VerbindungId, cancellationToken);
        if (!verbindung.IstVerbunden)
        {
            lauf.Gestoert = true;
            return;
        }

        var (postfach, zugriff, problem) = await OeffnenAsync(verbindung, cancellationToken);
        if (problem is not null)
        {
            await ProblemAsync(lauf, verbindung.Id, sammelordner.Id, sammelordner: true, problem, ordnerEbene: false, cancellationToken);
            return;
        }

        var liste = await postfach!.NachrichtenAsync(zugriff!, sammelordner.OrdnerKennung, PostfachAnhangRegeln.Ab(sammelordner.AbholenAb, Wien), Einstellungen.MaxNachrichtenJeOrdner, cancellationToken);
        if (liste.Wert is not { } kennungen)
        {
            await ProblemAsync(lauf, verbindung.Id, sammelordner.Id, sammelordner: true, new Abbruch(liste.Problem!.Value, liste.Fehlercode), ordnerEbene: true, cancellationToken);
            return;
        }

        var gesichtet = (await context.Set<PostfachSichtung>().AsNoTracking()
            .Where(sichtung => sichtung.SammelordnerId == sammelordner.Id)
            .Select(sichtung => sichtung.NachrichtKennung)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var neu = Neue(kennungen, gesichtet, lauf);
        if (neu.Count > 0)
        {
            var auswahl = await firmen.FuerSammelordnerAsync(sammelordner, cancellationToken);
            foreach (var kennung in neu)
            {
                var (ausgang, abbruch) = await SammelNachrichtAsync(mandantId, sammelordner, postfach, zugriff!, kennung, auswahl, lauf, cancellationToken);
                if (ausgang == SammelAusgang.Abgebrochen)
                {
                    await ProblemAsync(lauf, verbindung.Id, sammelordner.Id, sammelordner: true, abbruch!, ordnerEbene: false, cancellationToken);
                    return;
                }

                if (ausgang == SammelAusgang.OhneUrteil)
                {
                    // Without a judgement nothing is taken from a shared folder; the mail waits in the mailbox for a later run.
                    await AendernAsync<PostfachSammelordner>(sammelordner.Id, entry => entry.Fehler(KeineBeurteilung), cancellationToken);
                    var jetzt = time.GetUtcNow();
                    await AendernAsync<PostfachVerbindung>(verbindung.Id, entry => entry.Erfolg(jetzt), cancellationToken);
                    lauf.NichtBeurteilt = true;
                    LogSharedFolderNotJudged(logger, sammelordner.Id);
                    return;
                }
            }
        }

        await GelesenAsync<PostfachSammelordner>(sammelordner.Id, verbindung.Id, lauf, cancellationToken);
    }

    /// <summary>
    /// Looks at one mail of a shared folder: only its PDFs and pictures, each judged. A Beleg whose Mandant its own text
    /// confirms is stored there at once; one whose Mandant is not certain waits for a person (its file is not stored); a „no“
    /// leaves nothing. Then the attachments that wait and the look at the mail are saved together. A problem of the mailbox or
    /// a missing judgement records nothing of the mail.
    /// </summary>
    private async Task<(SammelAusgang Ausgang, Abbruch? Abbruch)> SammelNachrichtAsync(
        Guid mandantId,
        PostfachSammelordner sammelordner,
        IPostfach postfach,
        PostfachZugriff zugriff,
        string kennung,
        IReadOnlyList<PostfachFirma> firmen,
        Lauf lauf,
        CancellationToken cancellationToken)
    {
        var antwort = await postfach.NachrichtAsync(zugriff, kennung, cancellationToken);
        if (antwort.Wert is not { } inhalt)
        {
            if (antwort.Problem == PostfachProblem.NichtGefunden)
            {
                LogMailGone(logger, sammelordner.Id);
                return (SammelAusgang.Erledigt, null);
            }

            return (SammelAusgang.Abgebrochen, new Abbruch(antwort.Problem!.Value, antwort.Fehlercode));
        }

        var teilnehmer = sammelordner.Mandanten.Select(entry => entry.MandantId).ToHashSet();
        var traeger = sammelordner.Mandanten.OrderBy(entry => entry.Reihenfolge).First().MandantId;
        var gewaehlt = PostfachAnhangRegeln.Waehlen([.. inhalt.Anhaenge.Where(PostfachAnhangRegeln.PdfOderBild)], Einstellungen.MaxAnhaengeJeNachricht, BelegFiles.MaxBytes)
            .Where(entry => entry.Laden)
            .ToList();
        var jetzt = time.GetUtcNow();
        var warten = new List<PostfachZuordnung>();
        var zugeordnet = 0;
        var hier = 0;
        var hierNeu = 0;
        foreach (var auswahl in gewaehlt)
        {
            var geoeffnet = await postfach.AnhangOeffnenAsync(zugriff, kennung, auswahl.Eintrag.Kennung, BelegFiles.MaxBytes, cancellationToken);
            if (geoeffnet.Wert is not { } datei)
            {
                if (geoeffnet.Problem is PostfachProblem.NichtGefunden or PostfachProblem.Abgelehnt)
                {
                    // Gone or too large: nothing to judge, nothing to show.
                    continue;
                }

                return (SammelAusgang.Abgebrochen, new Abbruch(geoeffnet.Problem!.Value, geoeffnet.Fehlercode));
            }

            try
            {
                await using (datei)
                {
                    await using var spool = await UploadSpool.ReadAsync(datei, BelegFiles.MaxBytes, cancellationToken);
                    var check = UploadCheck.Inspect(auswahl.Eintrag.Dateiname, spool.Length, spool.Header);
                    if (spool.IsTooLarge || check.Problem is not null || check.Kind is not { } kind || BelegFiles.MediaType(kind) is not { } mediaType)
                    {
                        // Not a PDF or picture after all: dropped without a trace.
                        continue;
                    }

                    var urteil = await BeurteilenAsync(traeger, new PostfachVorpruefungDatei(inhalt.Betreff, inhalt.Absender, auswahl.Eintrag.Dateiname, mediaType, spool.OpenContent()), firmen, cancellationToken);
                    if (!urteil.Beurteilt)
                    {
                        return (SammelAusgang.OhneUrteil, null);
                    }

                    // Without a trace, too: probably no Beleg, and nothing to do with any Mandant of this folder.
                    if (urteil.Urteil == PostfachBelegUrteil.Nein || urteil.OhneBezug)
                    {
                        continue;
                    }

                    if (urteil is { MandantBestaetigt: true, MandantId: { } bestaetigt } && teilnehmer.Contains(bestaetigt))
                    {
                        var mail = new PostfachImportMail(kennung, inhalt.EmpfangenAm, inhalt.Absender, inhalt.Betreff, jetzt, auswahl.Eintrag.Kennung, auswahl.Eintrag.Dateiname, auswahl.Eintrag.Groesse, urteil.Art);
                        var abgelegt = await PostfachImportAblage.InMandantAsync(scopes, bestaetigt, spool.OpenContent(), auswahl.Eintrag.Dateiname, null, mail, PostfachZuordnungsart.Modell, erkennen: true, cancellationToken);
                        zugeordnet++;
                        if (abgelegt.Neu && bestaetigt != mandantId)
                        {
                            anstoesse.Erkennungen(bestaetigt);
                        }

                        if (bestaetigt == mandantId)
                        {
                            hier++;
                            hierNeu += abgelegt.Neu ? 1 : 0;
                        }

                        LogSharedStored(logger, sammelordner.Id, abgelegt.BelegId);
                        continue;
                    }

                    warten.Add(PostfachZuordnung.Create(
                        Guid.CreateVersion7(),
                        sammelordner.Id,
                        kennung,
                        auswahl.Eintrag.Kennung,
                        inhalt.EmpfangenAm,
                        inhalt.Absender,
                        inhalt.Betreff,
                        auswahl.Eintrag.Dateiname,
                        auswahl.Eintrag.Groesse,
                        urteil.Art,
                        urteil.MandantId is { } vorschlag && teilnehmer.Contains(vorschlag) ? vorschlag : null,
                        jetzt));
                }
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException)
            {
                return (SammelAusgang.Abgebrochen, new Abbruch(PostfachProblem.Voruebergehend, exception.GetType().Name));
            }
        }

        var ergebnis = gewaehlt.Count == 0 ? PostfachSichtungErgebnis.OhneAnhang
            : warten.Count > 0 ? PostfachSichtungErgebnis.ZuKlaeren
            : zugeordnet > 0 ? PostfachSichtungErgebnis.Zugeordnet
            : PostfachSichtungErgebnis.KeinBeleg;
        context.AddRange(warten);
        context.Add(PostfachSichtung.Create(Guid.CreateVersion7(), sammelordner.Id, kennung, jetzt, ergebnis));
        await SpeichernAsync(cancellationToken);

        lauf.Zuzuordnen += warten.Count;
        if (hier > 0)
        {
            lauf.Nachrichten++;
            lauf.Belege += hierNeu;
        }

        LogSharedMailLooked(logger, sammelordner.Id, ergebnis.ToString(), warten.Count);
        return (SammelAusgang.Erledigt, null);
    }

    /// <summary>
    /// The judgement of an attachment of a shared folder, asked in a unit of work opened for the first Mandant of the folder:
    /// the metered language model counts its use for that Mandant, and the first Mandant carries the use of the whole folder.
    /// </summary>
    private async Task<PostfachBeurteilung> BeurteilenAsync(Guid traegerMandantId, PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, CancellationToken cancellationToken)
    {
        await using var traeger = scopes.CreateAsyncScope();
        traeger.ServiceProvider.GetRequiredService<MandantScope>().Open(traegerMandantId);
        return await traeger.ServiceProvider.GetRequiredService<IPostfachImportVorpruefung>().BeurteilenAsync(datei, firmen, ohneTextFragen: true, cancellationToken);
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
                geladen = await AblegenAsync(inhalt, anhang.Dateiname, nachricht.Betreff, nachricht.Absender, firmen: null, new HashSet<Guid>(), cancellationToken);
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

    public async Task<PostfachImportResult<BelegInfo>> HinweisErledigenAsync(Guid belegId, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (await belege.GetAsync(belegId, cancellationToken) is null)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.NotFound);
        }

        var zeilen = await context.Set<PostfachAnhang>().Where(anhang => anhang.BelegId == belegId).ToListAsync(cancellationToken);
        if (zeilen.Count == 0)
        {
            return PostfachImportResult<BelegInfo>.Failed(PostfachImportFailure.KeinPostfachBeleg);
        }

        foreach (var zeile in zeilen)
        {
            zeile.HinweisErledigen();
            zeile.ZuordnungBestaetigen();
        }

        await SpeichernAsync(cancellationToken);
        LogHintDismissed(logger, belegId);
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

    // --- Attachments of a shared folder that wait for a person ------------------------------------------------------------------

    public async Task<PostfachImportResult<PostfachZugeordnet>> ZuordnenAsync(Guid zuordnungId, Guid mandantId, CancellationToken cancellationToken)
    {
        var (zuordnung, sammelordner) = await ZuordnungAsync(zuordnungId, cancellationToken);
        if (zuordnung is null || sammelordner is null)
        {
            return PostfachImportResult<PostfachZugeordnet>.Failed(PostfachImportFailure.NotFound);
        }

        if (!zuordnung.Offen)
        {
            return PostfachImportResult<PostfachZugeordnet>.Failed(PostfachImportFailure.SchonEntschieden);
        }

        if (!sammelordner.Mandanten.Any(teilnehmer => teilnehmer.MandantId == mandantId))
        {
            return PostfachImportResult<PostfachZugeordnet>.Failed(PostfachImportFailure.ZielNichtGefunden);
        }

        var person = Person();

        // One decision at a time: two people choosing different Mandanten at once must not leave a Beleg in both.
        await using var sperre = await PostfachImportSperre.FuerZuordnungAsync(datenbank, zuordnung.Id, cancellationToken);
        if (sperre is null || !await NochOffenAsync(zuordnung.Id, cancellationToken))
        {
            return PostfachImportResult<PostfachZugeordnet>.Failed(PostfachImportFailure.SchonEntschieden);
        }

        var (geholt, fehler) = await HolenAsync<PostfachZugeordnet>(zuordnung, sammelordner, cancellationToken);
        if (geholt is null)
        {
            return fehler!;
        }

        PostfachImportAbgelegt abgelegt;
        await using (geholt.Spool)
        {
            var mail = new PostfachImportMail(
                zuordnung.NachrichtKennung, zuordnung.EmpfangenAm, zuordnung.Absender, zuordnung.Betreff, zuordnung.ErfasstAm, zuordnung.AnhangKennung, zuordnung.Dateiname, zuordnung.Groesse, zuordnung.Art);
            abgelegt = await PostfachImportAblage.InMandantAsync(scopes, mandantId, geholt.Spool.OpenContent(), zuordnung.Dateiname, null, mail, PostfachZuordnungsart.Person, erkennen: true, cancellationToken);
        }

        if (abgelegt.Neu)
        {
            anstoesse.Erkennungen(mandantId);
        }

        var jetzt = time.GetUtcNow();
        await AendernAsync<PostfachZuordnung>(zuordnung.Id, entry => entry.Zuordnen(mandantId, jetzt, person), cancellationToken);
        LogAssigned(logger, zuordnung.Id, mandantId, abgelegt.BelegId);
        return PostfachImportResult<PostfachZugeordnet>.Ok(new PostfachZugeordnet(mandantId, abgelegt.BelegId));
    }

    public async Task<PostfachImportResult<bool>> VerwerfenAsync(Guid zuordnungId, CancellationToken cancellationToken)
    {
        var (zuordnung, _) = await ZuordnungAsync(zuordnungId, cancellationToken);
        if (zuordnung is null)
        {
            return PostfachImportResult<bool>.Failed(PostfachImportFailure.NotFound);
        }

        if (!zuordnung.Offen)
        {
            return PostfachImportResult<bool>.Failed(PostfachImportFailure.SchonEntschieden);
        }

        var person = Person();
        await using var sperre = await PostfachImportSperre.FuerZuordnungAsync(datenbank, zuordnung.Id, cancellationToken);
        if (sperre is null || !await NochOffenAsync(zuordnung.Id, cancellationToken))
        {
            return PostfachImportResult<bool>.Failed(PostfachImportFailure.SchonEntschieden);
        }

        var jetzt = time.GetUtcNow();
        await AendernAsync<PostfachZuordnung>(zuordnung.Id, entry => entry.Verwerfen(jetzt, person), cancellationToken);
        LogDiscarded(logger, zuordnung.Id);
        return PostfachImportResult<bool>.Ok(true);
    }

    public async Task<PostfachImportResult<PostfachZuordnungDatei>> ZuordnungDateiAsync(Guid zuordnungId, CancellationToken cancellationToken)
    {
        var (zuordnung, sammelordner) = await ZuordnungAsync(zuordnungId, cancellationToken);
        if (zuordnung is null || sammelordner is null)
        {
            return PostfachImportResult<PostfachZuordnungDatei>.Failed(PostfachImportFailure.NotFound);
        }

        if (!zuordnung.Offen)
        {
            return PostfachImportResult<PostfachZuordnungDatei>.Failed(PostfachImportFailure.SchonEntschieden);
        }

        var (geholt, fehler) = await HolenAsync<PostfachZuordnungDatei>(zuordnung, sammelordner, cancellationToken);
        if (geholt is null)
        {
            return fehler!;
        }

        // The temporary file goes with the stream once the answer is sent; nothing is kept.
        return PostfachImportResult<PostfachZuordnungDatei>.Ok(new PostfachZuordnungDatei(geholt.Spool.OpenContent(), geholt.MediaType, zuordnung.Dateiname, geholt.Spool.Sha256));
    }

    /// <summary>Whether nobody decided about the waiting attachment yet – asked again once its lock is held.</summary>
    private Task<bool> NochOffenAsync(Guid zuordnungId, CancellationToken cancellationToken) =>
        context.Set<PostfachZuordnung>().AsNoTracking().AnyAsync(entry => entry.Id == zuordnungId && entry.Stand == PostfachZuordnungStand.Offen, cancellationToken);

    /// <summary>
    /// An attachment that waits, with its shared folder – only for a person working in every Mandant of the folder and asking
    /// through one of them; for anyone else, and for the background run, it does not exist.
    /// </summary>
    private async Task<(PostfachZuordnung? Zuordnung, PostfachSammelordner? Sammelordner)> ZuordnungAsync(Guid zuordnungId, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        if (actors.Current is not { Kind: AuditActorKind.User, Id: { } userId })
        {
            return (null, null);
        }

        var zuordnung = await context.Set<PostfachZuordnung>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == zuordnungId, cancellationToken);
        if (zuordnung is null)
        {
            return (null, null);
        }

        var sammelordner = await context.Set<PostfachSammelordner>().AsNoTracking()
            .Include(entry => entry.Mandanten)
            .SingleAsync(entry => entry.Id == zuordnung.SammelordnerId, cancellationToken);
        var teilnehmer = sammelordner.Mandanten.Select(entry => entry.MandantId).ToHashSet();
        if (!teilnehmer.Contains(mandantId))
        {
            return (null, null);
        }

        var meine = (await mandanten.ListForUserAsync(userId, cancellationToken)).Select(mandant => mandant.Id).ToHashSet();
        return teilnehmer.IsSubsetOf(meine) ? (zuordnung, sammelordner) : (null, null);
    }

    /// <summary>An attachment fetched from the mailbox again and checked by its content; the caller disposes <see cref="Spool"/>.</summary>
    private sealed record Geholt(UploadSpool Spool, string MediaType);

    /// <summary>Fetches the file of an attachment that waits from the mailbox of its shared folder, or says why it cannot.</summary>
    private async Task<(Geholt? Geholt, PostfachImportResult<T>? Fehler)> HolenAsync<T>(PostfachZuordnung zuordnung, PostfachSammelordner sammelordner, CancellationToken cancellationToken)
    {
        var verbindung = await context.Set<PostfachVerbindung>().AsNoTracking().SingleAsync(entry => entry.Id == sammelordner.VerbindungId, cancellationToken);
        if (!verbindung.IstVerbunden)
        {
            return (null, PostfachImportResult<T>.Failed(PostfachImportFailure.PostfachGestoert));
        }

        var (postfach, zugriff, problem) = await OeffnenAsync(verbindung, cancellationToken);
        if (problem is not null)
        {
            return (null, await ZugriffsproblemAsync<T>(verbindung.Id, problem, cancellationToken));
        }

        var geoeffnet = await postfach!.AnhangOeffnenAsync(zugriff!, zuordnung.NachrichtKennung, zuordnung.AnhangKennung, BelegFiles.MaxBytes, cancellationToken);
        if (geoeffnet.Wert is not { } inhalt)
        {
            return geoeffnet.Problem switch
            {
                PostfachProblem.NichtGefunden => (null, PostfachImportResult<T>.Failed(PostfachImportFailure.NichtMehrVorhanden)),
                PostfachProblem.Abgelehnt => (null, PostfachImportResult<T>.Failed(PostfachImportFailure.NichtUebernehmbar)),
                _ => (null, await ZugriffsproblemAsync<T>(verbindung.Id, new Abbruch(geoeffnet.Problem!.Value, geoeffnet.Fehlercode), cancellationToken)),
            };
        }

        UploadSpool spool;
        await using (inhalt)
        {
            try
            {
                spool = await UploadSpool.ReadAsync(inhalt, BelegFiles.MaxBytes, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or HttpRequestException)
            {
                return (null, PostfachImportResult<T>.Failed(PostfachImportFailure.NichtErreichbar));
            }
        }

        var check = UploadCheck.Inspect(zuordnung.Dateiname, spool.Length, spool.Header);
        if (spool.IsTooLarge || check.Problem is not null || check.Kind is not { } kind || BelegFiles.MediaType(kind) is not { } mediaType)
        {
            await spool.DisposeAsync();
            return (null, PostfachImportResult<T>.Failed(PostfachImportFailure.NichtUebernehmbar));
        }

        return (new Geholt(spool, mediaType), null);
    }

    // --- Moving to another Mandant --------------------------------------------------------------------------------------------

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
        // finds it there by its checksum and completes the move. The recognition does not read it anew there.
        PostfachImportAbgelegt abgelegt;
        await using (file.Content)
        {
            abgelegt = await PostfachImportAblage.InMandantAsync(scopes, ziel.Id, file.Content, beleg.FileName, beleg.EingegangenAm, mail, PostfachZuordnungsart.Person, erkennen: false, cancellationToken);
        }

        var geloescht = await belege.DeleteAsync(belegId, eingabe.MitVorschlag, cancellationToken);
        if (geloescht.Failure is { } failure && failure != BelegFailure.NotFound)
        {
            return NichtVerschoben(failure);
        }

        var zeilen = await context.Set<PostfachAnhang>().Where(anhang => anhang.BelegId == belegId).ToListAsync(cancellationToken);
        zeilen.ForEach(zeile => zeile.Verschieben());
        await SpeichernAsync(cancellationToken);
        LogMoved(logger, belegId, ziel.Id, abgelegt.BelegId);
        return PostfachImportResult<PostfachVerschoben>.Ok(new PostfachVerschoben(ziel.Id, abgelegt.BelegId));
    }

    private static PostfachImportResult<PostfachVerschoben> NichtVerschoben(BelegFailure grund) => grund switch
    {
        BelegFailure.NotFound => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NotFound),
        BelegFailure.Conflict => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.Conflict),
        BelegFailure.VorschlagDerErkennung => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.VorschlagDerErkennung),
        _ => PostfachImportResult<PostfachVerschoben>.Failed(PostfachImportFailure.NichtVerschiebbar, PostfachTexte.NichtVerschiebbar(grund)),
    };

    /// <summary>The mail the Beleg was taken over from (or else the first one that named it), null when none did.</summary>
    private async Task<PostfachImportMail?> MitgenommenAsync(Guid belegId, CancellationToken cancellationToken)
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
            .Select(entry => new PostfachImportMail(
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
        await SpeichernAsync(cancellationToken);
    }

    /// <summary>The person acting; changes of a person are never made by the system.</summary>
    private Guid Person() =>
        actors.Current is { Kind: AuditActorKind.User, Id: { } id } ? id : throw new InvalidOperationException("Only a signed-in person decides about what came from the mailbox.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach of Mandant {MandantId} fetched: {Folders} folders, {FoldersRead} read to their end, {Mails} new mails, {Belege} Belege, {NotTakenOver} not taken over, {ToAssign} to assign, {ElapsedMs} ms.")]
    private static partial void LogFetched(ILogger logger, Guid mandantId, int folders, int foldersRead, int mails, int belege, int notTakenOver, int toAssign, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId} no longer accepts the consent ({Code}); it waits to be connected again.")]
    private static partial void LogConnectionDisturbed(ILogger logger, Guid verbindungId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId} gave no answer for folder {OrdnerId}: {Problem} ({Code}); the next run tries again.")]
    private static partial void LogConnectionFailed(ILogger logger, Guid verbindungId, Guid? ordnerId, string problem, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach folder {OrdnerId} could not be read: {Problem} ({Code}).")]
    private static partial void LogFolderFailed(ILogger logger, Guid ordnerId, string problem, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "A mail listed in Postfach folder {OrdnerId} was gone when it was read; nothing recorded.")]
    private static partial void LogMailGone(ILogger logger, Guid ordnerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shared Postfach folder {SammelordnerId} is being read by another fetch; left to that one.")]
    private static partial void LogSharedFolderBusy(ILogger logger, Guid sammelordnerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shared Postfach folder {SammelordnerId}: an attachment could not be judged; its mail waits for a later run.")]
    private static partial void LogSharedFolderNotJudged(ILogger logger, Guid sammelordnerId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shared Postfach folder {SammelordnerId}: a mail was looked at ({Outcome}, {Waiting} waiting for a person).")]
    private static partial void LogSharedMailLooked(ILogger logger, Guid sammelordnerId, string outcome, int waiting);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shared Postfach folder {SammelordnerId}: an attachment was stored as Beleg {BelegId} where its text confirmed the Mandant.")]
    private static partial void LogSharedStored(ILogger logger, Guid sammelordnerId, Guid belegId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach attachment waiting as {ZuordnungId} was assigned by a person to Mandant {MandantId} as Beleg {BelegId}.")]
    private static partial void LogAssigned(ILogger logger, Guid zuordnungId, Guid mandantId, Guid belegId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach attachment waiting as {ZuordnungId} was found to be no Beleg by a person.")]
    private static partial void LogDiscarded(ILogger logger, Guid zuordnungId);

    [LoggerMessage(Level = LogLevel.Information, Message = "The Postfach hint of Beleg {BelegId} was dismissed by a person.")]
    private static partial void LogHintDismissed(ILogger logger, Guid belegId);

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
