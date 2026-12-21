using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Assistent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// The model of the Assistent in Azure OpenAI (Foundry Models), over the Responses API of the v1 interface:
/// <c>POST {endpoint}openai/v1/responses</c> without <c>api-version</c>. Signs in with Microsoft Entra ID
/// (<see cref="TokenCredential"/>: managed identity in Azure, the developer's sign-in locally); there is no key.
/// </summary>
/// <remarks>
/// <para>
/// The Responses API, not Chat Completions: for the deployed reasoning model (gpt-6.1-sol) Microsoft documents function
/// tools on <c>/responses</c> only. Every request is stateless (<c>store: false</c>): nothing of a conversation is kept at
/// the service beyond the call; the reasoning of a turn comes back encrypted (<c>reasoning.encrypted_content</c>) and is
/// handed back unchanged with the tool results of the same turn, as the documentation asks for stateless use.
/// </para>
/// <para>
/// Retried only where nothing can have been charged: a request refused with 429 or 503 once, after the time the service
/// names (at most ten seconds). The log gets the kind of call, status, error code of the service, the request ID of the
/// service, duration and token counts – never a question, answer, tool result, instruction or schema.
/// </para>
/// </remarks>
internal sealed partial class AzureOpenAiAssistentModell : IAssistentModell
{
    private readonly HttpClient _http;
    private readonly TokenCredential _credential;
    private readonly AssistentOptions _options;
    private readonly ILogger<AzureOpenAiAssistentModell> _logger;
    private readonly Uri _endpoint;

    public AzureOpenAiAssistentModell(HttpClient http, TokenCredential credential, IOptions<AssistentOptions> options, ILogger<AzureOpenAiAssistentModell> logger)
    {
        _http = http;
        _credential = credential;
        _options = options.Value;
        _logger = logger;
        if (!_options.IsConfigured)
        {
            throw new InvalidOperationException("Assistent:Enabled, Assistent:Endpoint and Assistent:Deployment must be configured.");
        }

        var endpoint = _options.Endpoint!;
        _endpoint = new Uri(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
    }

    public bool IsAvailable => true;

    public string Quelle => $"Azure OpenAI, {_options.Deployment}";

    private Uri ResponsesAddress => new(_endpoint, "openai/v1/responses");

    public async Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var body = new JsonObject
        {
            ["model"] = _options.Deployment,
            ["instructions"] = anfrage.Anweisungen,
            ["input"] = Eingabe(anfrage.Verlauf),
            ["store"] = false,
            ["include"] = new JsonArray("reasoning.encrypted_content"),
            ["max_output_tokens"] = Math.Min(anfrage.MaxAusgabeTokens, _options.MaxAusgabeTokens),
            ["reasoning"] = new JsonObject { ["effort"] = _options.ReasoningEffort },
        };
        if (anfrage.Werkzeuge.Count > 0)
        {
            body["tools"] = new JsonArray([.. anfrage.Werkzeuge.Select(Werkzeug)]);
            body["tool_choice"] = "auto";
            body["parallel_tool_calls"] = true;
        }

        var (antwort, verbrauch, problem) = await SendAsync("answer", ResponsesAddress, body, cancellationToken);
        if (antwort is null)
        {
            return ModellAntwort.Failed(problem!.Value, verbrauch);
        }

        using (antwort)
        {
            return Lesen(antwort.RootElement, verbrauch);
        }
    }

    /// <summary>
    /// A structured answer from the deployment of its tier: the cheap one (<see cref="AssistentOptions.GuenstigesDeployment"/>
    /// with <see cref="AssistentOptions.GuenstigerReasoningEffort"/>) when asked for and set, else the standard one with its
    /// reasoning effort – an effort of the cheap model the standard one might refuse never goes there.
    /// </summary>
    public async Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var guenstig = anfrage.Stufe == Domain.Assistent.ModellStufe.Guenstig && _options.GuenstigEingerichtet;
        var body = new JsonObject
        {
            ["model"] = guenstig ? _options.GuenstigesDeployment.Trim() : _options.Deployment,
            ["instructions"] = anfrage.Anweisungen,
            ["input"] = new JsonArray(Nachricht("user", anfrage.Eingabe)),
            ["store"] = false,
            ["max_output_tokens"] = Math.Min(anfrage.MaxAusgabeTokens, _options.MaxAusgabeTokens),
            ["reasoning"] = new JsonObject { ["effort"] = guenstig ? _options.GuenstigerReasoningEffort : _options.ReasoningEffort },
            ["text"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["name"] = anfrage.SchemaName,
                    ["schema"] = JsonNode.Parse(anfrage.Schema),
                    ["strict"] = true,
                },
            },
        };

        var (antwort, verbrauch, problem) = await SendAsync(guenstig ? "structured, cheap" : "structured", ResponsesAddress, body, cancellationToken, anfrage.Zeitlimit);
        if (antwort is null)
        {
            return new StrukturierteAntwort(null, verbrauch, problem);
        }

        using (antwort)
        {
            var gelesen = Lesen(antwort.RootElement, verbrauch);
            return new StrukturierteAntwort(gelesen.Problem is null ? gelesen.Text : null, gelesen.Verbrauch, gelesen.Problem);
        }
    }

    /// <summary>
    /// <c>POST {endpoint}openai/v1/embeddings</c> with the embedding deployment, all texts in one request (the caller keeps a
    /// request small), the vectors shortened to <see cref="AssistentOptions.EmbeddingDimensionen"/> and made unit length here,
    /// because the documentation does not promise it for shortened vectors.
    /// </summary>
    public async Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (anfrage.Texte.Count == 0)
        {
            return new EinbettungsAntwort([], ModellVerbrauch.Keiner);
        }

        var body = new JsonObject
        {
            ["model"] = _options.EmbeddingDeployment,
            ["input"] = new JsonArray([.. anfrage.Texte.Select(text => (JsonNode?)JsonValue.Create(text))]),
            ["dimensions"] = _options.EmbeddingDimensionen,
            ["encoding_format"] = "float",
        };
        var (antwort, verbrauch, problem) = await SendAsync("embeddings", new Uri(_endpoint, "openai/v1/embeddings"), body, cancellationToken);
        if (antwort is null)
        {
            return new EinbettungsAntwort(null, verbrauch, problem);
        }

        using (antwort)
        {
            return EinbettungenLesen(antwort.RootElement, anfrage.Texte.Count, verbrauch);
        }
    }

    /// <summary>The vectors in the order of the texts (by <c>index</c>), unit length; a missing or empty one makes the whole answer unusable.</summary>
    internal static EinbettungsAntwort EinbettungenLesen(JsonElement antwort, int anzahl, ModellVerbrauch verbrauch)
    {
        var vektoren = new float[anzahl][];
        if (antwort.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var eintrag in data.EnumerateArray())
            {
                if (eintrag.TryGetProperty("index", out var index) && index.TryGetInt32(out var i) && i >= 0 && i < anzahl
                    && eintrag.TryGetProperty("embedding", out var embedding) && embedding.ValueKind == JsonValueKind.Array)
                {
                    vektoren[i] = Einheit([.. embedding.EnumerateArray().Select(zahl => zahl.GetSingle())]);
                }
            }
        }

        return vektoren.Any(vektor => vektor is null || vektor.Length == 0)
            ? EinbettungsAntwort.Failed(ModellProblem.NichtErreichbar) with { Verbrauch = verbrauch }
            : new EinbettungsAntwort(vektoren, verbrauch);
    }

    /// <summary>The vector scaled to length 1, so that the dot product is the cosine.</summary>
    internal static float[] Einheit(float[] vektor)
    {
        var laenge = Math.Sqrt(vektor.Sum(wert => (double)wert * wert));
        return laenge == 0 ? vektor : [.. vektor.Select(wert => (float)(wert / laenge))];
    }

    // --- Request -----------------------------------------------------------------------------------

    /// <summary>The conversation as items of the Responses API, in order.</summary>
    internal static JsonArray Eingabe(IReadOnlyList<ModellEintrag> verlauf)
    {
        var items = new JsonArray();
        foreach (var eintrag in verlauf)
        {
            items.Add(eintrag switch
            {
                ModellText { Rolle: ModellRolle.Person } text => Nachricht("user", text.Text),
                ModellText text => Nachricht("assistant", text.Text),
                ModellWerkzeugaufruf aufruf => new JsonObject
                {
                    ["type"] = "function_call",
                    ["call_id"] = aufruf.AufrufId,
                    ["name"] = aufruf.Name,
                    ["arguments"] = aufruf.Argumente,
                },
                ModellWerkzeugergebnis ergebnis => new JsonObject
                {
                    ["type"] = "function_call_output",
                    ["call_id"] = ergebnis.AufrufId,
                    ["output"] = ergebnis.Ergebnis,
                },
                ModellRohdaten roh => JsonNode.Parse(roh.Json),
                _ => throw new InvalidOperationException($"Unknown entry {eintrag.GetType().Name}."),
            });
        }

        return items;
    }

    private static JsonObject Nachricht(string rolle, string text) => new() { ["type"] = "message", ["role"] = rolle, ["content"] = text };

    private static JsonObject Werkzeug(ModellWerkzeug werkzeug) => new()
    {
        ["type"] = "function",
        ["name"] = werkzeug.Name,
        ["description"] = werkzeug.Beschreibung,
        ["parameters"] = JsonNode.Parse(werkzeug.ParameterSchema),

        // Not strict: optional parameters stay optional; the tools check every argument themselves.
        ["strict"] = false,
    };

    // --- Response ----------------------------------------------------------------------------------

    /// <summary>Text, calls and the items to hand back, from a response of the service.</summary>
    internal static ModellAntwort Lesen(JsonElement antwort, ModellVerbrauch verbrauch)
    {
        var status = Text(antwort, "status");
        if (status is "failed" or "cancelled")
        {
            return ModellAntwort.Failed(ModellProblem.NichtErreichbar, verbrauch);
        }

        if (status == "incomplete")
        {
            var grund = antwort.TryGetProperty("incomplete_details", out var details) && details.ValueKind == JsonValueKind.Object ? Text(details, "reason") : null;
            return ModellAntwort.Failed(grund == "content_filter" ? ModellProblem.Gefiltert : ModellProblem.ZuLang, verbrauch);
        }

        var aufrufe = new List<ModellWerkzeugaufruf>();
        var ausgabe = new List<ModellEintrag>();
        var text = new StringBuilder();
        if (antwort.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                // Everything the model gave in this turn goes back unchanged with the results, reasoning included.
                ausgabe.Add(new ModellRohdaten(item.GetRawText()));
                switch (Text(item, "type"))
                {
                    case "function_call" when Text(item, "call_id") is { } callId && Text(item, "name") is { } name:
                        aufrufe.Add(new ModellWerkzeugaufruf(callId, name, Text(item, "arguments") ?? "{}"));
                        break;
                    case "message" when item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array:
                        foreach (var part in content.EnumerateArray())
                        {
                            var teil = Text(part, "type") switch
                            {
                                "output_text" => Text(part, "text"),
                                "refusal" => Text(part, "refusal"),
                                _ => null,
                            };
                            if (!string.IsNullOrEmpty(teil))
                            {
                                text.Append(teil);
                            }
                        }

                        break;
                }
            }
        }

        return new ModellAntwort(text.Length > 0 ? text.ToString() : null, aufrufe, ausgabe, verbrauch);
    }

    /// <summary>The tokens of a response; zero where the service named none.</summary>
    internal static ModellVerbrauch Verbrauch(JsonElement antwort)
    {
        if (!antwort.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return ModellVerbrauch.Keiner;
        }

        // The Responses API counts input_tokens, the embeddings prompt_tokens.
        var eingabe = Zahl(usage, "input_tokens") is > 0 and var responses ? responses : Zahl(usage, "prompt_tokens");
        var gecacht = usage.TryGetProperty("input_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object ? Zahl(details, "cached_tokens") : 0;
        return new ModellVerbrauch(eingabe, Math.Min(gecacht, eingabe), Zahl(usage, "output_tokens"));
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Zahl(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var zahl) && zahl > 0 ? zahl : 0;

    // --- HTTP --------------------------------------------------------------------------------------

    private async Task<(JsonDocument? Antwort, ModellVerbrauch Verbrauch, ModellProblem? Problem)> SendAsync(string art, Uri adresse, JsonObject body, CancellationToken cancellationToken, TimeSpan? zeitlimit = null)
    {
        var watch = Stopwatch.StartNew();
        var json = body.ToJsonString();
        using var zeit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        zeit.CancelAfter(zeitlimit is { } eigenes && eigenes > TimeSpan.Zero ? eigenes : _options.Timeout);
        try
        {
            for (var versuch = 1; ; versuch++)
            {
                var token = await _credential.GetTokenAsync(new TokenRequestContext([_options.Scope]), zeit.Token);
                using var request = new HttpRequestMessage(HttpMethod.Post, adresse)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
                using var response = await _http.SendAsync(request, zeit.Token);
                var requestId = RequestId(response);
                if (response.IsSuccessStatusCode)
                {
                    var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(zeit.Token), cancellationToken: zeit.Token);
                    var verbrauch = Verbrauch(document.RootElement);
                    LogAnswered(_logger, art, (int)response.StatusCode, requestId, Text(document.RootElement, "status") ?? "-", verbrauch.Eingabe, verbrauch.GecachteEingabe, verbrauch.Ausgabe, watch.ElapsedMilliseconds);
                    return (document, verbrauch, null);
                }

                // Not accepted: nothing ran and nothing is charged, so one more try is safe.
                if (versuch == 1 && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && RetryAfter(response) is { } warten)
                {
                    LogRetry(_logger, art, (int)response.StatusCode, requestId, (long)warten.TotalMilliseconds);
                    await Task.Delay(warten, zeit.Token);
                    continue;
                }

                var (code, param) = await ErrorAsync(response, zeit.Token);
                LogRefused(_logger, art, (int)response.StatusCode, code ?? "-", param ?? "-", requestId, watch.ElapsedMilliseconds);
                return (null, ModellVerbrauch.Keiner, Problem(response.StatusCode, code));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogTimedOut(_logger, art, watch.ElapsedMilliseconds);
            return (null, ModellVerbrauch.Keiner, ModellProblem.NichtErreichbar);
        }
        catch (HttpRequestException exception)
        {
            LogUnreachable(_logger, art, exception.HttpRequestError.ToString());
            return (null, ModellVerbrauch.Keiner, ModellProblem.NichtErreichbar);
        }
        catch (JsonException)
        {
            LogMalformed(_logger, art);
            return (null, ModellVerbrauch.Keiner, ModellProblem.NichtErreichbar);
        }
        catch (AuthenticationFailedException)
        {
            LogSignInFailed(_logger, art);
            return (null, ModellVerbrauch.Keiner, ModellProblem.Abgelehnt);
        }
    }

    /// <summary>What a refusal means for the person: a passing fault, too many requests, filtered content, or a matter for the administrator.</summary>
    internal static ModellProblem Problem(HttpStatusCode status, string? code)
    {
        if ((code ?? string.Empty).Contains("content_filter", StringComparison.OrdinalIgnoreCase))
        {
            return ModellProblem.Gefiltert;
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return ModellProblem.Ausgelastet;
        }

        return (int)status >= 500 || status == HttpStatusCode.RequestTimeout ? ModellProblem.NichtErreichbar : ModellProblem.Abgelehnt;
    }

    /// <summary>The wait the service names for a refused request (<c>retry-after-ms</c>, else <c>Retry-After</c>); null beyond ten seconds.</summary>
    internal static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var warten = response.Headers.TryGetValues("retry-after-ms", out var ms) && double.TryParse(ms.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var millis)
            ? TimeSpan.FromMilliseconds(millis)
            : response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2);
        return warten <= TimeSpan.FromSeconds(10) ? (warten < TimeSpan.Zero ? TimeSpan.Zero : warten) : null;
    }

    private static string RequestId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("apim-request-id", out var ids) ? ids.FirstOrDefault() ?? "-"
        : response.Headers.TryGetValues("x-request-id", out var other) ? other.FirstOrDefault() ?? "-"
        : "-";

    /// <summary>Code and parameter of a refusal; its message is never read, it may quote the request.</summary>
    private static async Task<(string? Code, string? Param)> ErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var code = Text(error, "code");
            var inner = error.TryGetProperty("inner_error", out var i) && i.ValueKind == JsonValueKind.Object ? Text(i, "code") : null;
            var param = Text(error, "param");
            return (inner is null ? code : $"{code}/{inner}", param is { Length: > 80 } ? param[..80] : param);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistent model call ({Kind}) answered {Status}, request {RequestId}, outcome {Outcome}, tokens in {Input} (cached {Cached}) out {Output}, {ElapsedMs} ms.")]
    private static partial void LogAnswered(ILogger logger, string kind, int status, string requestId, string outcome, int input, int cached, int output, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistent model call ({Kind}) refused with {Status}, request {RequestId}; trying once more after {WaitMs} ms.")]
    private static partial void LogRetry(ILogger logger, string kind, int status, string requestId, long waitMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistent model call ({Kind}) refused with status {Status}, code {Code}, parameter {Param}, request {RequestId}, after {ElapsedMs} ms.")]
    private static partial void LogRefused(ILogger logger, string kind, int status, string code, string param, string requestId, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistent model call ({Kind}) timed out after {ElapsedMs} ms.")]
    private static partial void LogTimedOut(ILogger logger, string kind, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistent model not reachable ({Kind}, {Error}).")]
    private static partial void LogUnreachable(ILogger logger, string kind, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistent model call ({Kind}): the service answered with malformed JSON.")]
    private static partial void LogMalformed(ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sign-in to the Assistent model failed ({Kind}).")]
    private static partial void LogSignInFailed(ILogger logger, string kind);
}
