using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    private static readonly TimeSpan AnalyzerTimeout = TimeSpan.FromSeconds(90);
    private static readonly SemaphoreSlim AnalyzerGate = new(1, 1);
    private static string? s_analyzerReady;
    private static string? s_defaultsReady;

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
        if (!BelegerkennungRegeln.UnterstuetzteDateiarten.Contains(eingabe.MediaType))
        {
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.DateiartNichtUnterstuetzt);
        }

        if (eingabe.Size > BelegerkennungRegeln.MaxBytes)
        {
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.ZuGross);
        }

        // One copy of the file and one of the request body, nothing more: the body is written straight as UTF-8 with the file as Base64.
        var datei = await ReadAsync(eingabe, cancellationToken);
        if (datei is null)
        {
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.ZuGross);
        }

        int? seitenDerDatei = null;
        if (eingabe.MediaType == "application/pdf")
        {
            var seiten = PdfSeiten.Schaetzen(datei.Value.Span);
            if (seiten > _options.MaxSeiten)
            {
                LogTooManyPages(_logger, eingabe.BelegId, _options.MaxSeiten);
                return BelegErkennungAntwort.Failed(BelegErkennungProblem.ZuVieleSeiten);
            }

            seitenDerDatei = seiten > 0 ? seiten : null;
        }

        var body = Body(datei.Value.Span, eingabe.MediaType);
        datei = null;

        var watch = Stopwatch.StartNew();
        Uri? operation = null;
        try
        {
            // Until the service accepts, the request may end the run: nothing is charged yet.
            using (var vorAnnahme = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                vorAnnahme.CancelAfter(_options.Timeout);
                for (var versuch = 1; operation is null; versuch++)
                {
                    if (await EnsureAnalyzerAsync(cancellationToken) is { } analyzerProblem)
                    {
                        return BelegErkennungAntwort.Failed(analyzerProblem);
                    }

                    var (accepted, problem, analyzerFehlt, defaultsFehlen) = await StartAsync(eingabe.BelegId, body, vorAnnahme.Token);
                    if (accepted is not null)
                    {
                        operation = accepted;
                    }
                    else if (analyzerFehlt && versuch == 1)
                    {
                        // Deleted at the service since it was checked: create it once more and try again.
                        s_analyzerReady = null;
                    }
                    else if (defaultsFehlen && versuch == 1)
                    {
                        // The service misses the model mapping: set it once more, unconditionally, and try again.
                        if (await ErneuereStandardwerteAsync(cancellationToken) is { } defaultsProblem)
                        {
                            return BelegErkennungAntwort.Failed(defaultsProblem);
                        }
                    }
                    else
                    {
                        return BelegErkennungAntwort.Failed(problem!.Value);
                    }
                }
            }

            // Accepted and charged: the result is fetched to the end, whatever happens to the request.
            using var nachAnnahme = new CancellationTokenSource(_options.Timeout);
            var (result, pollProblem) = await PollAsync(operation, nachAnnahme.Token);
            LogFinished(_logger, eingabe.BelegId, OperationId(operation), result is not null ? "Succeeded" : pollProblem.ToString()!, watch.ElapsedMilliseconds);
            if (result is not { } document)
            {
                return BelegErkennungAntwort.Failed(pollProblem!.Value);
            }

            using (document)
            {
                return BelegErkennungAntwort.Ok(ContentUnderstandingErgebnis.Lesen(document.RootElement, Quelle) with { SeitenDerDatei = seitenDerDatei });
            }
        }
        catch (OperationCanceledException) when (operation is not null || !cancellationToken.IsCancellationRequested)
        {
            LogTimedOut(_logger, eingabe.BelegId, operation is null ? "-" : OperationId(operation), watch.ElapsedMilliseconds);
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, eingabe.BelegId, exception.HttpRequestError.ToString());
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
        catch (JsonException)
        {
            LogMalformed(_logger, eingabe.BelegId, operation is null ? "-" : OperationId(operation));
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.NichtErreichbar);
        }
        catch (AuthenticationFailedException)
        {
            LogSignInFailed(_logger, eingabe.BelegId);
            return BelegErkennungAntwort.Failed(BelegErkennungProblem.Abgelehnt);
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
    /// Creates the analyzer if it is missing or outdated, outside anyone's wait: the hosted
    /// <see cref="BelegerkennungVorbereitung"/> calls this after the start.
    /// </summary>
    internal async Task<BelegErkennungProblem?> VorbereitenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await EnsureAnalyzerAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or AuthenticationFailedException or OperationCanceledException)
        {
            LogAnalyzerFailed(_logger, "prepare", 0, exception.GetType().Name, "-");
            return BelegErkennungProblem.NichtErreichbar;
        }
    }

    /// <summary>The file, read once into a buffer of its stored size; null when it is larger than recognition takes.</summary>
    private static async Task<ReadOnlyMemory<byte>?> ReadAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream((int)Math.Min(eingabe.Size, BelegerkennungRegeln.MaxBytes));
        var chunk = new byte[81920];
        int read;
        while ((read = await eingabe.Content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > BelegerkennungRegeln.MaxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.TryGetBuffer(out var segment) ? segment.AsMemory() : buffer.ToArray();
    }

    /// <summary>The request body: the file inline as Base64, the model deployments of this resource.</summary>
    private ReadOnlyMemory<byte> Body(ReadOnlySpan<byte> datei, string mediaType)
    {
        var body = new ArrayBufferWriter<byte>((datei.Length * 4 / 3) + 1024);
        using (var writer = new Utf8JsonWriter(body))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("inputs");
            writer.WriteStartObject();
            writer.WriteBase64String("data", datei);
            writer.WriteString("mimeType", mediaType);
            if (mediaType == "application/pdf")
            {
                // Only these pages are read and charged, whatever the estimate of the page count missed.
                writer.WriteString("range", $"1-{_options.MaxSeiten}");
            }

            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartObject("modelDeployments");
            writer.WriteString(_options.CompletionModel, _options.CompletionDeployment);
            writer.WriteString(_options.EmbeddingModel, _options.EmbeddingDeployment);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return body.WrittenMemory;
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

    /// <summary>
    /// The model-to-deployment mapping the resource defaults must hold for this application: our two
    /// model names exactly (they are what the analyzer names in <c>models</c>), and the aliases the
    /// prebuilt analyzers reference, but those only where the resource has none yet.
    /// </summary>
    internal static (IReadOnlyDictionary<string, string> Eigene, IReadOnlyDictionary<string, string> WennFehlend) Standardwerte(BelegerkennungOptions options) =>
    (
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [options.CompletionModel] = options.CompletionDeployment,
            [options.EmbeddingModel] = options.EmbeddingDeployment,
        },
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prebuilt-analyzer-completion"] = options.CompletionDeployment,
            ["prebuilt-analyzer-completion-mini"] = options.CompletionDeployment,
            ["prebuilt-analyzer-embedding"] = options.EmbeddingDeployment,
        });

    private string StandardwerteKey => $"{_endpoint}|{_options.CompletionModel}={_options.CompletionDeployment}|{_options.EmbeddingModel}={_options.EmbeddingDeployment}";

    private async Task<BelegErkennungProblem?> EnsureAnalyzerAsync(CancellationToken cancellationToken)
    {
        var definition = AnalyzerDefinition(_options);
        var version = definition["tags"]![SchemaTag]!.GetValue<string>();
        var prebuilt = _options.AnalyzerId.StartsWith("prebuilt-", StringComparison.Ordinal);
        if (s_defaultsReady == StandardwerteKey && (prebuilt || s_analyzerReady == version))
        {
            return null;
        }

        // Preparing has its own time budget, apart from the time the analysis may take.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(AnalyzerTimeout);
        cancellationToken = budget.Token;
        await AnalyzerGate.WaitAsync(cancellationToken);
        try
        {
            // The resource must know which deployment serves our models before an analyzer naming them can be created.
            if (await EnsureDefaultsAsync(force: false, cancellationToken) is { } defaultsProblem)
            {
                return defaultsProblem;
            }

            // A prebuilt analyzer (fallback, for example prebuilt-invoice) belongs to the service and is never written.
            if (prebuilt || s_analyzerReady == version)
            {
                return null;
            }

            var address = Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}");
            using (var get = await SendAsync(HttpMethod.Get, address, null, cancellationToken))
            {
                if (get.IsSuccessStatusCode)
                {
                    using var existing = await JsonDocument.ParseAsync(await get.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                    if (existing.RootElement.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty(SchemaTag, out var tag) && tag.ValueKind == JsonValueKind.String && tag.GetString() == version)
                    {
                        s_analyzerReady = version;
                        return null;
                    }
                }
                else if (get.StatusCode != HttpStatusCode.NotFound)
                {
                    var (getCode, getMessage) = await ErrorAsync(get, cancellationToken);
                    LogAnalyzerFailed(_logger, "check", (int)get.StatusCode, getCode ?? "-", getMessage ?? "-");
                    return Problem(get.StatusCode, getCode) == BelegErkennungProblem.NichtErreichbar ? BelegErkennungProblem.NichtErreichbar : BelegErkennungProblem.Abgelehnt;
                }
            }

            for (var versuch = 1; ; versuch++)
            {
                using var put = await SendAsync(HttpMethod.Put, Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}", "&allowReplace=true"), JsonContent(definition), cancellationToken);
                if (put.IsSuccessStatusCode)
                {
                    if (OperationAddress(put) is { } operation)
                    {
                        var (result, problem) = await PollAsync(operation, cancellationToken);
                        result?.Dispose();
                        if (problem is not null)
                        {
                            LogAnalyzerFailed(_logger, "create (operation " + OperationId(operation) + ")", (int)put.StatusCode, problem.Value.ToString(), "-");
                            return BelegErkennungProblem.Abgelehnt;
                        }
                    }

                    LogAnalyzerCreated(_logger, _options.AnalyzerId);
                    s_analyzerReady = version;
                    return null;
                }

                // A refused schema must not read as a refused file: it is a matter for the administrator.
                var (putCode, putMessage) = await ErrorAsync(put, cancellationToken);
                LogAnalyzerFailed(_logger, "create", (int)put.StatusCode, putCode ?? "-", putMessage ?? "-");
                if (IstDefaultsNotSet(putCode) && versuch == 1)
                {
                    // The service still misses a mapping: set the defaults once more, unconditionally, and try again.
                    if (await EnsureDefaultsAsync(force: true, cancellationToken) is { } again)
                    {
                        return again;
                    }

                    continue;
                }

                return IstDefaultsNotSet(putCode) ? BelegErkennungProblem.StandardwerteNichtGesetzt
                    : Problem(put.StatusCode, putCode) == BelegErkennungProblem.NichtErreichbar ? BelegErkennungProblem.NichtErreichbar
                    : BelegErkennungProblem.Abgelehnt;
            }
        }
        finally
        {
            AnalyzerGate.Release();
        }
    }

    /// <summary>
    /// Makes the resource defaults map our models to our deployments. Reads them first and sends only
    /// what is missing or different (a JSON merge patch never removes a mapping it does not name), so it
    /// is safe when two instances start at once and leaves every mapping that is not ours as it is.
    /// With <paramref name="force"/> our own mapping is sent even when it reads as present.
    /// </summary>
    private async Task<BelegErkennungProblem?> EnsureDefaultsAsync(bool force, CancellationToken cancellationToken)
    {
        if (!force && s_defaultsReady == StandardwerteKey)
        {
            return null;
        }

        var address = Address("contentunderstanding/defaults");
        var vorhanden = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var get = await SendAsync(HttpMethod.Get, address, null, cancellationToken))
        {
            var text = get.IsSuccessStatusCode ? await get.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            if (get.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(text))
            {
                // Model and deployment names only; no document content in here.
                using var defaults = JsonDocument.Parse(text);
                if (defaults.RootElement.ValueKind == JsonValueKind.Object
                    && defaults.RootElement.TryGetProperty("modelDeployments", out var mapping)
                    && mapping.ValueKind == JsonValueKind.Object)
                {
                    foreach (var entry in mapping.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.String))
                    {
                        vorhanden[entry.Name] = entry.Value.GetString()!;
                    }
                }
            }
            else if (!get.IsSuccessStatusCode && get.StatusCode != HttpStatusCode.NotFound)
            {
                // Seen at the real service: while nothing is set yet, reading the defaults itself answers
                // 400 „DefaultsNotSet“. That is „nothing set“, not a failure – go on and set them.
                var (code, message) = await ErrorAsync(get, cancellationToken);
                if (!IstDefaultsNotSet(code))
                {
                    LogDefaultsFailed(_logger, "read", (int)get.StatusCode, code ?? "-", message ?? "-");
                    return (int)get.StatusCode >= 500 || get.StatusCode == HttpStatusCode.TooManyRequests ? BelegErkennungProblem.NichtErreichbar : BelegErkennungProblem.StandardwerteNichtGesetzt;
                }
            }
        }

        var (eigene, wennFehlend) = Standardwerte(_options);
        var patch = new JsonObject();
        foreach (var (model, deployment) in eigene)
        {
            if (force || !vorhanden.TryGetValue(model, out var aktuell) || aktuell != deployment)
            {
                patch[model] = deployment;
            }
        }

        foreach (var (alias, deployment) in wennFehlend.Where(entry => !vorhanden.ContainsKey(entry.Key)))
        {
            patch[alias] = deployment;
        }

        if (patch.Count == 0)
        {
            s_defaultsReady = StandardwerteKey;
            return null;
        }

        var keys = string.Join(", ", patch.Select(entry => entry.Key));
        var body = new JsonObject { ["modelDeployments"] = patch }.ToJsonString();
        foreach (var mediaType in new[] { "application/merge-patch+json", "application/json" })
        {
            using var response = await SendAsync(HttpMethod.Patch, address, new StringContent(body, Encoding.UTF8, mediaType), cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                LogDefaultsSet(_logger, keys);
                s_defaultsReady = StandardwerteKey;
                return null;
            }

            var (code, message) = await ErrorAsync(response, cancellationToken);
            LogDefaultsFailed(_logger, $"set ({keys}) as {mediaType}", (int)response.StatusCode, code ?? "-", message ?? "-");

            // The reference names merge-patch, the quickstart sends plain JSON: the other one once, only for a refused media type.
            if (response.StatusCode != HttpStatusCode.UnsupportedMediaType)
            {
                return (int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests ? BelegErkennungProblem.NichtErreichbar : BelegErkennungProblem.StandardwerteNichtGesetzt;
            }
        }

        return BelegErkennungProblem.StandardwerteNichtGesetzt;
    }

    private async Task<BelegErkennungProblem?> ErneuereStandardwerteAsync(CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(AnalyzerTimeout);
        await AnalyzerGate.WaitAsync(budget.Token);
        try
        {
            return await EnsureDefaultsAsync(force: true, budget.Token);
        }
        finally
        {
            AnalyzerGate.Release();
        }
    }

    private static bool IstDefaultsNotSet(string? code) => code is not null && code.Contains("DefaultsNotSet", StringComparison.OrdinalIgnoreCase);

    // --- Analysis ------------------------------------------------------------------------------------

    private async Task<(Uri? Operation, BelegErkennungProblem? Problem, bool AnalyzerFehlt, bool DefaultsFehlen)> StartAsync(Guid belegId, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        var address = Address($"contentunderstanding/analyzers/{Uri.EscapeDataString(_options.AnalyzerId)}:analyze", $"&processingLocation={Uri.EscapeDataString(_options.ProcessingLocation)}");
        for (var attempt = 1; ; attempt++)
        {
            var content = new ReadOnlyMemoryContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await SendAsync(HttpMethod.Post, address, content, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Accepted && OperationAddress(response) is { } operation)
            {
                LogAccepted(_logger, belegId, OperationId(operation));
                return (operation, null, false, false);
            }

            // Not accepted: nothing runs and nothing is charged, so one more try is safe.
            if (attempt == 1 && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(RetryAfter(response), cancellationToken);
                continue;
            }

            var code = await ErrorCodeAsync(response, cancellationToken);
            LogRefused(_logger, belegId, (int)response.StatusCode, code ?? "-");
            return IstDefaultsNotSet(code)
                ? (null, BelegErkennungProblem.StandardwerteNichtGesetzt, false, true)
                : (null, Problem(response.StatusCode, code), response.StatusCode == HttpStatusCode.NotFound, false);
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

    /// <summary>
    /// Code and message of a refusal of the defaults or the analyzer. Their message names models,
    /// deployments and schema, never content of a document, so it may go into the log – shortened to
    /// one line. Never used for answers about a document (analyze, results).
    /// </summary>
    private static async Task<(string? Code, string? Message)> ErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            var inner = error.TryGetProperty("innererror", out var i) && i.ValueKind == JsonValueKind.Object && i.TryGetProperty("code", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() : null;
            var message = error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            if (message is not null)
            {
                message = string.Join(' ', message.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
                message = message.Length > 400 ? message[..400] + "…" : message;
            }

            return (inner is null ? code : $"{code}/{inner}", message);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition of Beleg {BelegId}, operation {OperationId}, ended with {Outcome} after {ElapsedMs} ms.")]
    private static partial void LogFinished(ILogger logger, Guid belegId, string operationId, string outcome, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of Beleg {BelegId} refused by the service with status {Status}, code {Code}.")]
    private static partial void LogRefused(ILogger logger, Guid belegId, int status, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition operation {OperationId} failed with code {Code}.")]
    private static partial void LogOperationFailed(ILogger logger, string operationId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of Beleg {BelegId}, operation {OperationId}, timed out after {ElapsedMs} ms.")]
    private static partial void LogTimedOut(ILogger logger, Guid belegId, string operationId, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition of Beleg {BelegId}, operation {OperationId}: the service answered with malformed JSON.")]
    private static partial void LogMalformed(ILogger logger, Guid belegId, string operationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recognition service not reachable for Beleg {BelegId} ({Error}).")]
    private static partial void LogUnreachable(ILogger logger, Guid belegId, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sign-in to the recognition service failed for Beleg {BelegId}.")]
    private static partial void LogSignInFailed(ILogger logger, Guid belegId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Beleg {BelegId} has more than {MaxSeiten} pages and was not sent for recognition.")]
    private static partial void LogTooManyPages(ILogger logger, Guid belegId, int maxSeiten);

    [LoggerMessage(Level = LogLevel.Error, Message = "The recognition analyzer could not be prepared, step {Step}: status {Status}, code {Code}, message {ServiceMessage}.")]
    private static partial void LogAnalyzerFailed(ILogger logger, string step, int status, string code, string serviceMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "The model defaults of the recognition resource could not be set, step {Step}: status {Status}, code {Code}, message {ServiceMessage}.")]
    private static partial void LogDefaultsFailed(ILogger logger, string step, int status, string code, string serviceMessage);

    [LoggerMessage(Level = LogLevel.Information, Message = "Model defaults of the recognition resource set for {Keys}.")]
    private static partial void LogDefaultsSet(ILogger logger, string keys);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recognition analyzer {AnalyzerId} created or updated.")]
    private static partial void LogAnalyzerCreated(ILogger logger, string analyzerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Result of recognition operation {OperationId} could not be deleted (status {Status}); the service deletes it within 24 hours.")]
    private static partial void LogDeleteFailed(ILogger logger, string operationId, int status);
}

/// <summary>
/// The number of pages of a PDF, estimated from its page objects („/Type /Page“, not „/Pages“) without
/// reading it as a PDF and without copying it. Good enough to refuse a long document before it is sent;
/// a PDF that hides its page objects in compressed streams counts as 0 and is limited by the page
/// range sent instead.
/// </summary>
internal static class PdfSeiten
{
    public static int Schaetzen(ReadOnlySpan<byte> pdf)
    {
        ReadOnlySpan<byte> type = "/Type"u8;
        ReadOnlySpan<byte> page = "/Page"u8;
        var count = 0;
        var rest = pdf;
        int index;
        while ((index = rest.IndexOf(type)) >= 0)
        {
            rest = rest[(index + type.Length)..];
            var skip = 0;
            while (skip < rest.Length && rest[skip] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
            {
                skip++;
            }

            var candidate = rest[skip..];
            if (candidate.StartsWith(page) && (candidate.Length == page.Length || !char.IsAsciiLetter((char)candidate[page.Length])))
            {
                count++;
            }
        }

        return count;
    }
}
