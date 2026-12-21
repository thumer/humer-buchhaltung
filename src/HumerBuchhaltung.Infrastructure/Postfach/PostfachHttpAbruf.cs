using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// One <c>GET</c> to the mail interface of a provider, the same way for both: the access only to the one fixed host over
/// https, no redirect followed, an own time limit for the whole call, the answer read with a hard cap, and a refusal
/// turned into a <see cref="PostfachProblem"/> with the short code of the provider – its message is never read.
/// </summary>
/// <remarks>
/// The log gets the provider, the operation, the status, the short code and the duration; never an address, a token or
/// anything of the answer.
/// </remarks>
internal sealed partial class PostfachHttpAbruf
{
    /// <summary>The name of the <see cref="HttpClient"/> of the Postfachimport (no redirects, no request logging).</summary>
    public const string ClientName = "postfach";

    /// <summary>The most of a refusal that is read to find its code.</summary>
    internal const int MaxFehlerBytes = 64 * 1024;

    /// <summary>The most of a JSON answer that is read; a mail listed with all its parts stays far below.</summary>
    internal const long MaxJsonBytes = 64L * 1024 * 1024;

    private readonly IHttpClientFactory _clients;
    private readonly ILogger _logger;
    private readonly PostfachAnbieter _anbieter;
    private readonly string _host;
    private readonly TimeSpan _timeout;
    private readonly Func<HttpStatusCode, JsonElement?, (PostfachProblem Problem, string? Code)> _fehler;
    private readonly IReadOnlyList<(string Name, string Wert)> _kopfzeilen;

    /// <param name="fehler">What a refusal means, from its status and the <c>error</c> object of its body (null without one).</param>
    /// <param name="kopfzeilen">Headers sent with every call besides the access.</param>
    public PostfachHttpAbruf(
        IHttpClientFactory clients,
        ILogger logger,
        PostfachAnbieter anbieter,
        string host,
        TimeSpan timeout,
        Func<HttpStatusCode, JsonElement?, (PostfachProblem Problem, string? Code)> fehler,
        IReadOnlyList<(string Name, string Wert)>? kopfzeilen = null)
    {
        _clients = clients;
        _logger = logger;
        _anbieter = anbieter;
        _host = host;
        _timeout = timeout;
        _fehler = fehler;
        _kopfzeilen = kopfzeilen ?? [];
    }

    /// <summary>Whether an address is on exactly <paramref name="host"/>, over https, on the default port, without user information.</summary>
    public static bool IstErlaubt(Uri? adresse, string host) =>
        adresse is { IsAbsoluteUri: true }
        && adresse.Scheme == Uri.UriSchemeHttps
        && string.Equals(adresse.IdnHost, host, StringComparison.OrdinalIgnoreCase)
        && adresse.IsDefaultPort
        && adresse.UserInfo.Length == 0;

    /// <summary>
    /// What a status means when the provider says nothing more specific: 401 the consent no longer holds, 404 gone, 408,
    /// 429 and 5xx passing; everything else (also a redirect, which is never followed) a refusal.
    /// </summary>
    public static PostfachProblem Problem(HttpStatusCode status) => (int)status switch
    {
        401 => PostfachProblem.AnmeldungUngueltig,
        404 => PostfachProblem.NichtGefunden,
        408 or 429 => PostfachProblem.Voruebergehend,
        >= 500 => PostfachProblem.Voruebergehend,
        _ => PostfachProblem.Abgelehnt,
    };

    /// <summary>An identifier of the provider as one segment of a path.</summary>
    public static string Segment(string kennung) => Uri.EscapeDataString(kennung);

    /// <summary>The answer as JSON; the caller disposes the document.</summary>
    public Task<PostfachAntwort<JsonDocument>> JsonAsync(string operation, Uri adresse, PostfachZugriff zugriff, CancellationToken cancellationToken, long maxBytes = MaxJsonBytes) =>
        SendAsync(operation, adresse, zugriff, async (response, token) =>
        {
            await using var puffer = new MemoryStream();
            if (!await BegrenztKopierenAsync(response.Content, puffer, maxBytes, token))
            {
                return PostfachAntwort<JsonDocument>.Failed(PostfachProblem.Abgelehnt, "too_large");
            }

            puffer.Position = 0;
            return new PostfachAntwort<JsonDocument>(await JsonDocument.ParseAsync(puffer, cancellationToken: token));
        }, cancellationToken);

    /// <summary>
    /// The answer as a file: written to a temporary file that deletes itself when the stream is disposed, positioned at its
    /// start; refused with <c>too_large</c> once longer than <paramref name="hoechstensBytes"/>.
    /// </summary>
    public Task<PostfachAntwort<Stream>> DateiAsync(string operation, Uri adresse, PostfachZugriff zugriff, long hoechstensBytes, CancellationToken cancellationToken) =>
        SendAsync(operation, adresse, zugriff, async (response, token) =>
        {
            var datei = TemporaereDatei();
            try
            {
                if (!await BegrenztKopierenAsync(response.Content, datei, hoechstensBytes, token))
                {
                    await datei.DisposeAsync();
                    return PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large");
                }

                datei.Position = 0;
                return new PostfachAntwort<Stream>(datei);
            }
            catch
            {
                await datei.DisposeAsync();
                throw;
            }
        }, cancellationToken);

    /// <summary>A file in the temporary folder, readable and writable by this process only, gone once disposed.</summary>
    internal static FileStream TemporaereDatei() => new(
        Path.Combine(Path.GetTempPath(), $"hb-postfach-{Guid.NewGuid():N}.tmp"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        81920,
        FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    /// <summary>
    /// Copies the content while it stays within <paramref name="maxBytes"/>; false as soon as it is longer (a declared
    /// length is checked before anything is read).
    /// </summary>
    internal static async Task<bool> BegrenztKopierenAsync(HttpContent content, Stream ziel, long maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is { } angegeben && angegeben > maxBytes)
        {
            return false;
        }

        await using var quelle = await content.ReadAsStreamAsync(cancellationToken);
        var puffer = new byte[81920];
        long gelesen = 0;
        int anzahl;
        while ((anzahl = await quelle.ReadAsync(puffer, cancellationToken)) > 0)
        {
            gelesen += anzahl;
            if (gelesen > maxBytes)
            {
                return false;
            }

            await ziel.WriteAsync(puffer.AsMemory(0, anzahl), cancellationToken);
        }

        return true;
    }

    private async Task<PostfachAntwort<T>> SendAsync<T>(
        string operation,
        Uri adresse,
        PostfachZugriff zugriff,
        Func<HttpResponseMessage, CancellationToken, Task<PostfachAntwort<T>>> lesen,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(zugriff);
        if (!IstErlaubt(adresse, _host))
        {
            // The access goes to the fixed host only, also when an answer names another address.
            LogForeignAddress(_logger, _anbieter, operation);
            return PostfachAntwort<T>.Failed(PostfachProblem.Abgelehnt, "foreign_address");
        }

        var watch = Stopwatch.StartNew();
        using var zeit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        zeit.CancelAfter(_timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, adresse);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", zugriff.Token);
            foreach (var (name, wert) in _kopfzeilen)
            {
                request.Headers.TryAddWithoutValidation(name, wert);
            }

            using var response = await _clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, zeit.Token);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                var antwort = await lesen(response, zeit.Token);
                if (antwort.Ok)
                {
                    LogAnswered(_logger, _anbieter, operation, status, watch.ElapsedMilliseconds);
                }
                else
                {
                    LogRefused(_logger, _anbieter, operation, status, antwort.Fehlercode ?? "-", watch.ElapsedMilliseconds);
                }

                return antwort;
            }

            var (problem, code) = _fehler(response.StatusCode, await FehlerLesenAsync(response, zeit.Token));
            var fehlercode = PostfachFehlercode.Kurz(code) ?? status.ToString(CultureInfo.InvariantCulture);
            LogRefused(_logger, _anbieter, operation, status, fehlercode, watch.ElapsedMilliseconds);
            return PostfachAntwort<T>.Failed(problem, fehlercode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogTimedOut(_logger, _anbieter, operation, watch.ElapsedMilliseconds);
            return PostfachAntwort<T>.Failed(PostfachProblem.Voruebergehend, "timeout");
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, _anbieter, operation, exception.HttpRequestError.ToString());
            return PostfachAntwort<T>.Failed(PostfachProblem.Voruebergehend, "network");
        }
        catch (IOException)
        {
            LogUnreachable(_logger, _anbieter, operation, "io");
            return PostfachAntwort<T>.Failed(PostfachProblem.Voruebergehend, "network");
        }
        catch (JsonException)
        {
            LogMalformed(_logger, _anbieter, operation);
            return PostfachAntwort<T>.Failed(PostfachProblem.Voruebergehend, "malformed");
        }
    }

    /// <summary>
    /// The <c>error</c> object of a refusal, read only to find its code; null when there is none, it is no JSON or it is
    /// longer than a refusal can sensibly be.
    /// </summary>
    private static async Task<JsonElement?> FehlerLesenAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var puffer = new MemoryStream();
            if (!await BegrenztKopierenAsync(response.Content, puffer, MaxFehlerBytes, cancellationToken) || puffer.Length == 0)
            {
                return null;
            }

            puffer.Position = 0;
            using var document = await JsonDocument.ParseAsync(puffer, cancellationToken: cancellationToken);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                ? error.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A text property of an object, or null.</summary>
    public static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Postfach {Anbieter} {Operation} answered {Status} after {ElapsedMs} ms.")]
    private static partial void LogAnswered(ILogger logger, PostfachAnbieter anbieter, string operation, int status, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach {Anbieter} {Operation} refused with status {Status}, code {Code}, after {ElapsedMs} ms.")]
    private static partial void LogRefused(ILogger logger, PostfachAnbieter anbieter, string operation, int status, string code, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach {Anbieter} {Operation} timed out after {ElapsedMs} ms.")]
    private static partial void LogTimedOut(ILogger logger, PostfachAnbieter anbieter, string operation, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach {Anbieter} {Operation} not reachable ({Error}).")]
    private static partial void LogUnreachable(ILogger logger, PostfachAnbieter anbieter, string operation, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Postfach {Anbieter} {Operation}: the provider answered with malformed JSON.")]
    private static partial void LogMalformed(ILogger logger, PostfachAnbieter anbieter, string operation);

    [LoggerMessage(Level = LogLevel.Error, Message = "Postfach {Anbieter} {Operation}: an address outside the fixed host was not called.")]
    private static partial void LogForeignAddress(ILogger logger, PostfachAnbieter anbieter, string operation);
}
