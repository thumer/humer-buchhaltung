using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <remarks>
/// <para>
/// The request of an administrator opens no Mandant, so the folders of a Mandant are read and written in a scope of its
/// own that opens exactly that Mandant (like the seeders). Only whether a folder of one connection is assigned anywhere is
/// asked past the filter by Mandant, limited to that connection and to assigned folders, and only for the Mandant and the
/// identifier of the folder.
/// </para>
/// <para>
/// A folder is either one Mandant's or shared by several (<see cref="PostfachSammelordner"/>), never both. The two tables
/// cannot share a unique index, so whoever gives a folder away checks both under a lock per connection
/// (<see cref="PostfachOrdnerSperre"/>) and saves before releasing it; the unique index of each table stays the last line of
/// defence. Of what waits in a shared folder the administration shows only the number.
/// </para>
/// <para>
/// Connecting stores the token before the row says „Verbunden“: if storing fails, nothing is saved; if saving fails
/// afterwards, the token is forgotten again unless the row was connected before (then the new token replaced a working
/// one and the row is still right). Disconnecting removes the token before the row says „Getrennt“; if the secret store
/// cannot be reached, the row stays as it was.
/// </para>
/// <para>
/// Logs carry identifiers, states and short codes only: never the account, a folder path, a state, a code or a token.
/// </para>
/// </remarks>
internal sealed partial class PostfachVerwaltungService(
    AppDbContext context,
    IServiceScopeFactory scopeFactory,
    IPostfachAnmeldung anmeldung,
    IGeheimnisspeicher geheimnisse,
    IEnumerable<IPostfach> postfaecher,
    IActorProvider actors,
    IAssistentModell modell,
    DatabaseConnectionString connectionString,
    IOptions<PostfachOptions> options,
    TimeProvider time,
    ILogger<PostfachVerwaltungService> logger) : IPostfachVerwaltungService
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private static readonly PostfachAnbieter[] AlleAnbieter = [PostfachAnbieter.Microsoft, PostfachAnbieter.Google];

    private static readonly TimeZoneInfo Wien =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Vienna", out var vienna) ? vienna
        : TimeZoneInfo.TryFindSystemTimeZoneById("W. Europe Standard Time", out var westEurope) ? westEurope
        : TimeZoneInfo.Utc;

    private Guid AdministratorId =>
        actors.Current is { Kind: AuditActorKind.User, Id: { } id }
            ? id
            : throw new InvalidOperationException("The administration of mailboxes is used by a signed-in administrator only.");

    public async Task<PostfachVerwaltungView> UebersichtAsync(CancellationToken cancellationToken)
    {
        var mandanten = await context.Mandanten.AsNoTracking()
            .OrderBy(mandant => mandant.Name)
            .Select(mandant => new { mandant.Id, mandant.Name })
            .ToListAsync(cancellationToken);
        var verbindungen = await context.Set<PostfachVerbindung>().AsNoTracking()
            .OrderByDescending(verbindung => verbindung.VerbundenAm)
            .ToListAsync(cancellationToken);
        var konten = verbindungen.ToDictionary(verbindung => verbindung.Id, verbindung => verbindung.Konto);

        var ordnerJeMandant = new List<PostfachMandantView>(mandanten.Count);
        var aktiveJeVerbindung = new Dictionary<Guid, int>();
        foreach (var mandant in mandanten)
        {
            var ordner = await AktiveOrdnerAsync(mandant.Id, cancellationToken);
            foreach (var eintrag in ordner)
            {
                aktiveJeVerbindung[eintrag.VerbindungId] = aktiveJeVerbindung.GetValueOrDefault(eintrag.VerbindungId) + 1;
            }

            ordnerJeMandant.Add(new PostfachMandantView(
                mandant.Id,
                mandant.Name,
                [.. ordner.Select(eintrag => ToView(eintrag, konten.GetValueOrDefault(eintrag.VerbindungId, string.Empty)))]));
        }

        var sammelordner = await context.Set<PostfachSammelordner>().AsNoTracking()
            .Include(ordner => ordner.Mandanten)
            .Where(ordner => ordner.GeloestAm == null)
            .OrderBy(ordner => ordner.Pfad)
            .ToListAsync(cancellationToken);
        foreach (var ordner in sammelordner)
        {
            aktiveJeVerbindung[ordner.VerbindungId] = aktiveJeVerbindung.GetValueOrDefault(ordner.VerbindungId) + 1;
        }

        var namen = mandanten.ToDictionary(mandant => mandant.Id, mandant => mandant.Name);
        var sammelordnerViews = new List<PostfachSammelordnerView>(sammelordner.Count);
        foreach (var ordner in sammelordner)
        {
            sammelordnerViews.Add(await ToViewAsync(ordner, konten.GetValueOrDefault(ordner.VerbindungId, string.Empty), namen, cancellationToken));
        }

        var eingerichtet = anmeldung.Eingerichtet;
        var hinweis = PostfachVerwaltungTexte.NichtVerfuegbar(geheimnisse.IsAvailable, eingerichtet.Count > 0);
        var sammelordnerMoeglich = modell.IsAvailable;
        return new PostfachVerwaltungView(
            Verfuegbar: hinweis is null,
            Hinweis: hinweis,
            AbholenAlleMinuten: options.Value.AbholenAlleMinuten,
            Gestoert: verbindungen.Any(verbindung => verbindung.Stand == PostfachStand.Gestoert && aktiveJeVerbindung.GetValueOrDefault(verbindung.Id) > 0),
            Anbieter: [.. AlleAnbieter.Select(anbieter => new PostfachAnbieterView(anbieter, PostfachVerwaltungTexte.AnbieterName(anbieter), eingerichtet.Contains(anbieter)))],
            Verbindungen: [.. verbindungen.Select(verbindung => ToView(verbindung, aktiveJeVerbindung.GetValueOrDefault(verbindung.Id)))],
            Mandanten: ordnerJeMandant,
            Sammelordner: sammelordnerViews,
            SammelordnerMoeglich: sammelordnerMoeglich,
            SammelordnerHinweis: sammelordnerMoeglich ? null : PostfachVerwaltungTexte.SammelordnerOhneSprachmodell);
    }

    public async Task<PostfachVerwaltungResult<PostfachAnmeldungBeginn>> VerbindenBeginnenAsync(PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(anbieter))
        {
            return PostfachVerwaltungResult<PostfachAnmeldungBeginn>.Failed(PostfachVerwaltungFailure.Ungueltig);
        }

        if (!geheimnisse.IsAvailable || !anmeldung.Eingerichtet.Contains(anbieter))
        {
            return PostfachVerwaltungResult<PostfachAnmeldungBeginn>.Failed(PostfachVerwaltungFailure.NichtEingerichtet);
        }

        PostfachAntwort<PostfachAnmeldungBeginn> antwort;
        try
        {
            antwort = await anmeldung.BeginnenAsync(anbieter, AdministratorId, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogGeheimnisspeicherFailed(logger, exception.Code, "begin");
            return PostfachVerwaltungResult<PostfachAnmeldungBeginn>.Failed(PostfachVerwaltungFailure.NichtErreichbar);
        }

        if (antwort.Wert is { } beginn)
        {
            return PostfachVerwaltungResult<PostfachAnmeldungBeginn>.Ok(beginn);
        }

        LogAnmeldungRefused(logger, antwort.Problem, antwort.Fehlercode, "begin");
        return PostfachVerwaltungResult<PostfachAnmeldungBeginn>.Failed(antwort.Problem == PostfachProblem.NichtEingerichtet
            ? PostfachVerwaltungFailure.NichtEingerichtet
            : PostfachVerwaltungFailure.NichtErreichbar);
    }

    public async Task<PostfachVerwaltungResult<PostfachVerbindungView>> VerbindenAbschliessenAsync(string? state, string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(code))
        {
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.Ungueltig);
        }

        var administratorId = AdministratorId;
        PostfachAntwort<PostfachAnmeldungAbschluss> antwort;
        try
        {
            antwort = await anmeldung.AbschliessenAsync(state, code, administratorId, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogGeheimnisspeicherFailed(logger, exception.Code, "complete");
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.NichtErreichbar);
        }

        if (antwort.Wert is not { } abschluss)
        {
            LogAnmeldungRefused(logger, antwort.Problem, antwort.Fehlercode, "complete");
            return Failed<PostfachVerbindungView>(antwort.Problem switch
            {
                PostfachProblem.NichtGefunden => PostfachVerwaltungFailure.AnmeldungAbgelaufen,
                PostfachProblem.AnmeldungUngueltig or PostfachProblem.Abgelehnt => PostfachVerwaltungFailure.AnmeldungAbgelehnt,
                PostfachProblem.NichtEingerichtet => PostfachVerwaltungFailure.NichtEingerichtet,
                _ => PostfachVerwaltungFailure.NichtErreichbar,
            });
        }

        var kontoKennung = abschluss.Konto.Kennung.Trim();
        if (string.IsNullOrEmpty(kontoKennung) || kontoKennung.Length > PostfachVerbindung.KontoKennungMaxLength || string.IsNullOrWhiteSpace(abschluss.Konto.Adresse))
        {
            // The provider named no usable account; nothing is stored.
            LogAnmeldungRefused(logger, PostfachProblem.Abgelehnt, "account", "complete");
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.AnmeldungAbgelehnt);
        }

        var verbindung = await context.Set<PostfachVerbindung>()
            .SingleOrDefaultAsync(candidate => candidate.Anbieter == abschluss.Anbieter && candidate.KontoKennung == kontoKennung, cancellationToken);
        var verbindungId = verbindung?.Id ?? Guid.CreateVersion7();
        var warVerbunden = verbindung?.IstVerbunden == true;

        // First the token, then the row: a row never says „Verbunden“ without a stored token.
        if (await UebernehmenAsync(abschluss.AnmeldungId, verbindungId, cancellationToken) is { } nichtUebernommen)
        {
            return Failed<PostfachVerbindungView>(nichtUebernommen);
        }

        var now = time.GetUtcNow();
        if (verbindung is null)
        {
            verbindung = PostfachVerbindung.Create(verbindungId, abschluss.Anbieter, kontoKennung, abschluss.Konto.Adresse, now, administratorId);
            context.Add(verbindung);
        }
        else
        {
            verbindung.Verbinden(abschluss.Konto.Adresse, now, administratorId);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Another completion for the same account was saved first; its row keeps its own token, this one goes.
            await ZuruecknehmenAsync(verbindungId, abschluss.Anbieter);
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.AnmeldungAbgelaufen);
        }
        catch when (!warVerbunden)
        {
            await ZuruecknehmenAsync(verbindungId, abschluss.Anbieter);
            throw;
        }

        LogConnected(logger, verbindung.Id, verbindung.Anbieter, administratorId);
        return PostfachVerwaltungResult<PostfachVerbindungView>.Ok(ToView(verbindung, await AnzahlAktiveOrdnerAsync(verbindung.Id, cancellationToken)));
    }

    public async Task<PostfachVerwaltungResult<PostfachVerbindungView>> TrennenAsync(Guid verbindungId, CancellationToken cancellationToken)
    {
        var verbindung = await context.Set<PostfachVerbindung>().SingleOrDefaultAsync(candidate => candidate.Id == verbindungId, cancellationToken);
        if (verbindung is null)
        {
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.NotFound);
        }

        var administratorId = AdministratorId;

        // First the token, then the row: a row never says „Getrennt“ while the token is still there.
        PostfachProblem? problem;
        try
        {
            problem = await anmeldung.VergessenAsync(verbindung.Id, verbindung.Anbieter, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogGeheimnisspeicherFailed(logger, exception.Code, "disconnect");
            return Failed<PostfachVerbindungView>(PostfachVerwaltungFailure.NichtErreichbar);
        }

        if (problem is { } nichtVergessen)
        {
            LogAnmeldungRefused(logger, nichtVergessen, null, "disconnect");
            return Failed<PostfachVerbindungView>(nichtVergessen == PostfachProblem.NichtEingerichtet
                ? PostfachVerwaltungFailure.NichtEingerichtet
                : PostfachVerwaltungFailure.NichtErreichbar);
        }

        verbindung.Trennen(time.GetUtcNow());
        await context.SaveChangesAsync(cancellationToken);
        LogDisconnected(logger, verbindung.Id, administratorId);
        return PostfachVerwaltungResult<PostfachVerbindungView>.Ok(ToView(verbindung, await AnzahlAktiveOrdnerAsync(verbindung.Id, cancellationToken)));
    }

    public async Task<PostfachVerwaltungResult<IReadOnlyList<PostfachOrdnerWahl>>> OrdnerListeAsync(Guid verbindungId, CancellationToken cancellationToken)
    {
        var verbindung = await context.Set<PostfachVerbindung>().SingleOrDefaultAsync(candidate => candidate.Id == verbindungId, cancellationToken);
        if (verbindung is null)
        {
            return Failed<IReadOnlyList<PostfachOrdnerWahl>>(PostfachVerwaltungFailure.NotFound);
        }

        if (!verbindung.IstVerbunden)
        {
            return Failed<IReadOnlyList<PostfachOrdnerWahl>>(PostfachVerwaltungFailure.NichtVerbunden);
        }

        var (liste, failure) = await OrdnerImPostfachAsync(verbindung, cancellationToken);
        if (liste is null)
        {
            return Failed<IReadOnlyList<PostfachOrdnerWahl>>(failure);
        }

        var vergeben = await VergebenAsync(verbindung.Id, cancellationToken);
        var mandantIds = vergeben.Select(eintrag => eintrag.MandantId).Distinct().ToList();
        var namen = await context.Mandanten.AsNoTracking()
            .Where(mandant => mandantIds.Contains(mandant.Id))
            .ToDictionaryAsync(mandant => mandant.Id, mandant => mandant.Name, cancellationToken);
        var inhaber = vergeben
            .GroupBy(eintrag => eintrag.OrdnerKennung, StringComparer.Ordinal)
            .ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.First().MandantId, StringComparer.Ordinal);
        var gemeinsam = (await context.Set<PostfachSammelordner>().AsNoTracking()
                .Where(ordner => ordner.VerbindungId == verbindung.Id && ordner.GeloestAm == null)
                .Select(ordner => ordner.OrdnerKennung)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);

        IReadOnlyList<PostfachOrdnerWahl> wahl =
        [
            .. liste.Select(eintrag => gemeinsam.Contains(eintrag.Kennung)
                ? new PostfachOrdnerWahl(eintrag.Kennung, eintrag.Pfad, null, null, Gemeinsam: true)
                : inhaber.TryGetValue(eintrag.Kennung, out var mandantId)
                    ? new PostfachOrdnerWahl(eintrag.Kennung, eintrag.Pfad, mandantId, namen.GetValueOrDefault(mandantId), Gemeinsam: false)
                    : new PostfachOrdnerWahl(eintrag.Kennung, eintrag.Pfad, null, null, Gemeinsam: false)),
        ];
        return PostfachVerwaltungResult<IReadOnlyList<PostfachOrdnerWahl>>.Ok(wahl);
    }

    public async Task<PostfachVerwaltungResult<PostfachOrdnerView>> OrdnerZuordnenAsync(Guid mandantId, PostfachOrdnerZuordnen eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        if (!await context.Mandanten.AnyAsync(mandant => mandant.Id == mandantId, cancellationToken))
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NotFound);
        }

        var verbindung = await context.Set<PostfachVerbindung>().SingleOrDefaultAsync(candidate => candidate.Id == eingabe.VerbindungId, cancellationToken);
        if (verbindung is null)
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NotFound);
        }

        if (!verbindung.IstVerbunden)
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NichtVerbunden);
        }

        var kennung = eingabe.OrdnerKennung;
        var heute = Heute();
        var abholenAb = eingabe.AbholenAb ?? heute;
        if (string.IsNullOrWhiteSpace(kennung) || kennung.Length > PostfachOrdner.OrdnerKennungMaxLength || abholenAb > heute)
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.Ungueltig);
        }

        // The path comes from the mailbox, never from the request.
        var (liste, failure) = await OrdnerImPostfachAsync(verbindung, cancellationToken);
        if (liste is null)
        {
            return Failed<PostfachOrdnerView>(failure);
        }

        var eintrag = liste.FirstOrDefault(candidate => string.Equals(candidate.Kennung, kennung, StringComparison.Ordinal));
        if (eintrag is null || string.IsNullOrWhiteSpace(eintrag.Pfad))
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.OrdnerNichtGefunden);
        }

        // Check and save under the lock of the connection: the folder may meanwhile become a shared folder.
        await using var sperre = await PostfachOrdnerSperre.HolenAsync(connectionString, verbindung.Id, cancellationToken);
        if (sperre is null)
        {
            LogLockBusy(logger, verbindung.Id);
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NichtErreichbar);
        }

        if (await IstSammelordnerAsync(verbindung.Id, kennung, cancellationToken)
            || (await VergebenAsync(verbindung.Id, cancellationToken, kennung)).Any(vergeben => vergeben.MandantId != mandantId))
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.OrdnerVergeben);
        }

        var administratorId = AdministratorId;
        var now = time.GetUtcNow();
        await using var eigener = scopeFactory.CreateAsyncScope();
        eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var daten = eigener.ServiceProvider.GetRequiredService<AppDbContext>();

        // An assigned row gets the new day; a released one of the same folder continues, so nothing is fetched twice.
        var vorhanden = (await daten.Set<PostfachOrdner>()
                .Where(ordner => ordner.VerbindungId == verbindung.Id && ordner.OrdnerKennung == kennung)
                .ToListAsync(cancellationToken))
            .Where(ordner => string.Equals(ordner.OrdnerKennung, kennung, StringComparison.Ordinal))
            .ToList();
        var zeile = vorhanden.FirstOrDefault(ordner => ordner.Aktiv) ?? vorhanden.OrderByDescending(ordner => ordner.GeloestAm).FirstOrDefault();
        if (zeile is null)
        {
            zeile = PostfachOrdner.Create(Guid.CreateVersion7(), mandantId, verbindung.Id, kennung, eintrag.Pfad, abholenAb, now, administratorId);
            daten.Add(zeile);
        }
        else
        {
            zeile.Zuordnen(eintrag.Pfad, abholenAb, now, administratorId);
        }

        try
        {
            await daten.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // Another administrator assigned the folder at the same moment; the database let only one of them through.
            LogOrdnerTaken(logger, mandantId, verbindung.Id);
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.OrdnerVergeben);
        }

        LogOrdnerAssigned(logger, zeile.Id, mandantId, verbindung.Id, administratorId);
        return PostfachVerwaltungResult<PostfachOrdnerView>.Ok(ToView(zeile, verbindung.Konto));
    }

    public async Task<PostfachVerwaltungResult<PostfachOrdnerView>> OrdnerLoesenAsync(Guid mandantId, Guid ordnerId, CancellationToken cancellationToken)
    {
        if (!await context.Mandanten.AnyAsync(mandant => mandant.Id == mandantId, cancellationToken))
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NotFound);
        }

        var administratorId = AdministratorId;
        await using var eigener = scopeFactory.CreateAsyncScope();
        eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var daten = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
        var ordner = await daten.Set<PostfachOrdner>().SingleOrDefaultAsync(candidate => candidate.Id == ordnerId, cancellationToken);
        if (ordner is null)
        {
            return Failed<PostfachOrdnerView>(PostfachVerwaltungFailure.NotFound);
        }

        ordner.Loesen(time.GetUtcNow());
        await daten.SaveChangesAsync(cancellationToken);
        LogOrdnerReleased(logger, ordner.Id, mandantId, administratorId);

        var konto = await context.Set<PostfachVerbindung>().AsNoTracking()
            .Where(verbindung => verbindung.Id == ordner.VerbindungId)
            .Select(verbindung => verbindung.Konto)
            .SingleAsync(cancellationToken);
        return PostfachVerwaltungResult<PostfachOrdnerView>.Ok(ToView(ordner, konto));
    }

    public async Task<PostfachVerwaltungResult<PostfachSammelordnerView>> SammelordnerEinrichtenAsync(PostfachSammelordnerEinrichten eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);

        // Whose a Beleg of a shared folder is, the language model judges per attachment; without it nothing could be sorted.
        if (!modell.IsAvailable)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.SprachmodellFehlt);
        }

        var verbindung = await context.Set<PostfachVerbindung>().SingleOrDefaultAsync(candidate => candidate.Id == eingabe.VerbindungId, cancellationToken);
        if (verbindung is null)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.NotFound);
        }

        var mandantIds = (eingabe.MandantIds ?? []).Distinct().ToList();
        var kennung = eingabe.OrdnerKennung;
        var heute = Heute();
        var abholenAb = eingabe.AbholenAb ?? heute;
        if (mandantIds.Count == 0 || mandantIds.Contains(Guid.Empty)
            || string.IsNullOrWhiteSpace(kennung) || kennung.Length > PostfachOrdner.OrdnerKennungMaxLength || abholenAb > heute)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.Ungueltig);
        }

        var namen = await NamenAsync(mandantIds, cancellationToken);
        if (namen.Count != mandantIds.Count)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.NotFound);
        }

        // Changing the Mandanten or the day of a shared folder in use needs no mailbox: it keeps its stored path, so the
        // change works while the connection is disturbed. A new or released one takes its path from the mailbox, never
        // from the request; reading it before the lock keeps the lock short.
        string? pfad = null;
        if (!await IstSammelordnerAsync(verbindung.Id, kennung, cancellationToken))
        {
            (pfad, var failure) = await PfadImPostfachAsync(verbindung, kennung, cancellationToken);
            if (pfad is null)
            {
                return Failed<PostfachSammelordnerView>(failure);
            }
        }

        // Check and save under the lock of the connection: the folder may meanwhile be assigned to a Mandant.
        await using var sperre = await PostfachOrdnerSperre.HolenAsync(connectionString, verbindung.Id, cancellationToken);
        if (sperre is null)
        {
            LogLockBusy(logger, verbindung.Id);
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.NichtErreichbar);
        }

        if ((await VergebenAsync(verbindung.Id, cancellationToken, kennung)).Count > 0)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.OrdnerVergeben);
        }

        // A shared folder in use gets its new Mandanten and day; a released one of the same folder continues, so that no
        // mail is looked at twice.
        var vorhanden = (await context.Set<PostfachSammelordner>()
                .Include(ordner => ordner.Mandanten)
                .Where(ordner => ordner.VerbindungId == verbindung.Id && ordner.OrdnerKennung == kennung)
                .ToListAsync(cancellationToken))
            .Where(ordner => string.Equals(ordner.OrdnerKennung, kennung, StringComparison.Ordinal))
            .ToList();
        var zeile = vorhanden.FirstOrDefault(ordner => ordner.Aktiv) ?? vorhanden.OrderByDescending(ordner => ordner.GeloestAm).FirstOrDefault();
        if (zeile is { Aktiv: true })
        {
            pfad = zeile.Pfad;
        }
        else if (pfad is null)
        {
            // Released by someone else since it was looked at: like any re-activation, the path comes from the mailbox.
            (pfad, var failure) = await PfadImPostfachAsync(verbindung, kennung, cancellationToken);
            if (pfad is null)
            {
                return Failed<PostfachSammelordnerView>(failure);
            }
        }

        var administratorId = AdministratorId;
        var now = time.GetUtcNow();
        if (zeile is null)
        {
            zeile = PostfachSammelordner.Create(Guid.CreateVersion7(), verbindung.Id, kennung, pfad, abholenAb, mandantIds, now, administratorId);
            context.Add(zeile);
        }
        else
        {
            zeile.Einrichten(pfad, abholenAb, mandantIds, now, administratorId);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            // The last line of defence: the folder was set up as shared at the same moment past the lock.
            LogSammelordnerTaken(logger, verbindung.Id);
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.OrdnerVergeben);
        }

        LogSammelordnerSetUp(logger, zeile.Id, verbindung.Id, mandantIds.Count, administratorId);
        return PostfachVerwaltungResult<PostfachSammelordnerView>.Ok(await ToViewAsync(zeile, verbindung.Konto, namen, cancellationToken));
    }

    public async Task<PostfachVerwaltungResult<PostfachSammelordnerView>> SammelordnerLoesenAsync(Guid sammelordnerId, CancellationToken cancellationToken)
    {
        var ordner = await context.Set<PostfachSammelordner>()
            .Include(candidate => candidate.Mandanten)
            .SingleOrDefaultAsync(candidate => candidate.Id == sammelordnerId, cancellationToken);
        if (ordner is null)
        {
            return Failed<PostfachSammelordnerView>(PostfachVerwaltungFailure.NotFound);
        }

        var administratorId = AdministratorId;
        ordner.Loesen(time.GetUtcNow());
        await context.SaveChangesAsync(cancellationToken);
        LogSammelordnerReleased(logger, ordner.Id, administratorId);

        var konto = await context.Set<PostfachVerbindung>().AsNoTracking()
            .Where(verbindung => verbindung.Id == ordner.VerbindungId)
            .Select(verbindung => verbindung.Konto)
            .SingleAsync(cancellationToken);
        var namen = await NamenAsync([.. ordner.Mandanten.Select(mandant => mandant.MandantId)], cancellationToken);
        return PostfachVerwaltungResult<PostfachSammelordnerView>.Ok(await ToViewAsync(ordner, konto, namen, cancellationToken));
    }

    private static PostfachVerwaltungResult<T> Failed<T>(PostfachVerwaltungFailure failure) => PostfachVerwaltungResult<T>.Failed(failure);

    private static PostfachVerbindungView ToView(PostfachVerbindung verbindung, int aktiveOrdner) =>
        new(
            verbindung.Id,
            verbindung.Anbieter,
            PostfachVerwaltungTexte.AnbieterName(verbindung.Anbieter),
            verbindung.Konto,
            verbindung.Stand,
            PostfachVerwaltungTexte.StandText(verbindung.Stand),
            PostfachVerwaltungTexte.VerbindungHinweis(verbindung.Stand, verbindung.LetzterFehler),
            verbindung.VerbundenAm,
            verbindung.GetrenntAm,
            verbindung.LetzterErfolgAm,
            aktiveOrdner);

    private static PostfachOrdnerView ToView(PostfachOrdner ordner, string konto) =>
        new(ordner.Id, ordner.VerbindungId, konto, ordner.Pfad, ordner.AbholenAb, ordner.LetzterAbrufAm, PostfachVerwaltungTexte.OrdnerHinweis(ordner.LetzterFehler));

    private DateOnly Heute() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Wien).DateTime);

    /// <summary>The assigned folders of one Mandant, read in a scope that opens exactly that Mandant.</summary>
    private async Task<List<PostfachOrdner>> AktiveOrdnerAsync(Guid mandantId, CancellationToken cancellationToken)
    {
        await using var eigener = scopeFactory.CreateAsyncScope();
        eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        return await eigener.ServiceProvider.GetRequiredService<AppDbContext>().Set<PostfachOrdner>().AsNoTracking()
            .Where(ordner => ordner.GeloestAm == null)
            .OrderBy(ordner => ordner.Pfad)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Which Mandant has which folder of this connection (or only this folder) assigned. Past the filter by Mandant on
    /// purpose – a folder belongs to one Mandant whoever asks –, limited to the connection and to assigned folders.
    /// </summary>
    private async Task<List<(string OrdnerKennung, Guid MandantId)>> VergebenAsync(Guid verbindungId, CancellationToken cancellationToken, string? kennung = null)
    {
        var abfrage = context.Set<PostfachOrdner>().IgnoreQueryFilters().AsNoTracking()
            .Where(ordner => ordner.VerbindungId == verbindungId && ordner.GeloestAm == null);
        if (kennung is not null)
        {
            abfrage = abfrage.Where(ordner => ordner.OrdnerKennung == kennung);
        }

        var zeilen = await abfrage.Select(ordner => new { ordner.OrdnerKennung, ordner.MandantId }).ToListAsync(cancellationToken);
        return [.. zeilen.Select(zeile => (zeile.OrdnerKennung, zeile.MandantId))];
    }

    /// <summary>The folders in use of a connection: those of one Mandant and the shared ones.</summary>
    private async Task<int> AnzahlAktiveOrdnerAsync(Guid verbindungId, CancellationToken cancellationToken) =>
        await context.Set<PostfachOrdner>().IgnoreQueryFilters()
            .CountAsync(ordner => ordner.VerbindungId == verbindungId && ordner.GeloestAm == null, cancellationToken)
        + await context.Set<PostfachSammelordner>()
            .CountAsync(ordner => ordner.VerbindungId == verbindungId && ordner.GeloestAm == null, cancellationToken);

    /// <summary>The path of a folder as the mailbox names it; only a connected mailbox is asked.</summary>
    private async Task<(string? Pfad, PostfachVerwaltungFailure Failure)> PfadImPostfachAsync(PostfachVerbindung verbindung, string kennung, CancellationToken cancellationToken)
    {
        if (!verbindung.IstVerbunden)
        {
            return (null, PostfachVerwaltungFailure.NichtVerbunden);
        }

        var (liste, failure) = await OrdnerImPostfachAsync(verbindung, cancellationToken);
        if (liste is null)
        {
            return (null, failure);
        }

        var eintrag = liste.FirstOrDefault(candidate => string.Equals(candidate.Kennung, kennung, StringComparison.Ordinal));
        return eintrag is null || string.IsNullOrWhiteSpace(eintrag.Pfad)
            ? (null, PostfachVerwaltungFailure.OrdnerNichtGefunden)
            : (eintrag.Pfad, PostfachVerwaltungFailure.NotFound);
    }

    private Task<bool> IstSammelordnerAsync(Guid verbindungId, string kennung, CancellationToken cancellationToken) =>
        context.Set<PostfachSammelordner>().AsNoTracking()
            .AnyAsync(ordner => ordner.VerbindungId == verbindungId && ordner.OrdnerKennung == kennung && ordner.GeloestAm == null, cancellationToken);

    private Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid> mandantIds, CancellationToken cancellationToken) =>
        context.Mandanten.AsNoTracking()
            .Where(mandant => mandantIds.Contains(mandant.Id))
            .ToDictionaryAsync(mandant => mandant.Id, mandant => mandant.Name, cancellationToken);

    /// <summary>
    /// What the page shows of a shared folder: its Mandanten in order, and of what waits only the number. The hint names a
    /// folder error, and that nobody can decide what waits when no active user is assigned to every one of its Mandanten.
    /// </summary>
    private async Task<PostfachSammelordnerView> ToViewAsync(PostfachSammelordner ordner, string konto, IReadOnlyDictionary<Guid, string> namen, CancellationToken cancellationToken)
    {
        var mandantIds = ordner.Mandanten.OrderBy(mandant => mandant.Reihenfolge).Select(mandant => mandant.MandantId).ToList();
        var wartend = await context.Set<PostfachZuordnung>().AsNoTracking()
            .CountAsync(zuordnung => zuordnung.SammelordnerId == ordner.Id && zuordnung.Stand == PostfachZuordnungStand.Offen, cancellationToken);
        var niemandFuerAlle = !await JemandFuerAlleAsync(mandantIds, cancellationToken);
        return new PostfachSammelordnerView(
            ordner.Id,
            ordner.VerbindungId,
            ordner.OrdnerKennung,
            konto,
            ordner.Pfad,
            ordner.AbholenAb,
            ordner.LetzterAbrufAm,
            PostfachVerwaltungTexte.SammelordnerHinweis(ordner.LetzterFehler, niemandFuerAlle),
            [.. mandantIds.Select(mandantId => new PostfachSammelordnerMandantView(mandantId, namen.GetValueOrDefault(mandantId, string.Empty)))],
            wartend);
    }

    /// <summary>Whether an active user is assigned to every one of these Mandanten (only such a person sees what waits).</summary>
    private async Task<bool> JemandFuerAlleAsync(IReadOnlyCollection<Guid> mandantIds, CancellationToken cancellationToken)
    {
        if (mandantIds.Count == 0)
        {
            return false;
        }

        var zuordnungen = await context.MandantAccess.AsNoTracking()
            .Where(access => mandantIds.Contains(access.MandantId))
            .Select(access => new { access.UserId, access.MandantId })
            .ToListAsync(cancellationToken);
        var kandidaten = zuordnungen
            .GroupBy(access => access.UserId)
            .Where(gruppe => gruppe.Select(access => access.MandantId).Distinct().Count() == mandantIds.Count)
            .Select(gruppe => gruppe.Key)
            .ToList();
        if (kandidaten.Count == 0)
        {
            return false;
        }

        var now = time.GetUtcNow();
        var personen = await context.Users.AsNoTracking().Where(user => kandidaten.Contains(user.Id)).ToListAsync(cancellationToken);
        return personen.Exists(person => !person.IsDeactivatedAt(now));
    }

    /// <summary>The folders of the mailbox; a consent that no longer holds marks the connection as disturbed.</summary>
    private async Task<(IReadOnlyList<PostfachOrdnerEintrag>? Liste, PostfachVerwaltungFailure Failure)> OrdnerImPostfachAsync(PostfachVerbindung verbindung, CancellationToken cancellationToken)
    {
        var postfach = postfaecher.FirstOrDefault(candidate => candidate.Anbieter == verbindung.Anbieter);
        if (postfach is null)
        {
            return (null, PostfachVerwaltungFailure.NichtEingerichtet);
        }

        PostfachAntwort<PostfachZugriff> zugriff;
        try
        {
            zugriff = await anmeldung.ZugriffAsync(verbindung.Id, verbindung.Anbieter, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogGeheimnisspeicherFailed(logger, exception.Code, "access");
            return (null, PostfachVerwaltungFailure.NichtErreichbar);
        }

        if (zugriff.Wert is null)
        {
            return (null, await ProblemAsync(verbindung, zugriff.Problem, zugriff.Fehlercode, cancellationToken));
        }

        var ordner = await postfach.OrdnerAsync(zugriff.Wert, cancellationToken);
        return ordner.Wert is { } liste
            ? (liste, default)
            : (null, await ProblemAsync(verbindung, ordner.Problem, ordner.Fehlercode, cancellationToken));
    }

    private async Task<PostfachVerwaltungFailure> ProblemAsync(PostfachVerbindung verbindung, PostfachProblem? problem, string? fehlercode, CancellationToken cancellationToken)
    {
        LogMailboxFailed(logger, verbindung.Id, problem, fehlercode);
        switch (problem)
        {
            case PostfachProblem.AnmeldungUngueltig:
                verbindung.Stoeren(PostfachFehlercode.Kurz(fehlercode) ?? nameof(PostfachProblem.AnmeldungUngueltig), time.GetUtcNow());
                await context.SaveChangesAsync(cancellationToken);
                return PostfachVerwaltungFailure.NichtVerbunden;
            case PostfachProblem.NichtEingerichtet:
                return PostfachVerwaltungFailure.NichtEingerichtet;
            default:
                return PostfachVerwaltungFailure.NichtErreichbar;
        }
    }

    /// <summary>Stores what the completed sign-in holds as the token of the connection. Null when it is stored.</summary>
    private async Task<PostfachVerwaltungFailure?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken)
    {
        PostfachProblem? problem;
        try
        {
            problem = await anmeldung.UebernehmenAsync(anmeldungId, verbindungId, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogGeheimnisspeicherFailed(logger, exception.Code, "store");
            return PostfachVerwaltungFailure.NichtErreichbar;
        }

        if (problem is null)
        {
            return null;
        }

        LogAnmeldungRefused(logger, problem, null, "store");
        return problem switch
        {
            PostfachProblem.NichtGefunden => PostfachVerwaltungFailure.AnmeldungAbgelaufen,
            PostfachProblem.NichtEingerichtet => PostfachVerwaltungFailure.NichtEingerichtet,
            _ => PostfachVerwaltungFailure.NichtErreichbar,
        };
    }

    /// <summary>Forgets a token that no row came to stand for; a failure here is logged, the original outcome stands.</summary>
    private async Task ZuruecknehmenAsync(Guid verbindungId, PostfachAnbieter anbieter)
    {
        try
        {
            if (await anmeldung.VergessenAsync(verbindungId, anbieter, CancellationToken.None) is { } problem)
            {
                LogRollbackFailed(logger, verbindungId, problem.ToString());
            }
        }
        catch (GeheimnisspeicherException exception)
        {
            LogRollbackFailed(logger, verbindungId, exception.Code);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach connection {VerbindungId} ({Anbieter}) connected by {AdministratorId}.")]
    private static partial void LogConnected(ILogger logger, Guid verbindungId, PostfachAnbieter anbieter, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach connection {VerbindungId} disconnected by {AdministratorId}; its token is removed.")]
    private static partial void LogDisconnected(ILogger logger, Guid verbindungId, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach folder {OrdnerId} of connection {VerbindungId} assigned to Mandant {MandantId} by {AdministratorId}.")]
    private static partial void LogOrdnerAssigned(ILogger logger, Guid ordnerId, Guid mandantId, Guid verbindungId, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach folder {OrdnerId} of Mandant {MandantId} released by {AdministratorId}.")]
    private static partial void LogOrdnerReleased(ILogger logger, Guid ordnerId, Guid mandantId, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "A folder of connection {VerbindungId} was assigned elsewhere at the same moment; not assigned to Mandant {MandantId}.")]
    private static partial void LogOrdnerTaken(ILogger logger, Guid mandantId, Guid verbindungId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach shared folder {SammelordnerId} of connection {VerbindungId} set up for {Mandanten} Mandanten by {AdministratorId}.")]
    private static partial void LogSammelordnerSetUp(ILogger logger, Guid sammelordnerId, Guid verbindungId, int mandanten, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach shared folder {SammelordnerId} released by {AdministratorId}.")]
    private static partial void LogSammelordnerReleased(ILogger logger, Guid sammelordnerId, Guid administratorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "A folder of connection {VerbindungId} was set up as shared elsewhere at the same moment; not set up again.")]
    private static partial void LogSammelordnerTaken(ILogger logger, Guid verbindungId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lock on the folders of Postfach connection {VerbindungId} could not be had in time.")]
    private static partial void LogLockBusy(ILogger logger, Guid verbindungId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in step {Schritt} refused: {Problem} ({Fehlercode}).")]
    private static partial void LogAnmeldungRefused(ILogger logger, PostfachProblem? problem, string? fehlercode, string schritt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId}: the mailbox gave no answer: {Problem} ({Fehlercode}).")]
    private static partial void LogMailboxFailed(ILogger logger, Guid verbindungId, PostfachProblem? problem, string? fehlercode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The secret store failed ({Code}) at Postfach step {Schritt}.")]
    private static partial void LogGeheimnisspeicherFailed(ILogger logger, string code, string schritt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Postfach connection {VerbindungId}: a token no row stands for could not be removed from the secret store ({Code}).")]
    private static partial void LogRollbackFailed(ILogger logger, Guid verbindungId, string code);
}
