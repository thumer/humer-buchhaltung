using System.Net;
using System.Text;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;
using static HumerBuchhaltung.Infrastructure.Tests.Postfach.PostfachTestHttp;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The Gmail API as its reference describes it, against a recorded stand-in: only <c>GET</c>, the access only to
/// <c>gmail.googleapis.com</c>, labels as folders, the oldest mail first, attachments by their part and fetched within the
/// cap, refusals turned into problems with Google's code. Every value is invented.
/// </summary>
[TestClass]
public sealed class GmailPostfachTests
{
    private const string Token = "zugriff-gmail-beispiel";
    private const string Mailtext = "Geheimer Mailtext";
    private static readonly PostfachZugriff Zugriff = new(Token);
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 erfundene Rechnung");

    /// <summary>A mail as <c>messages.get?format=full</c> hands it out, with an attachment whose ID changes with every call.</summary>
    private static string Mail(string attachmentId) => $$"""
        {
          "id": "mail-1",
          "threadId": "faden-1",
          "snippet": "{{Mailtext}}",
          "internalDate": "1772435730000",
          "payload": {
            "partId": "",
            "mimeType": "multipart/mixed",
            "filename": "",
            "headers": [
              { "name": "From", "value": "Sonnig Lieferant <Rechnung@Lieferant.example.invalid>" },
              { "name": "subject", "value": "Ihre Rechnung 2026-17" }
            ],
            "body": { "size": 0 },
            "parts": [
              {
                "partId": "0", "mimeType": "multipart/alternative", "filename": "", "headers": [], "body": { "size": 0 },
                "parts": [
                  { "partId": "0.0", "mimeType": "text/plain", "filename": "", "headers": [], "body": { "size": 17, "data": "R2VoZWltZXIgTWFpbHRleHQ" } },
                  { "partId": "0.1", "mimeType": "text/html", "filename": "", "headers": [], "body": { "size": 30, "data": "PHA-R2VoZWltZXIgTWFpbHRleHQ8L3A-" } }
                ]
              },
              {
                "partId": "1", "mimeType": "application/pdf", "filename": "Rechnung 2026-17.pdf",
                "headers": [ { "name": "Content-Disposition", "value": "attachment; filename=\"Rechnung 2026-17.pdf\"" } ],
                "body": { "attachmentId": "{{attachmentId}}", "size": {{Pdf.Length}} }
              },
              {
                "partId": "2", "mimeType": "image/png", "filename": "logo.png",
                "headers": [ { "name": "Content-ID", "value": "<logo@example.invalid>" } ],
                "body": { "size": 4, "data": "AQIDBA" }
              },
              {
                "partId": "3", "mimeType": "image/jpeg", "filename": "beleg.jpg",
                "headers": [ { "name": "Content-ID", "value": "<foto@example.invalid>" }, { "name": "Content-Disposition", "value": "attachment" } ],
                "body": { "size": 3, "data": "_-_-" }
              },
              {
                "partId": "4", "mimeType": "image/gif", "filename": "zeichen.gif",
                "headers": [ { "name": "content-disposition", "value": " Inline; filename=zeichen.gif" } ],
                "body": { "size": 2, "data": "AAA" }
              },
              {
                "partId": "5", "mimeType": "message/rfc822", "filename": "Weitergeleitet.eml", "headers": [],
                "body": { "attachmentId": "eml-{{attachmentId}}", "size": 900 }
              }
            ]
          }
        }
        """;

    private static GmailPostfach Create(AufzeichnenderDienst dienst, ListLogger<GmailPostfach>? logger = null, TimeSpan? timeout = null) =>
        new(new EinClient(dienst), Optionen(timeout), logger ?? new ListLogger<GmailPostfach>());

    [TestMethod]
    public async Task Konto_ReadsTheAddress_AndIdentifiesItInLowerCase()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "emailAddress": "Belege.Ablage@example.invalid", "messagesTotal": 12, "threadsTotal": 9, "historyId": "77" }"""));

        var konto = await Create(dienst).KontoAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual(new PostfachKonto("belege.ablage@example.invalid", "Belege.Ablage@example.invalid"), konto.Wert);
        Assert.AreEqual("https://gmail.googleapis.com/gmail/v1/users/me/profile", dienst.Anfragen.Single().Roh);
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task Ordner_AreTheInboxAndTheOwnLabels()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""
            {
              "labels": [
                { "id": "SENT", "name": "SENT", "type": "system" },
                { "id": "INBOX", "name": "INBOX", "type": "system" },
                { "id": "Label_12", "name": "Belege/Vermittlung", "type": "user" },
                { "id": "Label_11", "name": "Belege/Sonnenstrom", "type": "user" },
                { "id": "CATEGORY_PROMOTIONS", "name": "CATEGORY_PROMOTIONS", "type": "system" }
              ]
            }
            """));

        var ordner = await Create(dienst).OrdnerAsync(Zugriff, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { new PostfachOrdnerEintrag("INBOX", "Posteingang"), new PostfachOrdnerEintrag("Label_11", "Belege/Sonnenstrom"), new PostfachOrdnerEintrag("Label_12", "Belege/Vermittlung") },
            ordner.Wert!.ToArray());
        Assert.AreEqual("https://gmail.googleapis.com/gmail/v1/users/me/labels", dienst.Anfragen.Single().Roh);
    }

    [TestMethod]
    public async Task Nachrichten_SearchesTheLabelSinceTheDay_PagesAndHandsTheOldestFirst()
    {
        var dienst = new AufzeichnenderDienst(request => Abfrage(request.RequestUri!).ContainsKey("pageToken")
            ? Json("""{ "messages": [ { "id": "mail-2", "threadId": "t" }, { "id": "mail-1", "threadId": "t" } ], "resultSizeEstimate": 2 }""")
            : Json("""{ "messages": [ { "id": "mail-4", "threadId": "t" }, { "id": "mail-3", "threadId": "t" } ], "nextPageToken": "seite/2+", "resultSizeEstimate": 4 }"""));
        var ab = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.FromHours(1));

        var nachrichten = await Create(dienst).NachrichtenAsync(Zugriff, "Label_11", ab, 10, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "mail-1", "mail-2", "mail-3", "mail-4" }, nachrichten.Wert!.ToArray());
        var erste = dienst.Anfragen[0].Abfrage();
        Assert.AreEqual("/gmail/v1/users/me/messages", dienst.Anfragen[0].Adresse.AbsolutePath);
        Assert.AreEqual("Label_11", erste["labelIds"]);
        Assert.AreEqual($"after:{ab.ToUnixTimeSeconds() - 1}", erste["q"], "Seconds since 1970, one earlier so the second itself counts.");
        Assert.AreEqual("10", erste["maxResults"]);
        Assert.AreEqual("seite/2+", dienst.Anfragen[1].Abfrage()["pageToken"]);
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task Nachrichten_StopsAtTheLimit()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""{ "messages": [ { "id": "mail-9" }, { "id": "mail-8" }, { "id": "mail-7" } ], "nextPageToken": "weiter" }"""));

        var nachrichten = await Create(dienst).NachrichtenAsync(Zugriff, "INBOX", DateTimeOffset.UnixEpoch, 2, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "mail-8", "mail-9" }, nachrichten.Wert!.ToArray());
        Assert.HasCount(1, dienst.Anfragen);
        Assert.AreEqual("2", dienst.Anfragen[0].Abfrage()["maxResults"]);
    }

    [TestMethod]
    public async Task Nachricht_ReadsTimeSenderSubject_AndTheAttachedParts()
    {
        var dienst = new AufzeichnenderDienst(_ => Json(Mail("aid-1")));

        var nachricht = (await Create(dienst).NachrichtAsync(Zugriff, "mail-1", CancellationToken.None)).Wert!;

        Assert.AreEqual("mail-1", nachricht.Kennung);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeMilliseconds(1772435730000), nachricht.EmpfangenAm);
        Assert.AreEqual("Rechnung@Lieferant.example.invalid", nachricht.Absender);
        Assert.AreEqual("Ihre Rechnung 2026-17", nachricht.Betreff);
        CollectionAssert.AreEqual(
            new[]
            {
                new PostfachAnhangEintrag("1", "Rechnung 2026-17.pdf", "application/pdf", Pdf.Length, false, true),
                new PostfachAnhangEintrag("2", "logo.png", "image/png", 4, true, true),
                new PostfachAnhangEintrag("3", "beleg.jpg", "image/jpeg", 3, false, true),
                new PostfachAnhangEintrag("4", "zeichen.gif", "image/gif", 2, true, true),
                new PostfachAnhangEintrag("5", "Weitergeleitet.eml", "message/rfc822", 900, false, false),
            },
            nachricht.Anhaenge.ToArray(),
            "Identified by the part, since Gmail's attachmentId changes; the text parts are no attachments.");
        Assert.AreEqual("https://gmail.googleapis.com/gmail/v1/users/me/messages/mail-1?format=full", dienst.Anfragen.Single().Roh);
    }

    [TestMethod]
    public void Absender_TakesTheAddressOfTheHeader_OrTheHeaderAsItIs()
    {
        Assert.AreEqual("a@example.invalid", GmailPostfach.Absender("\"Nachname, Vorname\" <a@example.invalid>"));
        Assert.AreEqual("b@example.invalid", GmailPostfach.Absender("b@example.invalid"));
        Assert.AreEqual("kein Absender", GmailPostfach.Absender("kein Absender"));
        Assert.IsNull(GmailPostfach.Absender("  "));
    }

    [TestMethod]
    public async Task AnhangOeffnen_LooksTheAttachmentUpAgain_AndDecodesIt()
    {
        var aufrufe = 0;
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath.Contains("/attachments/", StringComparison.Ordinal)
            ? Json($$"""{ "attachmentId": "egal", "size": {{Pdf.Length}}, "data": "{{Convert.ToBase64String(Pdf).Replace('+', '-').Replace('/', '_')}}" }""")
            : Json(Mail($"aid-{Interlocked.Increment(ref aufrufe)}")));
        var postfach = Create(dienst);
        await postfach.NachrichtAsync(Zugriff, "mail-1", CancellationToken.None);

        var antwort = await postfach.AnhangOeffnenAsync(Zugriff, "mail-1", "1", 1000, CancellationToken.None);

        Assert.AreEqual(0, antwort.Wert!.Position, "Handed out at its start.");
        using var kopie = new MemoryStream();
        await antwort.Wert!.CopyToAsync(kopie);
        CollectionAssert.AreEqual(Pdf, kopie.ToArray());
        Assert.AreEqual("https://gmail.googleapis.com/gmail/v1/users/me/messages/mail-1/attachments/aid-2", dienst.Anfragen[^1].Roh, "The attachmentId of the latest look at the mail.");
        AllesGet(dienst);
    }

    [TestMethod]
    public async Task AnhangOeffnen_SmallPartWithItsData_NeedsNoSecondCall()
    {
        var dienst = new AufzeichnenderDienst(_ => Json(Mail("aid-1")));

        var antwort = await Create(dienst).AnhangOeffnenAsync(Zugriff, "mail-1", "2", 1000, CancellationToken.None);

        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, ((MemoryStream)antwort.Wert!).ToArray());
        Assert.HasCount(1, dienst.Anfragen);
    }

    [TestMethod]
    public async Task AnhangOeffnen_WholeMailIsTheFile_IsFoundByTheRootPart()
    {
        var dienst = new AufzeichnenderDienst(_ => Json("""
            { "id": "mail-2", "internalDate": "1772435730000",
              "payload": { "partId": "", "mimeType": "application/pdf", "filename": "scan.pdf", "headers": [], "body": { "size": 3, "data": "JVBE" } } }
            """));
        var postfach = Create(dienst);

        var nachricht = (await postfach.NachrichtAsync(Zugriff, "mail-2", CancellationToken.None)).Wert!;
        var antwort = await postfach.AnhangOeffnenAsync(Zugriff, "mail-2", nachricht.Anhaenge.Single().Kennung, 1000, CancellationToken.None);

        Assert.AreEqual(GmailPostfach.WurzelTeil, nachricht.Anhaenge.Single().Kennung);
        CollectionAssert.AreEqual("%PD"u8.ToArray(), ((MemoryStream)antwort.Wert!).ToArray());
    }

    [TestMethod]
    public async Task AnhangOeffnen_LargerThanTheCap_IsRefused_BeforeOrWhileReading()
    {
        var angegeben = new AufzeichnenderDienst(_ => Json(Mail("aid-1")));
        var gelesen = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath.Contains("/attachments/", StringComparison.Ordinal)
            ? Json($$"""{ "size": 5, "data": "{{new string('A', 4000)}}" }""")
            : Json(Mail("aid-1")));

        var vorher = await Create(angegeben).AnhangOeffnenAsync(Zugriff, "mail-1", "1", Pdf.Length - 1, CancellationToken.None);
        var dabei = await Create(gelesen).AnhangOeffnenAsync(Zugriff, "mail-1", "1", 1000, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Abgelehnt, "too_large"), (vorher.Problem!.Value, vorher.Fehlercode));
        Assert.HasCount(1, angegeben.Anfragen, "The size the mail states is enough to refuse.");
        Assert.AreEqual((PostfachProblem.Abgelehnt, "too_large"), (dabei.Problem!.Value, dabei.Fehlercode));
    }

    [TestMethod]
    public async Task AnhangOeffnen_UnknownPart_IsNotFound()
    {
        var dienst = new AufzeichnenderDienst(_ => Json(Mail("aid-1")));

        var antwort = await Create(dienst).AnhangOeffnenAsync(Zugriff, "mail-1", "0.0", 1000, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, antwort.Problem, "A text part is no attachment.");
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Unauthorized, """{"error":{"code":401,"message":"Ihre Rechnung","status":"UNAUTHENTICATED"}}""", PostfachProblem.AnmeldungUngueltig, "UNAUTHENTICATED")]
    [DataRow(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"Ihre Rechnung","errors":[{"domain":"global","reason":"notFound","message":"Ihre Rechnung"}],"status":"NOT_FOUND"}}""", PostfachProblem.NichtGefunden, "NOT_FOUND")]
    [DataRow(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"Ihre Rechnung","errors":[{"domain":"global","reason":"notFound"}]}}""", PostfachProblem.NichtGefunden, "notFound")]
    [DataRow(HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"User Rate Limit Exceeded","errors":[{"domain":"usageLimits","reason":"userRateLimitExceeded"}]}}""", PostfachProblem.Voruebergehend, "userRateLimitExceeded")]
    [DataRow(HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"Rate Limit Exceeded","errors":[{"domain":"usageLimits","reason":"rateLimitExceeded"}],"status":"PERMISSION_DENIED"}}""", PostfachProblem.Voruebergehend, "PERMISSION_DENIED")]
    [DataRow(HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"Ihre Rechnung","status":"PERMISSION_DENIED","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"ACCESS_TOKEN_SCOPE_INSUFFICIENT"}]}}""", PostfachProblem.Abgelehnt, "PERMISSION_DENIED")]
    [DataRow(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"Too many","status":"RESOURCE_EXHAUSTED"}}""", PostfachProblem.Voruebergehend, "RESOURCE_EXHAUSTED")]
    [DataRow(HttpStatusCode.InternalServerError, "Ihre Rechnung von belege@example.invalid", PostfachProblem.Voruebergehend, "500")]
    [DataRow(HttpStatusCode.BadRequest, """{"error":{"code":400,"message":"Ihre Rechnung von belege@example.invalid"}}""", PostfachProblem.Abgelehnt, "400")]
    public async Task Refusals_BecomeProblems_WithTheCodeOnly(HttpStatusCode status, string body, PostfachProblem erwartet, string code)
    {
        var dienst = new AufzeichnenderDienst(_ => Json(body, status));
        var logger = new ListLogger<GmailPostfach>();

        var antwort = await Create(dienst, logger).NachrichtAsync(Zugriff, "mail-1", CancellationToken.None);

        Assert.AreEqual(erwartet, antwort.Problem);
        Assert.AreEqual(code, antwort.Fehlercode);
        logger.EnthaeltNichts("Ihre Rechnung", "belege@example.invalid", Token);
    }

    [TestMethod]
    public async Task Redirect_IsNotFollowed()
    {
        var dienst = new AufzeichnenderDienst(_ => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://evil.example.invalid/") } });

        var antwort = await Create(dienst).KontoAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Abgelehnt, "307"), (antwort.Problem!.Value, antwort.Fehlercode));
        Assert.HasCount(1, dienst.Anfragen);
    }

    [TestMethod]
    public async Task TooSlow_IsPassing_AndCancellationIsHonoured()
    {
        var dienst = new AufzeichnenderDienst((_, token) => NieAsync(token));
        using var abbruch = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var langsam = await Create(dienst, timeout: TimeSpan.FromMilliseconds(100)).OrdnerAsync(Zugriff, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Voruebergehend, "timeout"), (langsam.Problem!.Value, langsam.Fehlercode));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Create(dienst).AnhangOeffnenAsync(Zugriff, "mail-1", "1", 1000, abbruch.Token));
    }

    [TestMethod]
    public async Task Log_CarriesNoContent()
    {
        var dienst = new AufzeichnenderDienst(request => request.RequestUri!.AbsolutePath switch
        {
            "/gmail/v1/users/me/profile" => Json("""{ "emailAddress": "belege@example.invalid" }"""),
            "/gmail/v1/users/me/labels" => Json("""{ "labels": [ { "id": "Label_11", "name": "Ordner Sonnenstrom", "type": "user" } ] }"""),
            _ when request.RequestUri.AbsolutePath.Contains("/attachments/", StringComparison.Ordinal) => Json("""{ "data": "JVBE" }"""),
            _ => Json(Mail("aid-1")),
        });
        var logger = new ListLogger<GmailPostfach>();
        var postfach = Create(dienst, logger);

        await postfach.KontoAsync(Zugriff, CancellationToken.None);
        await postfach.OrdnerAsync(Zugriff, CancellationToken.None);
        await postfach.NachrichtAsync(Zugriff, "mail-1", CancellationToken.None);
        await (await postfach.AnhangOeffnenAsync(Zugriff, "mail-1", "1", 1000, CancellationToken.None)).Wert!.DisposeAsync();

        Assert.IsNotEmpty(logger.Zeilen);
        logger.EnthaeltNichts(Token, "belege@example.invalid", "Ordner Sonnenstrom", "Ihre Rechnung", "Lieferant", "Rechnung 2026-17.pdf", Mailtext, "Label_11", "gmail.googleapis.com");
        AllesGet(dienst);
    }

    /// <summary>Every call reads, and the access goes only to the Gmail API over https.</summary>
    private static void AllesGet(AufzeichnenderDienst dienst)
    {
        foreach (var anfrage in dienst.Anfragen)
        {
            Assert.AreEqual("GET", anfrage.Methode, "The application only reads.");
            Assert.AreEqual(("https", "gmail.googleapis.com"), (anfrage.Adresse.Scheme, anfrage.Adresse.Host));
            Assert.AreEqual($"Bearer {Token}", anfrage.Authorization);
            Assert.IsNull(anfrage.Prefer);
        }
    }
}
