using System.Globalization;
using System.Net;
using System.Text.Json;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// A Microsoft mailbox (outlook.com, Microsoft 365) through Microsoft Graph v1.0, read only: every call is a <c>GET</c> to
/// <c>https://graph.microsoft.com/v1.0/me/…</c> with the delegated access of the sign-in. Never asks for the text of a mail.
/// </summary>
/// <remarks>
/// <para>
/// Every call carries <c>Prefer: IdType="ImmutableId"</c>: messages and attachments then keep their identifiers when a mail
/// is moved to another folder (the identifiers of folders are stable anyway). The header holds for the one request it is
/// sent with, so it goes with every one.
/// </para>
/// <para>
/// A paging link (<c>@odata.nextLink</c>) is followed only when it points to <c>https://graph.microsoft.com/v1.0/</c>.
/// </para>
/// </remarks>
internal sealed class GraphPostfach : IPostfach
{
    public const string Host = "graph.microsoft.com";

    /// <summary>How deep the folder tree is read: the top folders and three levels below.</summary>
    public const int MaxOrdnerTiefe = 4;

    /// <summary>The most folders listed; an administrator chooses from them.</summary>
    public const int MaxOrdner = 300;

    /// <summary>The largest page Graph hands out for messages.</summary>
    public const int MaxSeite = 1000;

    private const string Basis = "https://graph.microsoft.com/v1.0";
    private const string OrdnerFelder = "id,displayName,childFolderCount";

    private readonly PostfachHttpAbruf _abruf;

    public GraphPostfach(IHttpClientFactory clients, IOptions<PostfachOptions> options, ILogger<GraphPostfach> logger)
    {
        _abruf = new PostfachHttpAbruf(clients, logger, PostfachAnbieter.Microsoft, Host, options.Value.Timeout, Fehler, [("Prefer", "IdType=\"ImmutableId\"")]);
    }

    public PostfachAnbieter Anbieter => PostfachAnbieter.Microsoft;

    public async Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        var antwort = await _abruf.JsonAsync("account", Adresse("/me?$select=id,mail,userPrincipalName"), zugriff, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<PostfachKonto>();
        }

        using (dokument)
        {
            var root = dokument.RootElement;
            var kennung = PostfachHttpAbruf.Text(root, "id");

            // A personal account often has no „mail“; its address is then the user principal name.
            var adresse = Leer(PostfachHttpAbruf.Text(root, "mail")) ?? Leer(PostfachHttpAbruf.Text(root, "userPrincipalName"));
            return string.IsNullOrWhiteSpace(kennung) || adresse is null
                ? PostfachAntwort<PostfachKonto>.Failed(PostfachProblem.Abgelehnt, "malformed")
                : new PostfachAntwort<PostfachKonto>(new PostfachKonto(kennung, adresse));
        }
    }

    public async Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
    {
        var gefunden = new List<PostfachOrdnerEintrag>();
        var problem = await OrdnerLesenAsync(zugriff, Adresse($"/me/mailFolders?$top=100&$select={OrdnerFelder}"), null, 1, gefunden, cancellationToken);
        return problem ?? new PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>(gefunden);
    }

    /// <summary>The folders of one level (with all its pages), each followed by its subfolders down to <see cref="MaxOrdnerTiefe"/>.</summary>
    private async Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>?> OrdnerLesenAsync(
        PostfachZugriff zugriff,
        Uri adresse,
        string? elternPfad,
        int tiefe,
        List<PostfachOrdnerEintrag> gefunden,
        CancellationToken cancellationToken)
    {
        var ebene = new List<(string Kennung, string Pfad, int Unterordner)>();
        var problem = await SeitenLesenAsync("folders", adresse, zugriff, eintrag =>
        {
            if (PostfachHttpAbruf.Text(eintrag, "id") is { Length: > 0 } kennung)
            {
                var name = Leer(PostfachHttpAbruf.Text(eintrag, "displayName")) ?? kennung;
                var unterordner = eintrag.TryGetProperty("childFolderCount", out var anzahl) && anzahl.TryGetInt32(out var zahl) ? zahl : 0;
                ebene.Add((kennung, elternPfad is null ? name : $"{elternPfad}/{name}", unterordner));
            }

            return true;
        }, cancellationToken);
        if (problem is not null)
        {
            return problem.As<IReadOnlyList<PostfachOrdnerEintrag>>();
        }

        foreach (var (kennung, pfad, unterordner) in ebene)
        {
            if (gefunden.Count >= MaxOrdner)
            {
                break;
            }

            gefunden.Add(new PostfachOrdnerEintrag(kennung, pfad));
            if (unterordner > 0 && tiefe < MaxOrdnerTiefe)
            {
                var kinder = Adresse($"/me/mailFolders/{PostfachHttpAbruf.Segment(kennung)}/childFolders?$top=100&$select={OrdnerFelder}");
                if (await OrdnerLesenAsync(zugriff, kinder, pfad, tiefe + 1, gefunden, cancellationToken) is { } fehler)
                {
                    return fehler;
                }
            }
        }

        return null;
    }

    public async Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ordnerKennung);
        var kennungen = new List<string>();
        if (hoechstens <= 0)
        {
            return new PostfachAntwort<IReadOnlyList<string>>(kennungen);
        }

        // With $filter and $orderby together, the ordered property must come first in the filter; it is the only one here.
        var seit = ab.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var adresse = Adresse(
            $"/me/mailFolders/{PostfachHttpAbruf.Segment(ordnerKennung)}/messages"
            + $"?$filter={Uri.EscapeDataString($"receivedDateTime ge {seit}")}"
            + $"&$orderby={Uri.EscapeDataString("receivedDateTime asc")}"
            + $"&$select=id&$top={Math.Min(hoechstens, MaxSeite)}");
        var problem = await SeitenLesenAsync("messages", adresse, zugriff, eintrag =>
        {
            if (PostfachHttpAbruf.Text(eintrag, "id") is { Length: > 0 } kennung)
            {
                kennungen.Add(kennung);
            }

            return kennungen.Count < hoechstens;
        }, cancellationToken);
        return problem?.As<IReadOnlyList<string>>() ?? new PostfachAntwort<IReadOnlyList<string>>(kennungen);
    }

    public async Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        var nachricht = PostfachHttpAbruf.Segment(nachrichtKennung);
        var antwort = await _abruf.JsonAsync("message", Adresse($"/me/messages/{nachricht}?$select=id,receivedDateTime,from,subject,hasAttachments"), zugriff, cancellationToken);
        if (antwort.Wert is not { } dokument)
        {
            return antwort.As<PostfachNachrichtInhalt>();
        }

        string kennung;
        DateTimeOffset empfangenAm;
        string? absender;
        string? betreff;
        bool hatAnhaenge;
        using (dokument)
        {
            var root = dokument.RootElement;
            if (PostfachHttpAbruf.Text(root, "id") is not { Length: > 0 } gelesen
                || !DateTimeOffset.TryParse(PostfachHttpAbruf.Text(root, "receivedDateTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out empfangenAm))
            {
                return PostfachAntwort<PostfachNachrichtInhalt>.Failed(PostfachProblem.Abgelehnt, "malformed");
            }

            kennung = gelesen;
            absender = Absender(root);
            betreff = PostfachHttpAbruf.Text(root, "subject");
            hatAnhaenge = root.TryGetProperty("hasAttachments", out var anhaenge) && anhaenge.ValueKind == JsonValueKind.True;
        }

        var eintraege = new List<PostfachAnhangEintrag>();
        if (hatAnhaenge)
        {
            var problem = await SeitenLesenAsync("attachments", Adresse($"/me/messages/{nachricht}/attachments?$select=id,name,contentType,size,isInline"), zugriff, eintrag =>
            {
                if (Anhang(eintrag) is { } anhang)
                {
                    eintraege.Add(anhang);
                }

                return true;
            }, cancellationToken);
            if (problem is not null)
            {
                return problem.As<PostfachNachrichtInhalt>();
            }
        }

        return new PostfachAntwort<PostfachNachrichtInhalt>(new PostfachNachrichtInhalt(kennung, empfangenAm, absender, betreff, eintraege));
    }

    public Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        ArgumentException.ThrowIfNullOrWhiteSpace(anhangKennung);
        var adresse = Adresse($"/me/messages/{PostfachHttpAbruf.Segment(nachrichtKennung)}/attachments/{PostfachHttpAbruf.Segment(anhangKennung)}/$value");
        return _abruf.DateiAsync("attachment", adresse, zugriff, hoechstensBytes, cancellationToken);
    }

    /// <summary>
    /// One attachment of the list. Its kind comes from <c>@odata.type</c> (with or without the leading <c>#</c>); should
    /// Graph leave it out, the attachment counts as a file – the content is checked anyway, and an attached mail or a link
    /// does not pass that check.
    /// </summary>
    internal static PostfachAnhangEintrag? Anhang(JsonElement eintrag)
    {
        if (PostfachHttpAbruf.Text(eintrag, "id") is not { Length: > 0 } kennung)
        {
            return null;
        }

        var typ = PostfachHttpAbruf.Text(eintrag, "@odata.type")?.TrimStart('#');
        var istDatei = typ is null || string.Equals(typ, "microsoft.graph.fileAttachment", StringComparison.OrdinalIgnoreCase);
        var groesse = eintrag.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) && bytes > 0 ? bytes : 0;
        var eingebettet = eintrag.TryGetProperty("isInline", out var inline) && inline.ValueKind == JsonValueKind.True;
        return new PostfachAnhangEintrag(kennung, Leer(PostfachHttpAbruf.Text(eintrag, "name")), Leer(PostfachHttpAbruf.Text(eintrag, "contentType")), groesse, eingebettet, istDatei);
    }

    /// <summary>The address the mail came from, else the name it names.</summary>
    private static string? Absender(JsonElement message)
    {
        if (!message.TryGetProperty("from", out var from) || from.ValueKind != JsonValueKind.Object
            || !from.TryGetProperty("emailAddress", out var email) || email.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return Leer(PostfachHttpAbruf.Text(email, "address")) ?? Leer(PostfachHttpAbruf.Text(email, "name"));
    }

    /// <summary>
    /// Reads a list page by page: <paramref name="eintrag"/> gets every entry of <c>value</c> and says whether to go on.
    /// Null when done; else the problem of the page that failed.
    /// </summary>
    private async Task<PostfachAntwort<JsonDocument>?> SeitenLesenAsync(string operation, Uri adresse, PostfachZugriff zugriff, Func<JsonElement, bool> eintrag, CancellationToken cancellationToken)
    {
        Uri? naechste = adresse;
        while (naechste is not null)
        {
            var antwort = await _abruf.JsonAsync(operation, naechste, zugriff, cancellationToken);
            if (antwort.Wert is not { } dokument)
            {
                return antwort;
            }

            using (dokument)
            {
                var root = dokument.RootElement;
                if (!root.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
                {
                    return PostfachAntwort<JsonDocument>.Failed(PostfachProblem.Abgelehnt, "malformed");
                }

                foreach (var element in value.EnumerateArray())
                {
                    if (!eintrag(element))
                    {
                        return null;
                    }
                }

                naechste = null;
                if (PostfachHttpAbruf.Text(root, "@odata.nextLink") is { } link)
                {
                    // Followed as given (Graph asks not to take it apart), but only on the fixed host.
                    if (!Uri.TryCreate(link, UriKind.Absolute, out var weiter)
                        || !PostfachHttpAbruf.IstErlaubt(weiter, Host)
                        || !weiter.AbsolutePath.StartsWith("/v1.0/", StringComparison.Ordinal))
                    {
                        return PostfachAntwort<JsonDocument>.Failed(PostfachProblem.Abgelehnt, "foreign_next_link");
                    }

                    naechste = weiter;
                }
            }
        }

        return null;
    }

    /// <summary>Graph names its error in <c>error.code</c> (<c>ErrorItemNotFound</c>, <c>InvalidAuthenticationToken</c>).</summary>
    internal static (PostfachProblem Problem, string? Code) Fehler(HttpStatusCode status, JsonElement? error) =>
        (PostfachHttpAbruf.Problem(status), error is { } e ? PostfachHttpAbruf.Text(e, "code") : null);

    private static Uri Adresse(string pfadUndAbfrage) => new(Basis + pfadUndAbfrage, UriKind.Absolute);

    private static string? Leer(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
