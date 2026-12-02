using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>
/// Reads the text of a scanned PDF with a prebuilt analyzer of Azure AI Content Understanding (<c>prebuilt-layout</c> by
/// default, REST API 2025-11-01), on the resource of the Belegerkennung: the document goes inline to
/// <c>analyzers/{id}:analyze</c>, the result is polled from the address the service names and deleted there right after
/// reading. Signs in with Microsoft Entra ID (<see cref="TokenCredential"/>); there is no key.
/// </summary>
/// <remarks>
/// <para>
/// A prebuilt analyzer belongs to the service: nothing is created, and no model deployment is named, because the
/// prebuilt document analyzers need no language model. Only the pages up to the most allowed are read (<c>range</c>), the
/// text comes as Markdown with offsets in UTF-16 (<c>stringEncoding=utf16</c>), so that .NET strings can split it by page.
/// </para>
/// <para>
/// Retried only where nothing can have been charged twice: an analysis refused with 429 or 503 (not accepted) once, polling
/// as often as the time allows. The log gets the Unterlage ID, the operation ID, page counts, status codes and durations –
/// never content.
/// </para>
/// </remarks>
internal sealed partial class ContentUnderstandingTexterkennung : ITexterkennung
{
    /// <summary>The largest file the service takes inline for an asynchronous analysis (200 MB); uploads are far smaller.</summary>
    internal const long MaxBytes = 200L * 1024 * 1024;

    private const string Scope = "https://cognitiveservices.azure.com/.default";

    private readonly HttpClient _http;
    private readonly TokenCredential _credential;
    private readonly BelegerkennungOptions _verbindung;
    private readonly AssistentOptions _options;
    private readonly ILogger<ContentUnderstandingTexterkennung> _logger;
    private readonly Uri _endpoint;

    public ContentUnderstandingTexterkennung(
        HttpClient http,
        TokenCredential credential,
        IOptions<BelegerkennungOptions> verbindung,
        IOptions<AssistentOptions> options,
        ILogger<ContentUnderstandingTexterkennung> logger)
    {
        _http = http;
        _credential = credential;
        _verbindung = verbindung.Value;
        _options = options.Value;
        _logger = logger;
        if (!_verbindung.IsConfigured)
        {
            throw new InvalidOperationException("Belegerkennung:Enabled and Belegerkennung:Endpoint must be configured.");
        }

        var endpoint = _verbindung.Endpoint!;
        _endpoint = new Uri(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
    }

    public bool IsAvailable => true;

    /// <summary>How often the result is asked for; a scan of many pages takes a while.</summary>
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    private string Quelle => $"Azure Content Understanding, {_options.TexterkennungAnalyzer}";

    public async Task<TexterkennungAntwort> ErkennenAsync(TexterkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        if (eingabe.MediaType != "application/pdf" || eingabe.Inhalt.Length > MaxBytes)
        {
            return TexterkennungAntwort.Failed(TexterkennungProblem.ZuGross);
        }

        var geschaetzt = PdfSeiten.Schaetzen(eingabe.Inhalt.Span);
        if (geschaetzt > eingabe.MaxSeiten)
        {
            LogTooManyPages(_logger, eingabe.UnterlageId, eingabe.MaxSeiten);
            return TexterkennungAntwort.Failed(TexterkennungProblem.ZuVieleSeiten);
        }

        var body = Body(eingabe.Inhalt.Span, eingabe.MaxSeiten);
        var watch = Stopwatch.StartNew();
        Uri? operation = null;
        try
        {
            // Until the service accepts, the request may end the run: nothing is charged yet.
            using (var vorAnnahme = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                vorAnnahme.CancelAfter(_options.TexterkennungTimeout);
                var (accepted, problem) = await StartAsync(eingabe.UnterlageId, body, vorAnnahme.Token);
                if (accepted is null)
                {
                    return TexterkennungAntwort.Failed(problem!.Value);
                }

                operation = accepted;
            }

            // Accepted and charged: the result is fetched to the end, whatever happens to the run, so that it is not charged twice.
            using var nachAnnahme = new CancellationTokenSource(_options.TexterkennungTimeout);
            var (result, pollProblem) = await PollAsync(operation, nachAnnahme.Token);
            if (result is not { } document)
            {
                LogFinished(_logger, eingabe.UnterlageId, OperationId(operation), pollProblem.ToString()!, 0, 0, watch.ElapsedMilliseconds);
                return TexterkennungAntwort.Failed(pollProblem!.Value);
            }

            using (document)
            {
                var antwort = Lesen(document.RootElement, eingabe.MaxSeiten, Quelle);
                LogFinished(_logger, eingabe.UnterlageId, OperationId(operation), "Succeeded", antwort.Seiten.Count, antwort.BerechneteSeiten, watch.ElapsedMilliseconds);
                return antwort;
            }
        }
        catch (OperationCanceledException) when (operation is not null || !cancellationToken.IsCancellationRequested)
        {
            LogTimedOut(_logger, eingabe.UnterlageId, operation is null ? "-" : OperationId(operation), watch.ElapsedMilliseconds);
            return TexterkennungAntwort.Failed(TexterkennungProblem.ZeitUeberschritten);
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, eingabe.UnterlageId, exception.HttpRequestError.ToString());
            return TexterkennungAntwort.Failed(TexterkennungProblem.NichtErreichbar);
        }
        catch (JsonException)
        {
            LogMalformed(_logger, eingabe.UnterlageId, operation is null ? "-" : OperationId(operation));
            return TexterkennungAntwort.Failed(TexterkennungProblem.NichtErreichbar);
        }
        catch (AuthenticationFailedException)
        {
            LogSignInFailed(_logger, eingabe.UnterlageId);
            return TexterkennungAntwort.Failed(TexterkennungProblem.Abgelehnt);
        }
        finally
        {
            // Whatever became of the run: what the service keeps of this document goes now, not in 24 hours.
            if (operation is not null)
            {
                await DeleteResultAsync(operation);
            }
        }
    }

    /// <summary>
    /// The pages of a finished analysis and the pages the service charged: <c>usage.documentPages…</c> where it names them,
    /// else the pages it gave back.
    /// </summary>
    internal static TexterkennungAntwort Lesen(JsonElement antwort, int maxSeiten, string quelle)
    {
        var result = antwort.TryGetProperty("result", out var r) ? r : default;
        var seiten = ErkannterText.Seiten(result, maxSeiten);
        var berechnet = BerechneteSeiten(antwort) ?? BerechneteSeiten(result) ?? seiten.Select(seite => seite.Nummer).Distinct().Count();
        return TexterkennungAntwort.Ok(seiten, berechnet, quelle);
    }

    private static int? BerechneteSeiten(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int? summe = null;
        foreach (var name in new[] { "documentPagesMinimal", "documentPagesBasic", "documentPagesStandard" })
        {
            if (usage.TryGetProperty(name, out var wert) && wert.ValueKind == JsonValueKind.Number && wert.TryGetInt32(out var seiten) && seiten >= 0)
            {
                summe = (summe ?? 0) + seiten;
            }
        }

        return summe;
    }

    /// <summary>The request body: the file inline as Base64 and the pages to read.</summary>
    private static ReadOnlyMemory<byte> Body(ReadOnlySpan<byte> datei, int maxSeiten)
    {
        var body = new ArrayBufferWriter<byte>((datei.Length * 4 / 3) + 256);
        using (var writer = new Utf8JsonWriter(body))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("inputs");
            writer.WriteStartObject();
            writer.WriteBase64String("data", datei);
            writer.WriteString("mimeType", "application/pdf");

            // Only these pages are read and charged, whatever the estimate of the page count missed.
            writer.WriteString("range", $"1-{maxSeiten}");
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return body.WrittenMemory;
    }

    private async Task<(Uri? Operation, TexterkennungProblem? Problem)> StartAsync(Guid unterlageId, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var address = Address(
            $"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.TexterkennungAnalyzer)}:analyze",
            $"&processingLocation={Uri.EscapeDataString(_verbindung.ProcessingLocation)}&stringEncoding=utf16");
        for (var attempt = 1; ; attempt++)
        {
            var content = new ReadOnlyMemoryContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await SendAsync(HttpMethod.Post, address, content, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Accepted && OperationAddress(response) is { } operation)
            {
                LogAccepted(_logger, unterlageId, OperationId(operation));
                return (operation, null);
            }

            // Not accepted: nothing runs and nothing is charged, so one more try is safe.
            if (attempt == 1 && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(RetryAfter(response), cancellationToken);
                continue;
            }

            var code = await ErrorCodeAsync(response, cancellationToken);
            LogRefused(_logger, unterlageId, (int)response.StatusCode, code ?? "-");
            return (null, Problem(response.StatusCode, code));
        }
    }

    private async Task<(JsonDocument? Result, TexterkennungProblem? Problem)> PollAsync(Uri operation, CancellationToken cancellationToken)
    {
        while (true)
        {
            await Task.Delay(PollInterval, cancellationToken);
            using var response = await SendAsync(HttpMethod.Get, operation, null, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    continue;
                }

                return (null, Problem(response.StatusCode, await ErrorCodeAsync(response, cancellationToken)));
            }

            var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var status = document.RootElement.TryGetProperty("status", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            switch (status)
            {
                case "Succeeded":
                    return (document, null);
                case "Failed" or "Canceled":
                    var code = document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    document.Dispose();
                    LogOperationFailed(_logger, OperationId(operation), code ?? "-");

                    // A failed analysis without a known reason is a passing fault, not a matter for the administrator.
                    var problem = Problem(HttpStatusCode.BadRequest, code);
                    return (null, problem == TexterkennungProblem.Abgelehnt ? TexterkennungProblem.NichtErreichbar : problem);
                default:
                    document.Dispose();
                    break;
            }
        }
    }

    /// <summary>The service keeps results up to 24 hours; this one is deleted as soon as it is read. Best effort.</summary>
    private async Task DeleteResultAsync(Uri operation)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await SendAsync(HttpMethod.Delete, operation, null, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                LogDeleteFailed(_logger, OperationId(operation), (int)response.StatusCode);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or AuthenticationFailedException)
        {
            LogDeleteFailed(_logger, OperationId(operation), 0);
        }
    }

    private Uri Address(string path, string query) => new(_endpoint, $"{path}?api-version={Uri.EscapeDataString(_verbindung.ApiVersion)}{query}");

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri address, HttpContent? content, CancellationToken cancellationToken)
    {
        // The token goes nowhere but to the configured resource, whatever address an answer names.
        if (!string.Equals(address.Host, _endpoint.Host, StringComparison.OrdinalIgnoreCase) || address.Scheme != Uri.UriSchemeHttps)
        {
            throw new HttpRequestException("The recognition service named an address outside its endpoint.");
        }

        var token = await _credential.GetTokenAsync(new TokenRequestContext([Scope]), cancellationToken);
        using var request = new HttpRequestMessage(method, address) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return await _http.SendAsync(request, cancellationToken);
    }

    private static Uri? OperationAddress(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Operation-Location", out var values) && Uri.TryCreate(values.FirstOrDefault(), UriKind.Absolute, out var address) ? address : null;

    /// <summary>The last segment of the operation address: an ID of the service, no content.</summary>
    private static string OperationId(Uri operation) => operation.AbsolutePath.Split('/').LastOrDefault() ?? "-";

    private static TimeSpan RetryAfter(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is { } delta && delta <= TimeSpan.FromSeconds(10) ? delta : TimeSpan.FromSeconds(2);

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var inner = error.TryGetProperty("innererror", out var i) && i.ValueKind == JsonValueKind.Object && i.TryGetProperty("code", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() : null;
            return inner is null ? code : $"{code}/{inner}";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What a refusal means for the person: the length of the document, the file, a passing fault, or a matter for the administrator.</summary>
    internal static TexterkennungProblem Problem(HttpStatusCode status, string? code)
    {
        var text = code ?? string.Empty;
        if (text.Contains("PageLimit", StringComparison.OrdinalIgnoreCase) || text.Contains("TooManyPages", StringComparison.OrdinalIgnoreCase))
        {
            return TexterkennungProblem.ZuVieleSeiten;
        }

        if (status is HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType
            || text.Contains("TooLarge", StringComparison.OrdinalIgnoreCase) || text.Contains("ContentLength", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Unsupported", StringComparison.OrdinalIgnoreCase) || text.Contains("InvalidContent", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Corrupt", StringComparison.OrdinalIgnoreCase))
        {
            return TexterkennungProblem.ZuGross;
        }

        if (status is HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout || text.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
        {
            return TexterkennungProblem.ZeitUeberschritten;
        }

        return (int)status >= 500 || status == HttpStatusCode.TooManyRequests
            ? TexterkennungProblem.NichtErreichbar
            : TexterkennungProblem.Abgelehnt;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Text recognition of Unterlage {UnterlageId} accepted as operation {OperationId}.")]
    private static partial void LogAccepted(ILogger logger, Guid unterlageId, string operationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Text recognition of Unterlage {UnterlageId}, operation {OperationId}, ended with {Outcome}: {Pages} pages, {ChargedPages} charged, after {ElapsedMs} ms.")]
    private static partial void LogFinished(ILogger logger, Guid unterlageId, string operationId, string outcome, int pages, int chargedPages, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition of Unterlage {UnterlageId} refused by the service with status {Status}, code {Code}.")]
    private static partial void LogRefused(ILogger logger, Guid unterlageId, int status, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition operation {OperationId} failed with code {Code}.")]
    private static partial void LogOperationFailed(ILogger logger, string operationId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition of Unterlage {UnterlageId}, operation {OperationId}, timed out after {ElapsedMs} ms.")]
    private static partial void LogTimedOut(ILogger logger, Guid unterlageId, string operationId, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition of Unterlage {UnterlageId}, operation {OperationId}: the service answered with malformed JSON.")]
    private static partial void LogMalformed(ILogger logger, Guid unterlageId, string operationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text recognition service not reachable for Unterlage {UnterlageId} ({Error}).")]
    private static partial void LogUnreachable(ILogger logger, Guid unterlageId, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sign-in to the text recognition service failed for Unterlage {UnterlageId}.")]
    private static partial void LogSignInFailed(ILogger logger, Guid unterlageId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} has more than {MaxSeiten} pages and was not sent for text recognition.")]
    private static partial void LogTooManyPages(ILogger logger, Guid unterlageId, int maxSeiten);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Result of text recognition operation {OperationId} could not be deleted (status {Status}); the service deletes it within 24 hours.")]
    private static partial void LogDeleteFailed(ILogger logger, string operationId, int status);
}
