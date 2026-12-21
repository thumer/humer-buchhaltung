using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>What a token endpoint handed out. Kept in memory only; never written into a log or an exception.</summary>
internal sealed record PostfachOAuthTokens(string AccessToken, string? RefreshToken, TimeSpan? GueltigFuer)
{
    public override string ToString() => nameof(PostfachOAuthTokens);
}

/// <summary>
/// The token and revocation endpoints of the two providers: a form <c>POST</c> to a fixed host over https, no redirect
/// followed, the answer read with a cap. Of a token answer only <c>access_token</c>, <c>refresh_token</c> and
/// <c>expires_in</c> are read, of a refusal only <c>error</c> (the code) – never its description.
/// </summary>
internal sealed partial class PostfachOAuthEndpunkt
{
    public const string MicrosoftHost = "login.microsoftonline.com";
    public const string GoogleHost = "oauth2.googleapis.com";

    /// <summary>The most of an answer that is read; a token answer has a few kilobytes.</summary>
    internal const int MaxAntwortBytes = 256 * 1024;

    public static readonly Uri GoogleToken = new("https://oauth2.googleapis.com/token");
    public static readonly Uri GoogleWiderruf = new("https://oauth2.googleapis.com/revoke");

    /// <summary>
    /// The codes after which the consent no longer holds and someone has to connect again: <c>invalid_grant</c> (both),
    /// and Microsoft's <c>interaction_required</c> and <c>consent_required</c>.
    /// </summary>
    private static readonly HashSet<string> Ungueltig = new(StringComparer.Ordinal) { "invalid_grant", "interaction_required", "consent_required" };

    private readonly IHttpClientFactory _clients;
    private readonly ILogger _logger;
    private readonly TimeSpan _timeout;

    public PostfachOAuthEndpunkt(IHttpClientFactory clients, ILogger logger, TimeSpan timeout)
    {
        _clients = clients;
        _logger = logger;
        _timeout = timeout;
    }

    /// <summary>The token endpoint of Microsoft for an authority (checked in the settings: letters, digits, <c>-</c> and <c>.</c>).</summary>
    public static Uri MicrosoftToken(string authority) => new($"https://{MicrosoftHost}/{Uri.EscapeDataString(authority)}/oauth2/v2.0/token");

    /// <summary>Asks a token endpoint for tokens.</summary>
    public async Task<PostfachAntwort<PostfachOAuthTokens>> TokenAsync(PostfachAnbieter anbieter, string operation, Uri adresse, IEnumerable<KeyValuePair<string, string>> felder, CancellationToken cancellationToken)
    {
        var (antwort, status) = await PostAsync(anbieter, operation, adresse, felder, cancellationToken);
        if (antwort is null)
        {
            return PostfachAntwort<PostfachOAuthTokens>.Failed(PostfachProblem.Voruebergehend, status);
        }

        using (antwort.Value.Dokument)
        {
            var root = antwort.Value.Dokument?.RootElement;
            var code = (int)antwort.Value.Status;
            if (antwort.Value.Status == HttpStatusCode.OK)
            {
                var accessToken = root is { } ok ? PostfachHttpAbruf.Text(ok, "access_token") : null;
                if (string.IsNullOrEmpty(accessToken))
                {
                    LogRefused(_logger, anbieter, operation, code, "malformed", antwort.Value.Dauer);
                    return PostfachAntwort<PostfachOAuthTokens>.Failed(PostfachProblem.Abgelehnt, "malformed");
                }

                var refreshToken = PostfachHttpAbruf.Text(root!.Value, "refresh_token");
                LogAnswered(_logger, anbieter, operation, code, !string.IsNullOrEmpty(refreshToken), antwort.Value.Dauer);
                return new PostfachAntwort<PostfachOAuthTokens>(new PostfachOAuthTokens(accessToken, string.IsNullOrEmpty(refreshToken) ? null : refreshToken, GueltigFuer(root.Value)));
            }

            var fehler = PostfachFehlercode.Kurz(root is { } r ? PostfachHttpAbruf.Text(r, "error") : null);
            var problem = fehler is not null && Ungueltig.Contains(fehler) ? PostfachProblem.AnmeldungUngueltig
                : (int)antwort.Value.Status is 408 or 429 or >= 500 ? PostfachProblem.Voruebergehend
                : PostfachProblem.Abgelehnt;
            var fehlercode = fehler ?? code.ToString(CultureInfo.InvariantCulture);
            LogRefused(_logger, anbieter, operation, code, fehlercode, antwort.Value.Dauer);
            return PostfachAntwort<PostfachOAuthTokens>.Failed(problem, fehlercode);
        }
    }

    /// <summary>
    /// Withdraws a token at Google (<c>POST /revoke</c> with the form field <c>token</c>); true when Google confirmed it.
    /// Best effort: a failure is logged and otherwise changes nothing.
    /// </summary>
    public async Task<bool> WiderrufenAsync(string token, CancellationToken cancellationToken)
    {
        var (antwort, _) = await PostAsync(PostfachAnbieter.Google, "revoke", GoogleWiderruf, [new("token", token)], cancellationToken);
        if (antwort is null)
        {
            return false;
        }

        using (antwort.Value.Dokument)
        {
            var code = (int)antwort.Value.Status;
            if (antwort.Value.Status == HttpStatusCode.OK)
            {
                LogAnswered(_logger, PostfachAnbieter.Google, "revoke", code, false, antwort.Value.Dauer);
                return true;
            }

            var fehler = PostfachFehlercode.Kurz(antwort.Value.Dokument?.RootElement is { } root ? PostfachHttpAbruf.Text(root, "error") : null);
            LogRefused(_logger, PostfachAnbieter.Google, "revoke", code, fehler ?? code.ToString(CultureInfo.InvariantCulture), antwort.Value.Dauer);
            return false;
        }
    }

    /// <summary>
    /// The form <c>POST</c>: the answer with its status and (when it is JSON) its document, or null with a short code when
    /// it did not come (time, network).
    /// </summary>
    private async Task<((HttpStatusCode Status, JsonDocument? Dokument, long Dauer)? Antwort, string Code)> PostAsync(
        PostfachAnbieter anbieter,
        string operation,
        Uri adresse,
        IEnumerable<KeyValuePair<string, string>> felder,
        CancellationToken cancellationToken)
    {
        if (!PostfachHttpAbruf.IstErlaubt(adresse, MicrosoftHost) && !PostfachHttpAbruf.IstErlaubt(adresse, GoogleHost))
        {
            throw new InvalidOperationException("A token endpoint outside the fixed hosts was asked for.");
        }

        var watch = Stopwatch.StartNew();
        using var zeit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        zeit.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, adresse) { Content = new FormUrlEncodedContent(felder) };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await _clients.CreateClient(PostfachHttpAbruf.ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, zeit.Token);
            await using var puffer = new MemoryStream();
            JsonDocument? dokument = null;
            if (await PostfachHttpAbruf.BegrenztKopierenAsync(response.Content, puffer, MaxAntwortBytes, zeit.Token) && puffer.Length > 0)
            {
                puffer.Position = 0;
                try
                {
                    dokument = await JsonDocument.ParseAsync(puffer, cancellationToken: zeit.Token);
                    if (dokument.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        dokument.Dispose();
                        dokument = null;
                    }
                }
                catch (JsonException)
                {
                    dokument = null;
                }
            }

            return ((response.StatusCode, dokument, watch.ElapsedMilliseconds), string.Empty);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogUnreachable(_logger, anbieter, operation, "timeout", watch.ElapsedMilliseconds);
            return (null, "timeout");
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, anbieter, operation, exception.HttpRequestError.ToString(), watch.ElapsedMilliseconds);
            return (null, "network");
        }
        catch (IOException)
        {
            LogUnreachable(_logger, anbieter, operation, "io", watch.ElapsedMilliseconds);
            return (null, "network");
        }
    }

    /// <summary><c>expires_in</c> in seconds, as a number or – some answers do that – as a text; null when missing.</summary>
    private static TimeSpan? GueltigFuer(JsonElement root)
    {
        if (!root.TryGetProperty("expires_in", out var wert))
        {
            return null;
        }

        var sekunden = wert.ValueKind switch
        {
            JsonValueKind.Number when wert.TryGetInt64(out var zahl) => zahl,
            JsonValueKind.String when long.TryParse(wert.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var text) => text,
            _ => -1,
        };
        return sekunden > 0 ? TimeSpan.FromSeconds(Math.Min(sekunden, (long)TimeSpan.FromDays(1).TotalSeconds)) : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Postfach sign-in {Anbieter} {Operation} answered {Status} (lasting access handed out: {WithRefreshToken}) after {ElapsedMs} ms.")]
    private static partial void LogAnswered(ILogger logger, PostfachAnbieter anbieter, string operation, int status, bool withRefreshToken, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in {Anbieter} {Operation} refused with status {Status}, code {Code}, after {ElapsedMs} ms.")]
    private static partial void LogRefused(ILogger logger, PostfachAnbieter anbieter, string operation, int status, string code, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach sign-in {Anbieter} {Operation} not reachable ({Error}) after {ElapsedMs} ms.")]
    private static partial void LogUnreachable(ILogger logger, PostfachAnbieter anbieter, string operation, string error, long elapsedMs);
}
