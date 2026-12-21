using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text.Json;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// A Google mailbox through the Gmail API v1, read only: every call is a <c>GET</c> to
/// <c>https://gmail.googleapis.com/gmail/v1/users/me/…</c> with the delegated access of the sign-in (<c>gmail.readonly</c>).
/// </summary>
/// <remarks>
/// <para>
/// Folders are labels: the inbox and the labels a person made (Gmail writes nested labels as „Eltern/Kind“ into the name).
/// </para>
/// <para>
/// An attachment is identified by its <c>partId</c> within the mail: the <c>attachmentId</c> of Gmail is not documented as
/// stable between calls, so it is looked up again from the mail whenever the content is fetched. Of a mail only its time,
/// sender, subject and the structure of its parts are read; its text, its snippet and the content of text parts are not.
/// </para>
/// </remarks>
internal sealed class GmailPostfach : IPostfach
{
    public const string Host = "gmail.googleapis.com";

    /// <summary>The largest page of <c>messages.list</c>.</summary>
    public const int MaxSeite = 500;

    /// <summary>The folder for the inbox, a label every Gmail account has.</summary>
    public const string Posteingang = "INBOX";

    /// <summary>Stands for the mail itself when the whole mail is one attached file (its part has no <c>partId</c>).</summary>
    public const string WurzelTeil = "-";

    /// <summary>How deep the parts of a mail are walked; real mails nest a few levels.</summary>
    private const int MaxTeilTiefe = 20;

    /// <summary>The most parts of a mail looked at.</summary>
    private const int MaxTeile = 500;

    private const string Basis = "https://gmail.googleapis.com/gmail/v1/users/me";

    private readonly PostfachHttpAbruf _abruf;

    public GmailPostfach(IHttpClientFactory clients, IOptions<PostfachOptions> options, ILogger<GmailPostfach> logger)
    {
        _abruf = new PostfachHttpAbruf(clients, logger, PostfachAnbieter.Google, Host, options.Value.Timeout, Fehler);
    }

    public PostfachAnbieter Anbieter => PostfachAnbieter.Google;

    public async Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        var antwort = await _abruf.JsonAsync("account", Adresse("/profile"), zugriff, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<PostfachKonto>();
        }

        using (dokument)
        {
            return Leer(PostfachHttpAbruf.Text(dokument.RootElement, "emailAddress")) is { } adresse
                ? new PostfachAntwort<PostfachKonto>(new PostfachKonto(adresse.ToLowerInvariant(), adresse))
                : PostfachAntwort<PostfachKonto>.Failed(PostfachProblem.Abgelehnt, "malformed");
        }
    }

    public async Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        var antwort = await _abruf.JsonAsync("folders", Adresse("/labels"), zugriff, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<IReadOnlyList<PostfachOrdnerEintrag>>();
        }

        using (dokument)
        {
            var eigene = new List<PostfachOrdnerEintrag>();
            if (dokument.RootElement.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Array)
            {
                foreach (var label in labels.EnumerateArray())
                {
                    if (PostfachHttpAbruf.Text(label, "type") == "user"
                        && PostfachHttpAbruf.Text(label, "id") is { Length: > 0 } kennung)
                    {
                        eigene.Add(new PostfachOrdnerEintrag(kennung, Leer(PostfachHttpAbruf.Text(label, "name")) ?? kennung));
                    }
                }
            }

            return new PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>(
                [new PostfachOrdnerEintrag(Posteingang, "Posteingang"), .. eigene.OrderBy(ordner => ordner.Pfad, StringComparer.Ordinal).Take(GraphPostfach.MaxOrdner - 1)]);
        }
    }

    public async Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ordnerKennung);
        var kennungen = new List<string>();
        if (hoechstens <= 0)
        {
            return new PostfachAntwort<IReadOnlyList<string>>(kennungen);
        }

        // after: takes seconds since 1970; one second earlier, since Gmail does not say whether the second itself counts.
        var abfrage = $"/messages?labelIds={Uri.EscapeDataString(ordnerKennung)}"
            + $"&q={Uri.EscapeDataString($"after:{ab.ToUnixTimeSeconds() - 1}")}"
            + $"&maxResults={Math.Min(hoechstens, MaxSeite)}";
        string? seite = null;
        do
        {
            var antwort = await _abruf.JsonAsync("messages", Adresse(seite is null ? abfrage : $"{abfrage}&pageToken={Uri.EscapeDataString(seite)}"), zugriff, cancellationToken);
            if (antwort.Wert is not { } dokument)
            {
                return antwort.As<IReadOnlyList<string>>();
            }

            using (dokument)
            {
                var root = dokument.RootElement;
                if (root.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                {
                    foreach (var message in messages.EnumerateArray())
                    {
                        if (kennungen.Count < hoechstens && PostfachHttpAbruf.Text(message, "id") is { Length: > 0 } kennung)
                        {
                            kennungen.Add(kennung);
                        }
                    }
                }

                seite = kennungen.Count < hoechstens ? Leer(PostfachHttpAbruf.Text(root, "nextPageToken")) : null;
            }
        }
        while (seite is not null);

        // Gmail lists the newest first; the oldest come first here.
        kennungen.Reverse();
        return new PostfachAntwort<IReadOnlyList<string>>(kennungen);
    }

    public async Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        var antwort = await NachrichtLesenAsync(zugriff, nachrichtKennung, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<PostfachNachrichtInhalt>();
        }

        using (dokument)
        {
            var root = dokument.RootElement;
            if (PostfachHttpAbruf.Text(root, "id") is not { Length: > 0 } kennung
                || !long.TryParse(PostfachHttpAbruf.Text(root, "internalDate"), NumberStyles.None, CultureInfo.InvariantCulture, out var millisekunden)
                || !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
            {
                return PostfachAntwort<PostfachNachrichtInhalt>.Failed(PostfachProblem.Abgelehnt, "malformed");
            }

            var anhaenge = new List<PostfachAnhangEintrag>();
            foreach (var teil in Teile(payload))
            {
                if (Leer(PostfachHttpAbruf.Text(teil, "filename")) is { } dateiname)
                {
                    anhaenge.Add(Anhang(teil, dateiname));
                }
            }

            return new PostfachAntwort<PostfachNachrichtInhalt>(new PostfachNachrichtInhalt(
                kennung,
                DateTimeOffset.FromUnixTimeMilliseconds(millisekunden),
                Absender(Kopfzeile(payload, "From")),
                Leer(Kopfzeile(payload, "Subject")),
                anhaenge));
        }
    }

    public async Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        ArgumentException.ThrowIfNullOrWhiteSpace(anhangKennung);
        var antwort = await NachrichtLesenAsync(zugriff, nachrichtKennung, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<Stream>();
        }

        string? attachmentId;
        string? daten;
        using (dokument)
        {
            if (!dokument.RootElement.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object
                || Teile(payload).FirstOrDefault(teil => TeilKennung(teil) == anhangKennung && Leer(PostfachHttpAbruf.Text(teil, "filename")) is not null) is not { ValueKind: JsonValueKind.Object } teil)
            {
                return PostfachAntwort<Stream>.Failed(PostfachProblem.NichtGefunden, "part_not_found");
            }

            var body = teil.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object ? b : default;
            if (Groesse(body) > hoechstensBytes)
            {
                return PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large");
            }

            attachmentId = body.ValueKind == JsonValueKind.Object ? Leer(PostfachHttpAbruf.Text(body, "attachmentId")) : null;
            daten = attachmentId is null && body.ValueKind == JsonValueKind.Object ? PostfachHttpAbruf.Text(body, "data") : null;
        }

        if (attachmentId is not null)
        {
            // base64url makes four characters of three bytes; the cap of the answer follows from the cap of the file.
            var maxJson = Math.Min(PostfachHttpAbruf.MaxJsonBytes, (hoechstensBytes / 3 * 4) + 64 * 1024);
            var anhang = await _abruf.JsonAsync(
                "attachment",
                Adresse($"/messages/{PostfachHttpAbruf.Segment(nachrichtKennung)}/attachments/{PostfachHttpAbruf.Segment(attachmentId)}"),
                zugriff,
                cancellationToken,
                maxJson);
            if (anhang.Wert is not { } inhalt)
            {
                return anhang.As<Stream>();
            }

            using (inhalt)
            {
                daten = PostfachHttpAbruf.Text(inhalt.RootElement, "data");
            }
        }

        return Dekodieren(daten, hoechstensBytes);
    }

    /// <summary>The content of a part from its base64url text, within the cap; an empty part is an empty stream.</summary>
    internal static PostfachAntwort<Stream> Dekodieren(string? daten, long hoechstensBytes)
    {
        if (string.IsNullOrEmpty(daten))
        {
            return new PostfachAntwort<Stream>(new MemoryStream([], writable: false));
        }

        var text = daten.TrimEnd('=');
        if ((long)text.Length * 3 / 4 > hoechstensBytes)
        {
            return PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large");
        }

        try
        {
            var bytes = System.Buffers.Text.Base64Url.DecodeFromChars(text);
            return bytes.LongLength > hoechstensBytes
                ? PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large")
                : new PostfachAntwort<Stream>(new MemoryStream(bytes, writable: false));
        }
        catch (FormatException)
        {
            return PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "malformed");
        }
    }

    /// <summary>One attached part as the mail lists it.</summary>
    internal static PostfachAnhangEintrag Anhang(JsonElement teil, string dateiname)
    {
        var medientyp = Leer(PostfachHttpAbruf.Text(teil, "mimeType"));
        var body = teil.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object ? b : default;
        var disposition = Kopfzeile(teil, "Content-Disposition")?.TrimStart();
        var inline = disposition?.StartsWith("inline", StringComparison.OrdinalIgnoreCase) == true;
        var attachment = disposition?.StartsWith("attachment", StringComparison.OrdinalIgnoreCase) == true;

        // Shown inside the text: marked inline, or referenced by a Content-ID without being marked as an attachment.
        var eingebettet = inline || (Kopfzeile(teil, "Content-ID") is not null && !attachment);
        var istDatei = !string.Equals(medientyp, "message/rfc822", StringComparison.OrdinalIgnoreCase);
        return new PostfachAnhangEintrag(TeilKennung(teil), dateiname, medientyp, Groesse(body), eingebettet, istDatei);
    }

    /// <summary>The part and every part below it, depth first, within limits.</summary>
    private static IEnumerable<JsonElement> Teile(JsonElement payload)
    {
        var offen = new Stack<(JsonElement Teil, int Tiefe)>();
        offen.Push((payload, 0));
        var anzahl = 0;
        while (offen.Count > 0 && anzahl < MaxTeile)
        {
            var (teil, tiefe) = offen.Pop();
            anzahl++;
            yield return teil;
            if (tiefe < MaxTeilTiefe && teil.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
            {
                // Pushed in reverse, so the parts come out in the order of the mail.
                foreach (var kind in parts.EnumerateArray().Where(kind => kind.ValueKind == JsonValueKind.Object).Reverse())
                {
                    offen.Push((kind, tiefe + 1));
                }
            }
        }
    }

    private static string TeilKennung(JsonElement teil) => Leer(PostfachHttpAbruf.Text(teil, "partId")) ?? WurzelTeil;

    private static long Groesse(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes > 0 ? bytes : 0;

    /// <summary>The first header of that name (names are compared without case).</summary>
    private static string? Kopfzeile(JsonElement teil, string name)
    {
        if (!teil.TryGetProperty("headers", out var headers) || headers.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var header in headers.EnumerateArray())
        {
            if (string.Equals(PostfachHttpAbruf.Text(header, "name"), name, StringComparison.OrdinalIgnoreCase))
            {
                return PostfachHttpAbruf.Text(header, "value");
            }
        }

        return null;
    }

    /// <summary>The address of a <c>From</c> header („Name &lt;adresse&gt;“); the header as it is when it holds no readable address.</summary>
    internal static string? Absender(string? from) =>
        Leer(from) is not { } kopf ? null
        : MailAddress.TryCreate(kopf, out var adresse) ? adresse.Address
        : kopf;

    private Task<PostfachAntwort<JsonDocument>> NachrichtLesenAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken) =>
        _abruf.JsonAsync("message", Adresse($"/messages/{PostfachHttpAbruf.Segment(nachrichtKennung)}?format=full"), zugriff, cancellationToken);

    /// <summary>
    /// Google names its error in <c>error.status</c> (<c>NOT_FOUND</c>, <c>RESOURCE_EXHAUSTED</c>), Gmail's own samples
    /// only in <c>error.errors[].reason</c>; the first that is there is the code. A 403 for too many requests
    /// (<c>rateLimitExceeded</c>, <c>userRateLimitExceeded</c>) is passing.
    /// </summary>
    internal static (PostfachProblem Problem, string? Code) Fehler(HttpStatusCode status, JsonElement? error)
    {
        var grund = error is { } e ? Grund(e) : null;
        var problem = status == HttpStatusCode.Forbidden && grund is "rateLimitExceeded" or "userRateLimitExceeded"
            ? PostfachProblem.Voruebergehend
            : PostfachHttpAbruf.Problem(status);
        return (problem, (error is { } f ? PostfachHttpAbruf.Text(f, "status") : null) ?? grund);
    }

    /// <summary>The reason of an error: in <c>errors[]</c> (Gmail), else in the <c>details[]</c> of the newer form.</summary>
    private static string? Grund(JsonElement error)
    {
        foreach (var liste in new[] { "errors", "details" })
        {
            if (error.TryGetProperty(liste, out var eintraege) && eintraege.ValueKind == JsonValueKind.Array)
            {
                foreach (var eintrag in eintraege.EnumerateArray())
                {
                    if (PostfachHttpAbruf.Text(eintrag, "reason") is { Length: > 0 } grund)
                    {
                        return grund;
                    }
                }
            }
        }

        return null;
    }

    private static Uri Adresse(string pfadUndAbfrage) => new(Basis + pfadUndAbfrage, UriKind.Absolute);

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
