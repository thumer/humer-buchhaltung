using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// The sign-in at Microsoft and Google: OAuth 2.0 authorization code with PKCE (<c>S256</c>) for a web client with a
/// client secret. Holds in the memory of the process what is short-lived – started sign-ins (10 minutes), completed ones
/// not yet taken over (5 minutes), access tokens until shortly before they run out – and keeps the lasting access only in
/// the secret store.
/// </summary>
/// <remarks>
/// <para>
/// The provider sends the browser back to <c>{App:PublicUrl}/verwaltung/postfach/verbunden</c>, by default with the code
/// in the fragment of the address (<c>response_mode=fragment</c>), so it never reaches a server log; the page hands it in
/// once. The mode can be switched to <c>query</c> per provider (<c>Postfach:Microsoft:ResponseMode</c>,
/// <c>Postfach:Google:ResponseMode</c>).
/// </para>
/// <para>
/// Microsoft hands out a new refresh token with every renewal; it replaces the stored one at most once a day, so the
/// secret gets at most one new version a day (the earlier one stays valid). Google keeps its refresh token; should it hand
/// out a new one anyway, that one is stored at once. Microsoft offers no revocation for an app, Google does
/// (<c>/revoke</c>) and it is called when a connection is forgotten.
/// </para>
/// <para>
/// The log gets the provider, the operation, the status, the short code and the duration; never a token, code, state,
/// verifier, secret or account.
/// </para>
/// </remarks>
internal sealed partial class PostfachAnmeldung : IPostfachAnmeldung
{
    public const string RueckkehrPfad = "/verwaltung/postfach/verbunden";

    public const string MicrosoftScope = "offline_access Mail.Read User.Read";

    public const string GoogleScope = "https://www.googleapis.com/auth/gmail.readonly";

    public const string GoogleAutorisierung = "https://accounts.google.com/o/oauth2/v2/auth";

    /// <summary>How long a started sign-in waits for the owner of the mailbox to consent.</summary>
    internal static readonly TimeSpan BeginnGueltig = TimeSpan.FromMinutes(10);

    /// <summary>How long a completed sign-in waits to be taken over for a connection.</summary>
    internal static readonly TimeSpan AbschlussGueltig = TimeSpan.FromMinutes(5);

    /// <summary>An access token is used while it holds at least this much longer; else it is renewed first.</summary>
    internal static readonly TimeSpan Vorlauf = TimeSpan.FromMinutes(2);

    /// <summary>How long a stored refresh token of Microsoft stays before a newer one replaces it.</summary>
    internal static readonly TimeSpan ErneuerungsAbstand = TimeSpan.FromHours(24);

    /// <summary>When a provider names no lifetime of its access token, it is used for this long.</summary>
    internal static readonly TimeSpan AnnahmeGueltigkeit = TimeSpan.FromMinutes(5);

    /// <summary>The most sign-ins kept at once, started or completed; the oldest goes first.</summary>
    internal const int MaxOffen = 20;

    private readonly IGeheimnisspeicher _geheimnisse;
    private readonly IReadOnlyList<IPostfach> _postfaecher;
    private readonly PostfachOptions _options;
    private readonly AppOptions _app;
    private readonly TimeProvider _time;
    private readonly ILogger<PostfachAnmeldung> _logger;
    private readonly PostfachOAuthEndpunkt _endpunkt;

    private readonly Lock _sync = new();
    private readonly Dictionary<string, Begonnen> _begonnen = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, Abgeschlossen> _abgeschlossen = [];
    private readonly Dictionary<Guid, Zugang> _zugaenge = [];
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _erneuerungen = new();

    public PostfachAnmeldung(
        IHttpClientFactory clients,
        IGeheimnisspeicher geheimnisse,
        IEnumerable<IPostfach> postfaecher,
        IOptions<PostfachOptions> options,
        IOptions<AppOptions> app,
        TimeProvider time,
        ILogger<PostfachAnmeldung> logger)
    {
        _geheimnisse = geheimnisse;
        _postfaecher = [.. postfaecher];
        _options = options.Value;
        _app = app.Value;
        _time = time;
        _logger = logger;
        _endpunkt = new PostfachOAuthEndpunkt(clients, logger, _options.Timeout);
    }

    public IReadOnlyList<PostfachAnbieter> Eingerichtet =>
        [.. Enum.GetValues<PostfachAnbieter>().Where(anbieter => ClientId(anbieter) is not null && _geheimnisse.IsAvailable && RueckkehrAdresse() is not null && Postfach(anbieter) is not null)];

    public Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken)
    {
        if (administratorId == Guid.Empty)
        {
            throw new ArgumentException("A sign-in belongs to the administrator who starts it.", nameof(administratorId));
        }

        if (!Eingerichtet.Contains(anbieter))
        {
            LogNotSetUp(_logger, anbieter, "begin");
            return Task.FromResult(PostfachAntwort<PostfachAnmeldungBeginn>.Failed(PostfachProblem.NichtEingerichtet, "not_configured"));
        }

        var state = Zufall();
        var verifier = Zufall();
        var rueckkehr = RueckkehrAdresse()!;
        var jetzt = _time.GetUtcNow();
        lock (_sync)
        {
            Aufraeumen(jetzt);
            while (_begonnen.Count >= MaxOffen)
            {
                _begonnen.Remove(_begonnen.MinBy(eintrag => eintrag.Value.Ablauf).Key);
            }

            _begonnen[state] = new Begonnen(anbieter, administratorId, verifier, rueckkehr, jetzt + BeginnGueltig);
        }

        LogBegun(_logger, anbieter);
        return Task.FromResult(new PostfachAntwort<PostfachAnmeldungBeginn>(new PostfachAnmeldungBeginn(Autorisierung(anbieter, state, Challenge(verifier), rueckkehr))));
    }

    public async Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken)
    {
        Begonnen? begonnen = null;
        if (!string.IsNullOrEmpty(state) && !string.IsNullOrEmpty(code))
        {
            lock (_sync)
            {
                Aufraeumen(_time.GetUtcNow());

                // Only the administrator who started it can complete it, and only once; someone else's attempt does not
                // use it up.
                if (_begonnen.TryGetValue(state, out var gefunden) && gefunden.AdministratorId == administratorId)
                {
                    _begonnen.Remove(state);
                    begonnen = gefunden;
                }
            }
        }

        if (begonnen is null)
        {
            LogUnknownState(_logger);
            return PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.NichtGefunden);
        }

        var anbieter = begonnen.Anbieter;
        var geheimnis = await ClientSecretAsync(anbieter, "exchange", cancellationToken);
        if (geheimnis.Wert is not { } clientSecret)
        {
            return geheimnis.As<PostfachAnmeldungAbschluss>();
        }

        List<KeyValuePair<string, string>> felder =
        [
            new("client_id", ClientId(anbieter)!),
            new("client_secret", clientSecret),
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", begonnen.Rueckkehr),
            new("code_verifier", begonnen.Verifier),
        ];
        if (anbieter == PostfachAnbieter.Microsoft)
        {
            felder.Add(new("scope", MicrosoftScope));
        }

        var tokens = await _endpunkt.TokenAsync(anbieter, "exchange", TokenAdresse(anbieter), felder, cancellationToken);
        if (tokens.Wert is not { } erhalten)
        {
            return tokens.As<PostfachAnmeldungAbschluss>();
        }

        if (erhalten.RefreshToken is null)
        {
            // Without it the application could read only for an hour; Google hands it out only with offline access and consent.
            LogNoRefreshToken(_logger, anbieter);
            return PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.Abgelehnt, "no_refresh_token");
        }

        var konto = await Postfach(anbieter)!.KontoAsync(new PostfachZugriff(erhalten.AccessToken), cancellationToken);
        if (konto.Wert is not { } gefundenesKonto)
        {
            return konto.As<PostfachAnmeldungAbschluss>();
        }

        var anmeldungId = Guid.NewGuid();
        var jetzt = _time.GetUtcNow();
        lock (_sync)
        {
            Aufraeumen(jetzt);
            while (_abgeschlossen.Count >= MaxOffen)
            {
                _abgeschlossen.Remove(_abgeschlossen.MinBy(eintrag => eintrag.Value.Ablauf).Key);
            }

            _abgeschlossen[anmeldungId] = new Abgeschlossen(anbieter, erhalten, jetzt + (erhalten.GueltigFuer ?? AnnahmeGueltigkeit), jetzt + AbschlussGueltig);
        }

        LogCompleted(_logger, anbieter);
        return new PostfachAntwort<PostfachAnmeldungAbschluss>(new PostfachAnmeldungAbschluss(anmeldungId, anbieter, gefundenesKonto));
    }

    public async Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken)
    {
        Abgeschlossen? abgeschlossen;
        lock (_sync)
        {
            Aufraeumen(_time.GetUtcNow());
            if (!_abgeschlossen.Remove(anmeldungId, out abgeschlossen))
            {
                return PostfachProblem.NichtGefunden;
            }
        }

        try
        {
            await _geheimnisse.SetzenAsync(PostfachGeheimnisse.Token(verbindungId), abgeschlossen.Tokens.RefreshToken!, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogStoreFailed(_logger, abgeschlossen.Anbieter, "take over", exception.Code);
            lock (_sync)
            {
                // Kept for another try within its few minutes.
                _abgeschlossen.TryAdd(anmeldungId, abgeschlossen);
            }

            return Problem(exception);
        }

        lock (_sync)
        {
            _zugaenge[verbindungId] = new Zugang(abgeschlossen.Anbieter, abgeschlossen.Tokens.AccessToken, abgeschlossen.ZugangAblauf);
        }

        LogTakenOver(_logger, abgeschlossen.Anbieter);
        return null;
    }

    public async Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        if (Gueltig(verbindungId, anbieter) is { } schnell)
        {
            return new PostfachAntwort<PostfachZugriff>(schnell);
        }

        // One renewal per connection at a time: whoever waited finds the fresh access in memory.
        var sperre = _erneuerungen.GetOrAdd(verbindungId, _ => new SemaphoreSlim(1, 1));
        await sperre.WaitAsync(cancellationToken);
        try
        {
            if (Gueltig(verbindungId, anbieter) is { } gerade)
            {
                return new PostfachAntwort<PostfachZugriff>(gerade);
            }

            return await ErneuernAsync(verbindungId, anbieter, cancellationToken);
        }
        finally
        {
            sperre.Release();
        }
    }

    public async Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        // A renewal running right now finishes first, so it cannot put the access back into memory afterwards.
        var sperre = _erneuerungen.GetOrAdd(verbindungId, _ => new SemaphoreSlim(1, 1));
        await sperre.WaitAsync(cancellationToken);
        try
        {
            return await VergessenGesperrtAsync(verbindungId, anbieter, cancellationToken);
        }
        finally
        {
            sperre.Release();
        }
    }

    private async Task<PostfachProblem?> VergessenGesperrtAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        Vergessen(verbindungId);
        var name = PostfachGeheimnisse.Token(verbindungId);
        try
        {
            if (anbieter == PostfachAnbieter.Google && await _geheimnisse.LesenAsync(name, cancellationToken) is { } gespeichert)
            {
                // Withdrawn at Google as far as it goes; the removal below happens either way.
                var widerrufen = await _endpunkt.WiderrufenAsync(gespeichert.Wert, cancellationToken);
                LogRevoked(_logger, widerrufen);
            }

            await _geheimnisse.EntfernenAsync(name, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogStoreFailed(_logger, anbieter, "forget", exception.Code);
            return Problem(exception);
        }

        LogForgotten(_logger, anbieter);
        return null;
    }

    // --- Renewal -------------------------------------------------------------------------------------

    private async Task<PostfachAntwort<PostfachZugriff>> ErneuernAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        if (ClientId(anbieter) is not { } clientId || Postfach(anbieter) is null)
        {
            LogNotSetUp(_logger, anbieter, "refresh");
            return PostfachAntwort<PostfachZugriff>.Failed(PostfachProblem.NichtEingerichtet, "not_configured");
        }

        var name = PostfachGeheimnisse.Token(verbindungId);
        Geheimnis? gespeichert;
        try
        {
            gespeichert = await _geheimnisse.LesenAsync(name, cancellationToken);
        }
        catch (GeheimnisspeicherException exception)
        {
            LogStoreFailed(_logger, anbieter, "refresh", exception.Code);
            return PostfachAntwort<PostfachZugriff>.Failed(Problem(exception), exception.Code);
        }

        if (gespeichert is null)
        {
            LogNoStoredToken(_logger, anbieter);
            return PostfachAntwort<PostfachZugriff>.Failed(PostfachProblem.AnmeldungUngueltig, "no_token");
        }

        var geheimnis = await ClientSecretAsync(anbieter, "refresh", cancellationToken);
        if (geheimnis.Wert is not { } clientSecret)
        {
            return geheimnis.As<PostfachZugriff>();
        }

        List<KeyValuePair<string, string>> felder =
        [
            new("client_id", clientId),
            new("client_secret", clientSecret),
            new("grant_type", "refresh_token"),
            new("refresh_token", gespeichert.Wert),
        ];
        if (anbieter == PostfachAnbieter.Microsoft)
        {
            felder.Add(new("scope", MicrosoftScope));
        }

        var tokens = await _endpunkt.TokenAsync(anbieter, "refresh", TokenAdresse(anbieter), felder, cancellationToken);
        if (tokens.Wert is not { } erhalten)
        {
            if (tokens.Problem == PostfachProblem.AnmeldungUngueltig)
            {
                Vergessen(verbindungId);
            }

            return tokens.As<PostfachZugriff>();
        }

        var jetzt = _time.GetUtcNow();
        if (erhalten.RefreshToken is { } neu && !string.Equals(neu, gespeichert.Wert, StringComparison.Ordinal) && Ersetzen(anbieter, gespeichert, jetzt))
        {
            try
            {
                await _geheimnisse.SetzenAsync(name, neu, cancellationToken);
                LogRolledOver(_logger, anbieter);
            }
            catch (GeheimnisspeicherException exception)
            {
                // The stored one stays valid; the next renewal tries again.
                LogStoreFailed(_logger, anbieter, "roll over", exception.Code);
            }
        }

        var zugang = new Zugang(anbieter, erhalten.AccessToken, jetzt + (erhalten.GueltigFuer ?? AnnahmeGueltigkeit));
        lock (_sync)
        {
            _zugaenge[verbindungId] = zugang;
        }

        return new PostfachAntwort<PostfachZugriff>(new PostfachZugriff(zugang.AccessToken));
    }

    /// <summary>
    /// Whether a new refresh token replaces the stored one: Microsoft's once the stored one is a day old (Microsoft hands
    /// out a new one with every renewal and does not revoke the earlier one, so a secret gets at most one new version a
    /// day); Google's always – Google keeps its refresh token on renewal, so a new one is the exception and is kept.
    /// </summary>
    internal static bool Ersetzen(PostfachAnbieter anbieter, Geheimnis gespeichert, DateTimeOffset jetzt) =>
        anbieter != PostfachAnbieter.Microsoft || gespeichert.GeaendertAm is not { } geaendert || jetzt - geaendert >= ErneuerungsAbstand;

    private PostfachZugriff? Gueltig(Guid verbindungId, PostfachAnbieter anbieter)
    {
        var jetzt = _time.GetUtcNow();
        lock (_sync)
        {
            return _zugaenge.TryGetValue(verbindungId, out var zugang) && zugang.Anbieter == anbieter && zugang.Ablauf - jetzt >= Vorlauf
                ? new PostfachZugriff(zugang.AccessToken)
                : null;
        }
    }

    private void Vergessen(Guid verbindungId)
    {
        lock (_sync)
        {
            _zugaenge.Remove(verbindungId);
        }
    }

    // --- Helpers -------------------------------------------------------------------------------------

    private async Task<PostfachAntwort<string>> ClientSecretAsync(PostfachAnbieter anbieter, string operation, CancellationToken cancellationToken)
    {
        try
        {
            var name = anbieter == PostfachAnbieter.Microsoft ? PostfachGeheimnisse.MicrosoftClientSecret : PostfachGeheimnisse.GoogleClientSecret;
            if (await _geheimnisse.LesenAsync(name, cancellationToken) is { Wert.Length: > 0 } geheimnis)
            {
                return new PostfachAntwort<string>(geheimnis.Wert);
            }

            LogNoClientSecret(_logger, anbieter, operation);
            return PostfachAntwort<string>.Failed(PostfachProblem.NichtEingerichtet, "no_client_secret");
        }
        catch (GeheimnisspeicherException exception)
        {
            LogStoreFailed(_logger, anbieter, operation, exception.Code);
            return PostfachAntwort<string>.Failed(Problem(exception), exception.Code);
        }
    }

    private static PostfachProblem Problem(GeheimnisspeicherException exception) =>
        exception.Code == NichtEingerichteterGeheimnisspeicher.Code ? PostfachProblem.NichtEingerichtet : PostfachProblem.Voruebergehend;

    private string? ClientId(PostfachAnbieter anbieter)
    {
        var clientId = anbieter == PostfachAnbieter.Microsoft ? _options.Microsoft.ClientId : _options.Google.ClientId;
        return string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
    }

    private IPostfach? Postfach(PostfachAnbieter anbieter) => _postfaecher.FirstOrDefault(postfach => postfach.Anbieter == anbieter);

    /// <summary>Where the provider sends the browser back; null without a public address of the application.</summary>
    internal string? RueckkehrAdresse() =>
        Uri.TryCreate(_app.PublicUrl?.Trim(), UriKind.Absolute, out var basis) && (basis.Scheme == Uri.UriSchemeHttps || basis.Scheme == Uri.UriSchemeHttp)
            ? basis.GetLeftPart(UriPartial.Path).TrimEnd('/') + RueckkehrPfad
            : null;

    private Uri TokenAdresse(PostfachAnbieter anbieter) =>
        anbieter == PostfachAnbieter.Microsoft ? PostfachOAuthEndpunkt.MicrosoftToken(_options.Microsoft.Authority) : PostfachOAuthEndpunkt.GoogleToken;

    /// <summary>The address at the provider the browser is sent to.</summary>
    private string Autorisierung(PostfachAnbieter anbieter, string state, string challenge, string rueckkehr)
    {
        List<KeyValuePair<string, string>> parameter = anbieter == PostfachAnbieter.Microsoft
            ?
            [
                new("client_id", ClientId(anbieter)!),
                new("response_type", "code"),
                new("redirect_uri", rueckkehr),
                new("response_mode", _options.Microsoft.ResponseMode),
                new("scope", MicrosoftScope),
                new("state", state),
                new("code_challenge", challenge),
                new("code_challenge_method", "S256"),
                new("prompt", "select_account"),
            ]
            :
            [
                new("client_id", ClientId(anbieter)!),
                new("response_type", "code"),
                new("redirect_uri", rueckkehr),
                new("response_mode", _options.Google.ResponseMode),
                new("scope", GoogleScope),
                new("access_type", "offline"),
                new("prompt", "consent"),
                new("state", state),
                new("code_challenge", challenge),
                new("code_challenge_method", "S256"),
            ];
        var basis = anbieter == PostfachAnbieter.Microsoft
            ? $"https://{PostfachOAuthEndpunkt.MicrosoftHost}/{Uri.EscapeDataString(_options.Microsoft.Authority)}/oauth2/v2.0/authorize"
            : GoogleAutorisierung;
        return basis + "?" + string.Join('&', parameter.Select(eintrag => $"{eintrag.Key}={Uri.EscapeDataString(eintrag.Value)}"));
    }

    /// <summary>32 random bytes, base64url without padding (43 characters): for <c>state</c> and the PKCE verifier.</summary>
    internal static string Zufall() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The PKCE challenge of a verifier: base64url of its SHA-256 (<c>S256</c>).</summary>
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);

    /// <summary>Drops what has run out. Called under the lock.</summary>
    private void Aufraeumen(DateTimeOffset jetzt)
    {
        foreach (var abgelaufen in _begonnen.Where(eintrag => eintrag.Value.Ablauf <= jetzt).Select(eintrag => eintrag.Key).ToList())
        {
            _begonnen.Remove(abgelaufen);
        }

        foreach (var abgelaufen in _abgeschlossen.Where(eintrag => eintrag.Value.Ablauf <= jetzt).Select(eintrag => eintrag.Key).ToList())
        {
            _abgeschlossen.Remove(abgelaufen);
        }
    }

    private sealed record Begonnen(PostfachAnbieter Anbieter, Guid AdministratorId, string Verifier, string Rueckkehr, DateTimeOffset Ablauf)
    {
        public override string ToString() => nameof(Begonnen);
    }

    private sealed record Abgeschlossen(PostfachAnbieter Anbieter, PostfachOAuthTokens Tokens, DateTimeOffset ZugangAblauf, DateTimeOffset Ablauf)
    {
        public override string ToString() => nameof(Abgeschlossen);
    }

    private sealed record Zugang(PostfachAnbieter Anbieter, string AccessToken, DateTimeOffset Ablauf)
    {
        public override string ToString() => nameof(Zugang);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at {Anbieter} begun.")]
    private static partial void LogBegun(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in at {Anbieter} ({Operation}): the provider is not set up.")]
    private static partial void LogNotSetUp(ILogger logger, PostfachAnbieter anbieter, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in: completion with an unknown, expired or foreign sign-in refused.")]
    private static partial void LogUnknownState(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in at {Anbieter}: the provider handed out no lasting access.")]
    private static partial void LogNoRefreshToken(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at {Anbieter} completed.")]
    private static partial void LogCompleted(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at {Anbieter} taken over for a connection.")]
    private static partial void LogTakenOver(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in at {Anbieter} ({Operation}): the secret store failed with {Code}.")]
    private static partial void LogStoreFailed(ILogger logger, PostfachAnbieter anbieter, string operation, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in at {Anbieter}: no lasting access is stored for the connection.")]
    private static partial void LogNoStoredToken(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Error, Message = "Postfach sign-in at {Anbieter} ({Operation}): the client secret is missing in the secret store.")]
    private static partial void LogNoClientSecret(ILogger logger, PostfachAnbieter anbieter, string operation);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at {Anbieter}: the stored lasting access was replaced by the newer one.")]
    private static partial void LogRolledOver(ILogger logger, PostfachAnbieter anbieter);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at Google: access withdrawn at the provider: {Revoked}.")]
    private static partial void LogRevoked(ILogger logger, bool revoked);

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in at {Anbieter}: access of a connection forgotten.")]
    private static partial void LogForgotten(ILogger logger, PostfachAnbieter anbieter);
}
