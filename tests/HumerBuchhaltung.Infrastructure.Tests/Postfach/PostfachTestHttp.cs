using System.Collections.Concurrent;
using System.Net;
using System.Text;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>One request as the provider would have seen it.</summary>
internal sealed record AufgezeichneteAnfrage(string Methode, Uri Adresse, string? Authorization, string? Prefer, string Inhalt)
{
    /// <summary>The address as sent, with its escapes.</summary>
    public string Roh => Adresse.AbsoluteUri;

    /// <summary>The form fields of a <c>POST</c>.</summary>
    public IReadOnlyDictionary<string, string> Formular() =>
        Inhalt.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(feld => feld.Split('=', 2))
            .ToDictionary(feld => Uri.UnescapeDataString(feld[0].Replace('+', ' ')), feld => Uri.UnescapeDataString(feld[1].Replace('+', ' ')));

    /// <summary>The query parameters, unescaped.</summary>
    public IReadOnlyDictionary<string, string> Abfrage() => PostfachTestHttp.Abfrage(Adresse);
}

/// <summary>A recorded stand-in of a provider: every request is kept, the answer comes from the test.</summary>
internal sealed class AufzeichnenderDienst(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> antwort) : HttpMessageHandler
{
    private readonly ConcurrentQueue<AufgezeichneteAnfrage> _anfragen = new();

    public AufzeichnenderDienst(Func<HttpRequestMessage, HttpResponseMessage> antwort)
        : this((request, _) => Task.FromResult(antwort(request)))
    {
    }

    public IReadOnlyList<AufgezeichneteAnfrage> Anfragen => [.. _anfragen];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var inhalt = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        _anfragen.Enqueue(new AufgezeichneteAnfrage(
            request.Method.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("Prefer", out var prefer) ? string.Join(",", prefer) : null,
            inhalt));
        return await antwort(request, cancellationToken);
    }
}

/// <summary>Hands out clients over the recorded stand-in, the way the factory hands out the named client.</summary>
internal sealed class EinClient(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name)
    {
        Assert.AreEqual(PostfachHttpAbruf.ClientName, name, "The Postfachimport uses its own client without redirects.");
        return new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }
}

/// <summary>Keeps every log line with its exception, to see what an administrator would read.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public ConcurrentQueue<string> Zeilen { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Zeilen.Enqueue($"{formatter(state, exception)} {exception}");

    /// <summary>Fails when any line carries one of the values.</summary>
    public void EnthaeltNichts(params string[] geheim)
    {
        foreach (var zeile in Zeilen)
        {
            foreach (var wert in geheim)
            {
                Assert.DoesNotContain(wert, zeile, $"The log must not carry „{wert}“.");
            }
        }
    }
}

/// <summary>A clock the test moves.</summary>
internal sealed class StellbareZeit(DateTimeOffset jetzt) : TimeProvider
{
    public DateTimeOffset Jetzt { get; set; } = jetzt;

    public override DateTimeOffset GetUtcNow() => Jetzt;

    public void Weiter(TimeSpan dauer) => Jetzt += dauer;
}

internal static class PostfachTestHttp
{
    public static IOptions<PostfachOptions> Optionen(TimeSpan? timeout = null) => Options.Create(new PostfachOptions
    {
        Enabled = true,
        KeyVaultUri = "https://kv-beispiel.vault.azure.net/",
        Timeout = timeout ?? TimeSpan.FromSeconds(10),
        Microsoft = { ClientId = "11111111-2222-3333-4444-555555555555" },
        Google = { ClientId = "beispiel-client.apps.googleusercontent.com" },
    });

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(byte[] inhalt) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(inhalt) };

    /// <summary>The query parameters of an address, unescaped.</summary>
    public static IReadOnlyDictionary<string, string> Abfrage(Uri adresse) =>
        adresse.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(feld => feld.Split('=', 2))
            .ToDictionary(feld => Uri.UnescapeDataString(feld[0]), feld => feld.Length > 1 ? Uri.UnescapeDataString(feld[1]) : string.Empty);

    /// <summary>Waits until the caller gives up: a provider that never answers.</summary>
    public static async Task<HttpResponseMessage> NieAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("Not reached.");
    }

    /// <summary>A body of unknown length (no Content-Length), as a provider streams a file.</summary>
    public static HttpResponseMessage OhneLaenge(byte[] inhalt) =>
        new(HttpStatusCode.OK) { Content = new StreamContent(new OhneLaengeStream(inhalt)) };

    private sealed class OhneLaengeStream(byte[] inhalt) : MemoryStream(inhalt)
    {
        public override bool CanSeek => false;
    }
}
