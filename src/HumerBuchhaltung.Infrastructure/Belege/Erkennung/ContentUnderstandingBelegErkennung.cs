using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Belege;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Reads a Beleg with Azure AI Content Understanding over its REST API (version 2025-11-01): the
/// document goes inline to <c>analyzers/{id}:analyze</c>, the result is polled from the address the
/// service names and deleted there right after reading. Signs in with Microsoft Entra ID
/// (<see cref="TokenCredential"/>: managed identity in Azure, the developer's sign-in locally); there
/// is no key.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer is the application's own (<c>humerBeleg.analyzer.json</c>). Before the first
/// recognition after a start it is checked and, when missing or of another version, created; so the
/// field schema the parser expects always ships with the parser, and no step in the portal is needed.
/// The model deployments are named in every request, so the resource needs no default settings.
/// </para>
/// <para>
/// Retried only where nothing can have been charged twice: an analysis refused with 429 or 503
/// (not accepted) once, polling as often as the time allows. The log gets the Beleg ID, the
/// operation ID, status codes and durations – never content, names or amounts.
/// </para>
/// </remarks>
internal sealed partial class ContentUnderstandingBelegErkennung : IBelegErkennung
{
    private const string Scope = "https://cognitiveservices.azure.com/.default";
    private const string SchemaTag = "humerSchema";
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly SemaphoreSlim AnalyzerGate = new(1, 1);
    private static string? s_analyzerReady;

    private readonly HttpClient _http;
    private readonly TokenCredential _credential;
    private readonly BelegerkennungOptions _options;
    private readonly ILogger<ContentUnderstandingBelegErkennung> _logger;
    private readonly Uri _endpoint;

    public ContentUnderstandingBelegErkennung(HttpClient http, TokenCredential credential, IOptions<BelegerkennungOptions> options, ILogger<ContentUnderstandingBelegErkennung> logger)
    {
        _http = http;
        _credential = credential;
        _options = options.Value;
        _logger = logger;
        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("Belegerkennung:Enabled and Belegerkennung:Endpoint must be configured.");
        }

        var endpoint = _options.Endpoint!;
        _endpoint = new Uri(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
    }

    public bool IsAvailable => true;

    public int MaxSeiten => _options.MaxSeiten;

    private string Quelle => $"Azure Content Understanding, {_options.AnalyzerId}";

    public async Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        using var content = new MemoryStream();
        await eingabe.Content.CopyToAsync(content, cancellationToken);
        var bytes = content.ToArray();
        if (eingabe.MediaType == "application/pdf" && PdfSeiten.Schaetzen(bytes) > _options.MaxSeiten)
        {
            LogTooManyPages(_logger, eingabe.BelegId, _options.MaxSeiten);
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.ZuVieleSeiten);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.Timeout);
        var watch = Stopwatch.StartNew();
        try
        {
            if (await EnsureAnalyzerAsync(timeout.Token) is { } analyzerProblem)
            {
                return BelegErkennungAntwort.Failed(analyzerProblem);
            }

            var (operation, problem) = await StartAsync(eingabe, bytes, timeout.Token);
            if (operation is null)
            {
                return BelegErkennungAntwort.Failed(problem!.Value);
            }

            var (result, pollProblem) = await PollAsync(operation, timeout.Token);
            _ = DeleteResultAsync(operation);
            LogFinished(_logger, eingabe.BelegId, result is not null ? "Succeeded" : pollProblem.ToString()!, watch.ElapsedMilliseconds);
            if (result is not { } document)
            {
                return BelegErkennungAntwort.Failed(pollProblem!.Value);
            }

            using (document)
            {
                return BelegErkennungAntwort.Ok(ContentUnderstandingErgebnis.Lesen(document.RootElement, Quelle));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogTimedOut(_logger, eingabe.BelegId, watch.ElapsedMilliseconds);
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, eingabe.BelegId, exception.HttpRequestError.ToString());
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
        catch (AuthenticationFailedException)
        {
            LogSignInFailed(_logger, eingabe.BelegId);
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.Abgelehnt);
        }
    }

    // --- Analyzer -----------------------------------------------------------------------------------

    /// <summary>The definition the application sends: the shipped schema with the configured models and location.</summary>
    internal static JsonObject AnalyzerDefinition(BelegerkennungOptions options)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HumerBuchhaltung.Infrastructure.Belege.Erkennung.humerBeleg.analyzer.json")
            ?? throw new InvalidOperationException("The analyzer definition is not embedded.");
        var definition = JsonNode.Parse(stream)!.AsObject();
        definition["models"] = new JsonObject { ["completion"] = options.CompletionModel, ["embedding"] = options.EmbeddingModel };
        definition["processingLocation"] = options.ProcessingLocation;
        var version = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(definition.ToJsonString())))[..16];
        definition["tags"] = new JsonObject { [SchemaTag] = version };
        return definition;
    }

    private async Task<BelegErkennungProblem?> EnsureAnalyzerAsync(CancellationToken cancellationToken)
    {
        // A prebuilt analyzer (fallback, for example prebuilt-invoice) belongs to the service and is never written.
        if (_options.AnalyzerId.StartsWith("prebuilt-", StringComparison.Ordinal))
        {
            return null;
        }

        var definition = AnalyzerDefinition(_options);
        var version = definition["tags"]![SchemaTag]!.GetValue<string>();
        if (s_analyzerReady == version)
        {
            return null;
        }

        await AnalyzerGate.WaitAsync(cancellationToken);
        try
        {
            if (s_analyzerReady == version)
            {
                return null;
            }

            var address = Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}");
            using (var get = await SendAsync(HttpMethod.Get, address, null, cancellationToken))
            {
                if (get.IsSuccessStatusCode)
                {
                    using var existing = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                    if (existing.RootElement.TryGetProperty("tags", out var tags) && tags.TryGetProperty(SchemaTag, out var tag) && tag.GetString() == version)
                    {
                        s_analyzerReady = version;
                        return null;
                    }
                }
                else if (get.StatusCode != HttpStatusCode.NotFound)
                {
                    LogAnalyzerFailed(_logger, (int)get.StatusCode);
                    return Problem(get.StatusCode, null);
                }
            }

            using var put = await SendAsync(HttpMethod.Put, Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}", "&allowReplace=true"), JsonContent(definition), cancellationToken);
            if (!put.IsSuccessStatusCode)
            {
                LogAnalyzerFailed(_logger, (int)put.StatusCode);
                return Problem(put.StatusCode, null);
            }

            if (OperationAddress(put) is { } operation)
            {
                var (result, problem) = await PollAsync(operation, cancellationToken);
                result?.Dispose();
                if (problem is not null)
                {
                    return BelegErkennungProblem.Abgelehnt;
                }
            }

            LogAnalyzerCreated(_logger, _options.AnalyzerId);
            s_analyzerReady = version;
            return null;
        }
        finally
        {
            AnalyzerGate.Release();
        }
    }

    // --- Analysis ------------------------------------------------------------------------------------

    private async Task<(Uri? Operation, BelegErkennungProblem? Problem)> StartAsync(BelegErkennungEingabe eingabe, byte[] bytes, CancellationToken cancellationToken)
    {
        var input = new JsonObject { ["data"] = Convert.ToBase64String(bytes), ["mimeType"] = eingabe.MediaType };
        if (eingabe.MediaType == "application/pdf")
        {
            // Only these pages are read and charged, whatever the estimate of the page count missed.
            input["range"] = $"1-{_options.MaxSeiten}";
        }

        var body = new JsonObject
        {
            ["inputs"] = new JsonArray(input),
            ["modelDeployments"] = new JsonObject
            {
                [_options.CompletionModel] = _options.CompletionDeployment,
                [_options.EmbeddingModel] = _options.EmbeddingDeployment,
            },
        };
        var address = Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}:analyze", $"&processingLocation={Uri.EscapeDataString(_options.ProcessingLocation)}");
        for (var attempt = 1; ; attempt++)
        {
            using var response = await SendAsync(HttpMethod.Post, address, JsonContent(body), cancellationToken);
            if (response.StatusCode == HttpStatusCode.Accepted && OperationAddress(response) is { } operation)
            {
                LogAccepted(_logger, eingabe.BelegId, OperationId(operation));
                return (operation, null);
            }

            // Not accepted: nothing runs and nothing is charged, so one more try is safe.
            if (attempt == 1 && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(RetryAfter(response), cancellationToken);
                continue;
            }

            var code = await ErrorCodeAsync(response, cancellationToken);
            LogRefused(_logger, eingabe.BelegId, (int)response.StatusCode, code ?? "-");
            return (null, Problem(response.StatusCode, code));
        }
    }

    private async Task<(JsonDocument? Result, BelegErkennungProblem? Problem)> PollAsync(Uri operation, CancellationToken cancellationToken)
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
            var status = document.RootElement.TryGetProperty("status", out var value) ? value.GetString() : null;
            switch (status)
            {
                case "Succeeded":
                    return (document, null);
                case "Failed" or "Canceled":
                    var code = document.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var c) ? c.GetString() : null;
                    document.Dispose();
                    LogOperationFailed(_logger, OperationId(operation), code ?? "-");
                    // A failed analysis without a known reason is a passing fault, not a matter for the administrator.
                    var problem = Problem(HttpStatusCode.BadRequest, code);
                    return (null, problem == BelegErkennungProblem.Abgelehnt ? BelegErkennungProblem.NichtErreichbar : problem);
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

    // --- HTTP ----------------------------------------------------------------------------------------

    private Uri Address(string path, string query = "") => new(_endpoint, $"{path}?api-version={Uri.EscapeDataString(_options.ApiVersion)}{query}");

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

    private static StringContent JsonContent(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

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
            if (!document.RootElement.TryGetProperty("error", out var error))
            {
                return null;
            }

            var code = error.TryGetProperty("code", out var c) ? c.GetString() : null;
            var inner = error.TryGetProperty("innererror", out var i) && i.TryGetProperty("code", out var ic) ? ic.GetString() : null;
            return inner is null ? code : $"{code}/{inner}";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What a refusal means for the person: the file, its length, a passing fault, or a matter for the administrator.</summary>
    internal static BelegErkennungProblem Problem(HttpStatusCode status, string? code)
    {
        var text = code ?? string.Empty;
        if (status == HttpStatusCode.RequestEntityTooLarge || text.Contains("PageLimit", StringComparison.OrdinalIgnoreCase) || text.Contains("TooLarge", StringComparison.OrdinalIgnoreCase) || text.Contains("ContentLength", StringComparison.OrdinalIgnoreCase))
        {
            return BelegErkennungProblem.ZuVieleSeiten;
        }

        if (status == HttpStatusCode.UnsupportedMediaType || text.Contains("Unsupported", StringComparison.OrdinalIgnoreCase) || text.Contains("InvalidContent", StringComparison.OrdinalIgnoreCase) || text.Contains("InvalidImage", StringComparison.OrdinalIgnoreCase) || text.Contains("Corrupt", StringComparison.OrdinalIgnoreCase))
        {
            return BelegErkennungProblem.FormatNichtUnterstuetzt;
        }

        return (int)status >= 500 || status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
            ? BelegErkennungProblem.NichtErreichbar
            : BelegErkennungProblem.Abgelehnt;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of Beleg {BelegId} accepted as operation {OperationId}.")]
    private static partial void LogAccepted(ILogger logger, Guid belegId, string operationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of Beleg {BelegId} ended with {Outcome} after {ElapsedMs} ms.")]
    private static partial void LogFinished(ILogger logger, Guid belegId, string outcome, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of Beleg {BelegId} refused by the service with status {Status}, code {Code}.")]
    private static partial void LogRefused(ILogger logger, Guid belegId, int status, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition operation {OperationId} failed with code {Code}.")]
    private static partial void LogOperationFailed(ILogger logger, string operationId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of Beleg {BelegId} timed out after {ElapsedMs} ms.")]
    private static partial void LogTimedOut(ILogger logger, Guid belegId, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition service not reachable for Beleg {BelegId} ({Error}).")]
    private static partial void LogUnreachable(ILogger logger, Guid belegId, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sign-in to the recognition service failed for Beleg {BelegId}.")]
    private static partial void LogSignInFailed(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} has more than {MaxSeiten} pages and was not sent for recognition.")]
    private static partial void LogTooManyPages(ILogger logger, Guid belegId, int maxSeiten);

    [LoggerMessage(Level = LogLevel.Error, Message = "The recognition analyzer could not be checked or created: status {Status}.")]
    private static partial void LogAnalyzerFailed(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition analyzer {AnalyzerId} created or updated.")]
    private static partial void LogAnalyzerCreated(ILogger logger, string analyzerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Result of recognition operation {OperationId} could not be deleted (status {Status}); the service deletes it within 24 hours.")]
    private static partial void LogDeleteFailed(ILogger logger, string operationId, int status);
}

/// <summary>
/// The number of pages of a PDF, estimated from its page objects without reading it as a PDF. Good
/// enough to refuse a long document before it is sent; a PDF that hides its page objects in
/// compressed streams counts as 0 and is limited by the page range sent instead.
/// </summary>
internal static partial class PdfSeiten
{
    public static int Schaetzen(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return PageObject().Count(Encoding.Latin1.GetString(pdf));
    }

    [GeneratedRegex(@"/Type\s*/Page(?![a-zA-Z])")]
    private static partial Regex PageObject();
}
