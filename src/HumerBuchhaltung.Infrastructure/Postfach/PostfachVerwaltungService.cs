using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Postfach;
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

        var eingerichtet = anmeldung.Eingerichtet;
        var hinweis = PostfachVerwaltungTexte.NichtVerfuegbar(geheimnisse.IsAvailable, eingerichtet.Count > 0);
        return new PostfachVerwaltungView(
            Verfuegbar: hinweis is null,
            Hinweis: hinweis,
            AbholenAlleMinuten: options.Value.AbholenAlleMinuten,
            Gestoert: verbindungen.Any(verbindung => verbindung.Stand == PostfachStand.Gestoert && aktiveJeVerbindung.GetValueOrDefault(verbindung.Id) > 0),
            Anbieter: [.. AlleAnbieter.Select(anbieter => new PostfachAnbieterView(anbieter, PostfachVerwaltungTexte.AnbieterName(anbieter), eingerichtet.Contains(anbieter)))],
            Verbindungen: [.. verbindungen.Select(verbindung => ToView(verbindung, aktiveJeVerbindung.GetValueOrDefault(verbindung.Id)))],
            Mandanten: ordnerJeMandant);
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

        IReadOnlyList<PostfachOrdnerWahl> wahl =
        [
            .. liste.Select(eintrag => inhaber.TryGetValue(eintrag.Kennung, out var mandantId)
                ? new PostfachOrdnerWahl(eintrag.Kennung, eintrag.Pfad, mandantId, namen.GetValueOrDefault(mandantId))
                : new PostfachOrdnerWahl(eintrag.Kennung, eintrag.Pfad, null, null)),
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

        if ((await VergebenAsync(verbindung.Id, cancellationToken, kennung)).Any(vergeben => vergeben.MandantId != mandantId))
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

    private Task<int> AnzahlAktiveOrdnerAsync(Guid verbindungId, CancellationToken cancellationToken) =>
        context.Set<PostfachOrdner>().IgnoreQueryFilters()
            .CountAsync(ordner => ordner.VerbindungId == verbindungId && ordner.GeloestAm == null, cancellationToken);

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in step {Schritt} refused: {Problem} ({Fehlercode}).")]
    private static partial void LogAnmeldungRefused(ILogger logger, PostfachProblem? problem, string? fehlercode, string schritt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach connection {VerbindungId}: the mailbox gave no answer: {Problem} ({Fehlercode}).")]
    private static partial void LogMailboxFailed(ILogger logger, Guid verbindungId, PostfachProblem? problem, string? fehlercode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The secret store failed ({Code}) at Postfach step {Schritt}.")]
    private static partial void LogGeheimnisspeicherFailed(ILogger logger, string code, string schritt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Postfach connection {VerbindungId}: a token no row stands for could not be removed from the secret store ({Code}).")]
    private static partial void LogRollbackFailed(ILogger logger, Guid verbindungId, string code);
}
