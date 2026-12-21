using System.Net;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;
using static HumerBuchhaltung.Infrastructure.Tests.Postfach.PostfachTestHttp;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// Microsoft Graph as its documentation describes it, against a recorded stand-in: only <c>GET</c>, the access only to
/// <c>graph.microsoft.com</c>, immutable identifiers asked for on every call, paging only on the fixed host, refusals
/// turned into problems with the code of Graph and nothing of its message. Every value is invented.
/// </summary>
[TestClass]
public sealed class GraphPostfachTests
{
    private const string Token = "zugriff-graph-beispiel";
    private static readonly PostfachZugriff Zugriff = new(Token);

    private static GraphPostfach Create(AufzeichnenderDienst dienst, ListLogger<GraphPostfach>? logger = null, TimeSpan? timeout = null) =>
        new(new EinClient(dienst), Optionen(timeout), logger ?? new ListLogger<GraphPostfach>());

    [TestMethod]
    public async Task Konto_ReadsIdAndMail()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "id": "konto-7", "mail": "belege@example.invalid", "userPrincipalName": "anders@example.invalid" }"""));

        var konto = await Create(dienst).KontoAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual(new PostfachKonto("konto-7", "belege@example.invalid"), konto.Wert);
        var anfrage = dienst.Anfragen.Single();
        Assert.AreEqual("GET", anfrage.Methode);
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me?$select=id,mail,userPrincipalName", anfrage.Roh);
        Assert.AreEqual($"Bearer {Token}", anfrage.Authorization);
        Assert.AreEqual("IdType=\"ImmutableId\"", anfrage.Prefer, "Identifiers that survive moving a mail.");
    }

    [TestMethod]
    public async Task Konto_PersonalAccountWithoutMail_TakesTheUserPrincipalName()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "id": "konto-8", "mail": null, "userPrincipalName": "privat@example.invalid" }"""));

        var konto = await Create(dienst).KontoAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual(new PostfachKonto("konto-8", "privat@example.invalid"), konto.Wert);
    }

    [TestMethod]
    public async Task Ordner_WalksTheTree_WithPaths_FollowingPagesOnTheFixedHost()
    {
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath switch
        {
            "/v1.0/me/mailFolders" when request.RequestUri.Query.Contains("skiptoken", StringComparison.Ordinal) =>
                Json("""{ "value": [ { "id": "ordner-archiv", "displayName": "Archiv", "childFolderCount": 0 } ] }"""),
            "/v1.0/me/mailFolders" => Json("""
                {
                  "value": [ { "id": "ordner-ein", "displayName": "Posteingang", "childFolderCount": 1 } ],
                  "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/mailFolders?$top=100&$select=id,displayName,childFolderCount&$skiptoken=seite-2"
                }
                """),
            "/v1.0/me/mailFolders/ordner-ein/childFolders" => Json("""{ "value": [ { "id": "ordner-belege", "displayName": "Belege", "childFolderCount": 1 } ] }"""),
            "/v1.0/me/mailFolders/ordner-belege/childFolders" => Json("""{ "value": [ { "id": "ordner-sonne", "displayName": "Sonnenstrom", "childFolderCount": 0 } ] }"""),
            _ => Json("{}", HttpStatusCode.NotFound),
        });

        var ordner = await Create(dienst).OrdnerAsync(Zugriff, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { "Posteingang", "Posteingang/Belege", "Posteingang/Belege/Sonnenstrom", "Archiv" },
            ordner.Wert!.Select(eintrag => eintrag.Pfad).ToArray());
        Assert.AreEqual("ordner-sonne", ordner.Wert![2].Kennung);
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me/mailFolders?$top=100&$select=id,displayName,childFolderCount", dienst.Anfragen[0].Roh);
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me/mailFolders/ordner-ein/childFolders?$top=100&$select=id,displayName,childFolderCount", dienst.Anfragen[2].Roh);
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task Ordner_ReadsFourLevels_AndNoDeeper()
    {
        var ebene = 0;
        var dienst = new AufzeichnenderDienst(_ =>
        {
            // Every folder has one more below it, without end.
            var nummer = Interlocked.Increment(ref ebene);
            return Json($$"""{ "value": [ { "id": "ordner-{{nummer}}", "displayName": "Ebene{{nummer}}", "childFolderCount": 1 } ] }""");
        });

        var ordner = await Create(dienst).OrdnerAsync(Zugriff, CancellationToken.None);

        Assert.HasCount(GraphPostfach.MaxOrdnerTiefe, ordner.Wert!);
        Assert.AreEqual("Ebene1/Ebene2/Ebene3/Ebene4", ordner.Wert![^1].Pfad);
        Assert.HasCount(GraphPostfach.MaxOrdnerTiefe, dienst.Anfragen, "The fourth level is not asked for its subfolders.");
        Assert.EndsWith("/me/mailFolders/ordner-3/childFolders", dienst.Anfragen[^1].Adresse.AbsolutePath);
    }

    [TestMethod]
    [DataRow("https://evil.example.invalid/v1.0/me/mailFolders?$skiptoken=x")]
    [DataRow("http://graph.microsoft.com/v1.0/me/mailFolders?$skiptoken=x")]
    [DataRow("https://graph.microsoft.com:8443/v1.0/me/mailFolders?$skiptoken=x")]
    [DataRow("https://graph.microsoft.com/beta/me/mailFolders?$skiptoken=x")]
    [DataRow("https://graph.microsoft.com.example.invalid/v1.0/me/mailFolders")]
    public async Task Ordner_PagingLinkElsewhere_IsNotFollowed(string link)
    {
        var dienst = new AufzeichnenderDienst(_ => Json($$"""{ "value": [ { "id": "ordner-1", "displayName": "Posteingang", "childFolderCount": 0 } ], "@odata.nextLink": "{{link}}" }"""));

        var ordner = await Create(dienst).OrdnerAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.Abgelehnt, ordner.Problem);
        Assert.AreEqual("foreign_next_link", ordner.Fehlercode);
        Assert.HasCount(1, dienst.Anfragen, "The access never goes to the address an answer names.");
    }

    [TestMethod]
    public async Task Nachrichten_FiltersAndOrdersByReceivedTime_AndPagesUpToTheLimit()
    {
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.Query.Contains("skiptoken", StringComparison.Ordinal)
            ? Json("""{ "value": [ { "id": "mail-3" }, { "id": "mail-4" } ] }""")
            : Json("""
                {
                  "value": [ { "id": "mail-1" }, { "id": "mail-2" } ],
                  "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/mailFolders/ordner%2F1/messages?$skiptoken=seite-2"
                }
                """));

        var nachrichten = await Create(dienst).NachrichtenAsync(Zugriff, "ordner/1", new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(1)), 3, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "mail-1", "mail-2", "mail-3" }, nachrichten.Wert!.ToArray());
        var erste = dienst.Anfragen[0];
        Assert.AreEqual("/v1.0/me/mailFolders/ordner%2F1/messages", erste.Adresse.AbsolutePath, "The identifier is one escaped segment.");
        var abfrage = erste.Abfrage();
        Assert.AreEqual("receivedDateTime ge 2026-03-01T08:00:00Z", abfrage["$filter"], "In UTC, the ordered property first in the filter.");
        Assert.AreEqual("receivedDateTime asc", abfrage["$orderby"]);
        Assert.AreEqual("id", abfrage["$select"]);
        Assert.AreEqual("3", abfrage["$top"]);
        Assert.HasCount(2, dienst.Anfragen);
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task Nachrichten_StopsAtTheLimit_WithoutAskingForMorePages()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "value": [ { "id": "mail-1" }, { "id": "mail-2" } ], "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/mailFolders/o/messages?$skiptoken=2" }"""));

        var nachrichten = await Create(dienst).NachrichtenAsync(Zugriff, "o", DateTimeOffset.UnixEpoch, 2, CancellationToken.None);

        Assert.HasCount(2, nachrichten.Wert!);
        Assert.HasCount(1, dienst.Anfragen);
    }

    [TestMethod]
    public async Task Nachricht_ReadsTimeSenderSubject_AndTheKindsOfAttachments_NeverTheText()
    {
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath.EndsWith("/attachments", StringComparison.Ordinal)
            ? Json("""
                {
                  "value": [
                    { "@odata.type": "#microsoft.graph.fileAttachment", "id": "anhang-1", "name": "Rechnung 2026-17.pdf", "contentType": "application/pdf", "size": 48213, "isInline": false },
                    { "@odata.type": "#microsoft.graph.fileAttachment", "id": "anhang-2", "name": "logo.png", "contentType": "image/png", "size": 2048, "isInline": true },
                    { "@odata.type": "#microsoft.graph.itemAttachment", "id": "anhang-3", "name": "Weitergeleitet", "contentType": null, "size": 9000, "isInline": false },
                    { "@odata.type": "#microsoft.graph.referenceAttachment", "id": "anhang-4", "name": "Freigabe", "contentType": null, "size": 120, "isInline": false },
                    { "@odata.type": "microsoft.graph.fileAttachment", "id": "anhang-5", "name": "ohne-raute.pdf", "contentType": "application/pdf", "size": 10, "isInline": false },
                    { "id": "anhang-6", "name": "ohne-typ.pdf", "contentType": "application/pdf", "size": 11 }
                  ]
                }
                """)
            : Json("""
                {
                  "id": "mail-1",
                  "receivedDateTime": "2026-03-02T07:15:30Z",
                  "from": { "emailAddress": { "name": "Sonnig Lieferant", "address": "rechnung@lieferant.example.invalid" } },
                  "subject": "Ihre Rechnung 2026-17",
                  "hasAttachments": true
                }
                """));

        var nachricht = (await Create(dienst).NachrichtAsync(Zugriff, "mail-1", CancellationToken.None)).Wert!;

        Assert.AreEqual("mail-1", nachricht.Kennung);
        Assert.AreEqual(new DateTimeOffset(2026, 3, 2, 7, 15, 30, TimeSpan.Zero), nachricht.EmpfangenAm);
        Assert.AreEqual("rechnung@lieferant.example.invalid", nachricht.Absender);
        Assert.AreEqual("Ihre Rechnung 2026-17", nachricht.Betreff);
        CollectionAssert.AreEqual(
            new[]
            {
                new PostfachAnhangEintrag("anhang-1", "Rechnung 2026-17.pdf", "application/pdf", 48213, false, true),
                new PostfachAnhangEintrag("anhang-2", "logo.png", "image/png", 2048, true, true),
                new PostfachAnhangEintrag("anhang-3", "Weitergeleitet", null, 9000, false, false),
                new PostfachAnhangEintrag("anhang-4", "Freigabe", null, 120, false, false),
                new PostfachAnhangEintrag("anhang-5", "ohne-raute.pdf", "application/pdf", 10, false, true),
                new PostfachAnhangEintrag("anhang-6", "ohne-typ.pdf", "application/pdf", 11, false, true),
            },
            nachricht.Anhaenge.ToArray());
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me/messages/mail-1?$select=id,receivedDateTime,from,subject,hasAttachments", dienst.Anfragen[0].Roh, "Never the body.");
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me/messages/mail-1/attachments?$select=id,name,contentType,size,isInline", dienst.Anfragen[1].Roh, "Never the content in the list.");
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task Nachricht_WithoutAttachments_DoesNotListThem()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "id": "mail-2", "receivedDateTime": "2026-03-02T07:15:30Z", "subject": null, "hasAttachments": false }"""));

        var nachricht = (await Create(dienst).NachrichtAsync(Zugriff, "mail-2", CancellationToken.None)).Wert!;

        Assert.IsEmpty(nachricht.Anhaenge);
        Assert.IsNull(nachricht.Absender);
        Assert.IsNull(nachricht.Betreff);
        Assert.HasCount(1, dienst.Anfragen);
    }

    [TestMethod]
    public async Task AnhangOeffnen_ReadsTheRawContent_IntoASeekableStreamThatDeletesItsFile()
    {
        byte[] inhalt = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251))];
        var dienst = new AufzeichnenderDienst(_ => OhneLaenge(inhalt));

        var antwort = await Create(dienst).AnhangOeffnenAsync(Zugriff, "mail/1", "anhang+1=", 1_000_000, CancellationToken.None);

        var stream = antwort.Wert!;
        Assert.IsTrue(stream.CanSeek);
        Assert.AreEqual(0, stream.Position);
        using var kopie = new MemoryStream();
        await stream.CopyToAsync(kopie);
        CollectionAssert.AreEqual(inhalt, kopie.ToArray());
        var datei = ((FileStream)stream).Name;
        Assert.IsTrue(File.Exists(datei));
        await stream.DisposeAsync();
        Assert.IsFalse(File.Exists(datei), "The temporary file goes with the stream.");
        Assert.AreEqual("https://graph.microsoft.com/v1.0/me/messages/mail%2F1/attachments/anhang%2B1%3D/$value", dienst.Anfragen.Single().Roh);
        Assert.AreEqual("IdType=\"ImmutableId\"", dienst.Anfragen.Single().Prefer);
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task AnhangOeffnen_LongerThanTheCap_IsRefused_WithOrWithoutADeclaredLength()
    {
        var inhalt = new byte[1001];
        var ohneLaenge = new AufzeichnenderDienst(_ => OhneLaenge(inhalt));
        var mitLaenge = new AufzeichnenderDienst(_ => Bytes(inhalt));

        var gestreamt = await Create(ohneLaenge).AnhangOeffnenAsync(Zugriff, "mail-1", "anhang-1", 1000, CancellationToken.None);
        var angegeben = await Create(mitLaenge).AnhangOeffnenAsync(Zugriff, "mail-1", "anhang-1", 1000, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Abgelehnt, "too_large"), (gestreamt.Problem!.Value, gestreamt.Fehlercode));
        Assert.AreEqual((PostfachProblem.Abgelehnt, "too_large"), (angegeben.Problem!.Value, angegeben.Fehlercode));
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Unauthorized, """{"error":{"code":"InvalidAuthenticationToken","message":"Ihre Rechnung 2026-17 von belege@example.invalid"}}""", PostfachProblem.AnmeldungUngueltig, "InvalidAuthenticationToken")]
    [DataRow(HttpStatusCode.NotFound, """{"error":{"code":"ErrorItemNotFound","message":"Ihre Rechnung 2026-17","innerError":{"request-id":"r-1"}}}""", PostfachProblem.NichtGefunden, "ErrorItemNotFound")]
    [DataRow(HttpStatusCode.TooManyRequests, """{"error":{"code":"ApplicationThrottled","message":"Zu viele"}}""", PostfachProblem.Voruebergehend, "ApplicationThrottled")]
    [DataRow(HttpStatusCode.ServiceUnavailable, "", PostfachProblem.Voruebergehend, "503")]
    [DataRow(HttpStatusCode.InternalServerError, "<html>Rechnung von belege@example.invalid</html>", PostfachProblem.Voruebergehend, "500")]
    [DataRow(HttpStatusCode.Forbidden, """{"error":{"code":"ErrorAccessDenied","message":"belege@example.invalid"}}""", PostfachProblem.Abgelehnt, "ErrorAccessDenied")]
    [DataRow(HttpStatusCode.BadRequest, """{"error":{"code":"BadRequest","message":"Ihre Rechnung von belege@example.invalid"}}""", PostfachProblem.Abgelehnt, "BadRequest")]
    [DataRow(HttpStatusCode.MethodNotAllowed, """{"error":{"message":"Ihre Rechnung"}}""", PostfachProblem.Abgelehnt, "405")]
    public async Task Refusals_BecomeProblems_WithTheCodeOnly(HttpStatusCode status, string body, PostfachProblem erwartet, string code)
    {
        var dienst = new AufzeichnenderDienst(_ => Json(body, status));
        var logger = new ListLogger<GraphPostfach>();

        var antwort = await Create(dienst, logger).NachrichtAsync(Zugriff, "mail-1", CancellationToken.None);

        Assert.AreEqual(erwartet, antwort.Problem);
        Assert.AreEqual(code, antwort.Fehlercode);
        Assert.DoesNotContain(" ", antwort.Fehlercode!, "A code, never a message.");
        logger.EnthaeltNichts("Ihre Rechnung", "belege@example.invalid", Token);
    }

    [TestMethod]
    public async Task Redirect_IsNotFollowed()
    {
        var dienst = new AufzeichnenderDienst(_ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://evil.example.invalid/sammeln") } });

        var antwort = await Create(dienst).AnhangOeffnenAsync(Zugriff, "mail-1", "anhang-1", 1000, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Abgelehnt, "302"), (antwort.Problem!.Value, antwort.Fehlercode));
        Assert.HasCount(1, dienst.Anfragen);
    }

    [TestMethod]
    public async Task TooSlow_IsPassing()
    {
        var dienst = new AufzeichnenderDienst((_, token) => NieAsync(token));

        var antwort = await Create(dienst, timeout: TimeSpan.FromMilliseconds(100)).OrdnerAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Voruebergehend, "timeout"), (antwort.Problem!.Value, antwort.Fehlercode));
    }

    [TestMethod]
    public async Task NotReachable_IsPassing()
    {
        var dienst = new AufzeichnenderDienst(_ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "Kein Netz"));

        var antwort = await Create(dienst).KontoAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Voruebergehend, "network"), (antwort.Problem!.Value, antwort.Fehlercode));
    }

    [TestMethod]
    public async Task Cancellation_IsHonoured()
    {
        var dienst = new AufzeichnenderDienst((_, token) => NieAsync(token));
        using var abbruch = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAsync<OperationCanceledException>(() => Create(dienst).NachrichtenAsync(Zugriff, "o", DateTimeOffset.UnixEpoch, 10, abbruch.Token), "Cancelled by the caller is no answer of the provider.");
    }

    [TestMethod]
    public async Task Log_CarriesNoContent()
    {
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath switch
        {
            "/v1.0/me" => Json("""{ "id": "konto-7", "mail": "belege@example.invalid" }"""),
            "/v1.0/me/mailFolders" => Json("""{ "value": [ { "id": "ordner-geheim", "displayName": "Ordner Sonnenstrom", "childFolderCount": 0 } ] }"""),
            "/v1.0/me/messages/mail-1" => Json("""{ "id": "mail-1", "receivedDateTime": "2026-03-02T07:15:30Z", "from": { "emailAddress": { "address": "rechnung@lieferant.example.invalid" } }, "subject": "Betreff Rechnung", "hasAttachments": true }"""),
            "/v1.0/me/messages/mail-1/attachments" => Json("""{ "value": [ { "@odata.type": "#microsoft.graph.fileAttachment", "id": "anhang-1", "name": "Rechnung-Datei.pdf", "size": 3 } ] }"""),
            _ => Bytes([1, 2, 3]),
        });
        var logger = new ListLogger<GraphPostfach>();
        var postfach = Create(dienst, logger);

        await postfach.KontoAsync(Zugriff, CancellationToken.None);
        await postfach.OrdnerAsync(Zugriff, CancellationToken.None);
        await postfach.NachrichtAsync(Zugriff, "mail-1", CancellationToken.None);
        await (await postfach.AnhangOeffnenAsync(Zugriff, "mail-1", "anhang-1", 100, CancellationToken.None)).Wert!.DisposeAsync();

        Assert.IsNotEmpty(logger.Zeilen);
        logger.EnthaeltNichts(Token, "belege@example.invalid", "Ordner Sonnenstrom", "Betreff Rechnung", "rechnung@lieferant", "Rechnung-Datei", "ordner-geheim", "graph.microsoft.com");
        AllesGet(dienst);
    }

    /// <summary>Every call reads, and the access goes only to Graph over https.</summary>
    private static void AllesGet(AufzeichnenderDienst dienst)
    {
        foreach (var anfrage in dienst.Anfragen)
        {
            Assert.AreEqual("GET", anfrage.Methode, "The application only reads.");
            Assert.AreEqual(("https", "graph.microsoft.com"), (anfrage.Adresse.Scheme, anfrage.Adresse.Host));
            Assert.AreEqual($"Bearer {Token}", anfrage.Authorization);
            Assert.AreEqual("IdType=\"ImmutableId\"", anfrage.Prefer);
        }
    }
}
