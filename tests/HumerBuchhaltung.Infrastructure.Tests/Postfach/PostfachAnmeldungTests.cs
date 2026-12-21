using System.Collections.Concurrent;
using System.Net;
using HumerBuchhaltung.Application;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.Extensions.Options;
using static HumerBuchhaltung.Infrastructure.Tests.Postfach.PostfachTestHttp;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The sign-in at Microsoft and Google as their documentation describes the authorization code flow with PKCE, against a
/// recorded stand-in of both: what the browser is sent to, the one-time and bound state, the code exchange, the renewal
/// (once under concurrency, Microsoft's new refresh token at most once a day), forgetting with Google's revocation, and
/// that nothing secret reaches the log. Every value is invented.
/// </summary>
[TestClass]
public sealed class PostfachAnmeldungTests
{
    private const string Code = "code-vom-anbieter-beispiel";
    private const string Zugriff1 = "zugriff-eins-beispiel";
    private const string Zugriff2 = "zugriff-zwei-beispiel";
    private const string Auffrischen1 = "auffrischen-eins-beispiel";
    private const string Auffrischen2 = "auffrischen-zwei-beispiel";
    private const string MicrosoftSecret = "client-geheimnis-microsoft";
    private const string GoogleSecret = "client-geheimnis-google";
    private const string Konto = "postfach.inhaber@example.invalid";
    private const string Rueckkehr = "https://buchhaltung.example.invalid/verwaltung/postfach/verbunden";

    private static readonly Guid Administrator = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid AndererAdministrator = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid Verbindung = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

    [TestMethod]
    public async Task Beginnen_Microsoft_SendsTheBrowserToTheAuthorizeEndpoint_WithPkce()
    {
        var umgebung = new Umgebung();

        var beginn = await umgebung.Anmeldung.BeginnenAsync(PostfachAnbieter.Microsoft, Administrator, CancellationToken.None);

        var adresse = new Uri(beginn.Wert!.Adresse);
        Assert.AreEqual("https://login.microsoftonline.com/consumers/oauth2/v2.0/authorize", adresse.GetLeftPart(UriPartial.Path));
        var abfrage = Abfrage(adresse);
        Assert.AreEqual("11111111-2222-3333-4444-555555555555", abfrage["client_id"]);
        Assert.AreEqual("code", abfrage["response_type"]);
        Assert.AreEqual(Rueckkehr, abfrage["redirect_uri"]);
        Assert.AreEqual("fragment", abfrage["response_mode"], "The code never reaches a server log.");
        Assert.AreEqual("offline_access Mail.Read User.Read", abfrage["scope"]);
        Assert.AreEqual("S256", abfrage["code_challenge_method"]);
        Assert.AreEqual("select_account", abfrage["prompt"]);
        Assert.AreEqual(43, abfrage["state"].Length, "32 random bytes.");
        Assert.AreEqual(43, abfrage["code_challenge"].Length);
        Assert.HasCount(9, abfrage);
        Assert.IsEmpty(umgebung.Dienst.Anfragen, "Starting asks nobody.");
    }

    [TestMethod]
    public async Task Beginnen_Google_AsksForOfflineAccessWithConsent()
    {
        var umgebung = new Umgebung();

        var beginn = await umgebung.Anmeldung.BeginnenAsync(PostfachAnbieter.Google, Administrator, CancellationToken.None);

        var adresse = new Uri(beginn.Wert!.Adresse);
        Assert.AreEqual("https://accounts.google.com/o/oauth2/v2/auth", adresse.GetLeftPart(UriPartial.Path));
        var abfrage = Abfrage(adresse);
        Assert.AreEqual("beispiel-client.apps.googleusercontent.com", abfrage["client_id"]);
        Assert.AreEqual("code", abfrage["response_type"]);
        Assert.AreEqual(Rueckkehr, abfrage["redirect_uri"]);
        Assert.AreEqual("fragment", abfrage["response_mode"]);
        Assert.AreEqual("https://www.googleapis.com/auth/gmail.readonly", abfrage["scope"]);
        Assert.AreEqual("offline", abfrage["access_type"]);
        Assert.AreEqual("consent", abfrage["prompt"], "Without consent Google hands out the refresh token only the first time.");
        Assert.AreEqual("S256", abfrage["code_challenge_method"]);
        Assert.HasCount(10, abfrage);
    }

    [TestMethod]
    [DataRow(PostfachAnbieter.Microsoft, "fragment")]
    [DataRow(PostfachAnbieter.Microsoft, "query")]
    [DataRow(PostfachAnbieter.Google, "fragment")]
    [DataRow(PostfachAnbieter.Google, "query")]
    public async Task Beginnen_ResponseMode_FollowsTheSettingOfTheProvider(PostfachAnbieter anbieter, string modus)
    {
        var umgebung = new Umgebung(optionen =>
        {
            optionen.Microsoft.ResponseMode = anbieter == PostfachAnbieter.Microsoft ? modus : "fragment";
            optionen.Google.ResponseMode = anbieter == PostfachAnbieter.Google ? modus : "fragment";
        });

        var beginn = await umgebung.Anmeldung.BeginnenAsync(anbieter, Administrator, CancellationToken.None);

        Assert.AreEqual(modus, Abfrage(new Uri(beginn.Wert!.Adresse))["response_mode"]);
        Assert.IsEmpty(umgebung.Optionen.Fehler());
    }

    [TestMethod]
    [DataRow("form_post")]
    [DataRow("")]
    [DataRow("Fragment")]
    public void Optionen_ResponseModeOtherThanFragmentOrQuery_IsRefused(string modus)
    {
        var optionen = Optionen().Value;
        optionen.Microsoft.ResponseMode = modus;
        optionen.Google.ResponseMode = modus;

        CollectionAssert.AreEquivalent(
            new[] { "Postfach:Microsoft:ResponseMode must be fragment or query.", "Postfach:Google:ResponseMode must be fragment or query." },
            optionen.Fehler().ToArray());
    }

    [TestMethod]
    public async Task Beginnen_PublicAddressWithTrailingSlashOrPath_GivesOneReturnAddress()
    {
        var mitPfad = new Umgebung(publicUrl: "https://buchhaltung.example.invalid/app/");

        var beginn = await mitPfad.Anmeldung.BeginnenAsync(PostfachAnbieter.Microsoft, Administrator, CancellationToken.None);

        Assert.AreEqual("https://buchhaltung.example.invalid/app/verwaltung/postfach/verbunden", Abfrage(new Uri(beginn.Wert!.Adresse))["redirect_uri"]);
    }

    [TestMethod]
    public async Task Eingerichtet_NamesTheProvidersWithAClient_AStoreAndAPublicAddress()
    {
        var beide = new Umgebung();
        var nurMicrosoft = new Umgebung(optionen => optionen.Google.ClientId = " ");
        var ohneSpeicher = new Umgebung(speicher: new NichtEingerichteterGeheimnisspeicher());
        var ohneAdresse = new Umgebung(publicUrl: null);

        CollectionAssert.AreEqual(new[] { PostfachAnbieter.Microsoft, PostfachAnbieter.Google }, beide.Anmeldung.Eingerichtet.ToArray());
        CollectionAssert.AreEqual(new[] { PostfachAnbieter.Microsoft }, nurMicrosoft.Anmeldung.Eingerichtet.ToArray());
        Assert.IsEmpty(ohneSpeicher.Anmeldung.Eingerichtet);
        Assert.IsEmpty(ohneAdresse.Anmeldung.Eingerichtet);
        var beginn = await nurMicrosoft.Anmeldung.BeginnenAsync(PostfachAnbieter.Google, Administrator, CancellationToken.None);
        Assert.AreEqual(PostfachProblem.NichtEingerichtet, beginn.Problem);
    }

    [TestMethod]
    public async Task Abschliessen_Microsoft_ExchangesTheCodeWithTheVerifier_AndAsksWhoseMailboxItIs()
    {
        var umgebung = new Umgebung();
        var (state, challenge) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachAnbieter.Microsoft, abschluss.Wert!.Anbieter);
        Assert.AreEqual(new PostfachKonto("konto-ms-1", Konto), abschluss.Wert.Konto);
        var tausch = umgebung.Dienst.Anfragen[0];
        Assert.AreEqual(("POST", "https://login.microsoftonline.com/consumers/oauth2/v2.0/token"), (tausch.Methode, tausch.Roh));
        Assert.IsNull(tausch.Authorization);
        var felder = tausch.Formular();
        Assert.AreEqual("11111111-2222-3333-4444-555555555555", felder["client_id"]);
        Assert.AreEqual(MicrosoftSecret, felder["client_secret"], "Read from the secret store.");
        Assert.AreEqual("authorization_code", felder["grant_type"]);
        Assert.AreEqual(Code, felder["code"]);
        Assert.AreEqual(Rueckkehr, felder["redirect_uri"]);
        Assert.AreEqual(challenge, PostfachAnmeldung.Challenge(felder["code_verifier"]), "The verifier belongs to the challenge the browser carried.");
        Assert.AreEqual("offline_access Mail.Read User.Read", felder["scope"]);
        Assert.HasCount(1, umgebung.Dienst.Anfragen);
        CollectionAssert.AreEqual(new[] { Zugriff1 }, umgebung.Microsoft.Zugriffe.ToArray(), "Asked whose mailbox it is with the access just handed out.");
        Assert.IsEmpty(umgebung.Geheimnisse.Werte.Keys.Where(name => name.StartsWith("postfach-token-", StringComparison.Ordinal)), "Nothing is stored before it is taken over.");
    }

    [TestMethod]
    public async Task Abschliessen_Google_ExchangesAtGoogle_AndAsksTheGmailProfile()
    {
        var umgebung = new Umgebung();
        var (state, challenge) = await umgebung.BeginnenAsync(PostfachAnbieter.Google);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(new PostfachKonto("postfach.inhaber@example.invalid", Konto), abschluss.Wert!.Konto);
        var tausch = umgebung.Dienst.Anfragen[0];
        Assert.AreEqual(("POST", "https://oauth2.googleapis.com/token"), (tausch.Methode, tausch.Roh));
        var felder = tausch.Formular();
        Assert.AreEqual(GoogleSecret, felder["client_secret"]);
        Assert.AreEqual(challenge, PostfachAnmeldung.Challenge(felder["code_verifier"]));
        Assert.IsFalse(felder.ContainsKey("scope"));
        CollectionAssert.AreEqual(new[] { Zugriff1 }, umgebung.Google.Zugriffe.ToArray());
        Assert.IsEmpty(umgebung.Microsoft.Zugriffe);
    }

    [TestMethod]
    public async Task Abschliessen_StateIsUsedOnce()
    {
        var umgebung = new Umgebung();
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);
        await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);
        var anfragen = umgebung.Dienst.Anfragen.Count;

        var zweites = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, zweites.Problem);
        Assert.HasCount(anfragen, umgebung.Dienst.Anfragen, "Nothing is exchanged a second time.");
    }

    [TestMethod]
    public async Task Abschliessen_AfterTenMinutes_IsNotFound()
    {
        var umgebung = new Umgebung();
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);
        umgebung.Zeit.Weiter(TimeSpan.FromMinutes(10));

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, abschluss.Problem);
        Assert.IsEmpty(umgebung.Dienst.Anfragen);
    }

    [TestMethod]
    public async Task Abschliessen_ByAnotherAdministrator_IsNotFound_AndDoesNotUseItUp()
    {
        var umgebung = new Umgebung();
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);

        var fremd = await umgebung.Anmeldung.AbschliessenAsync(state, Code, AndererAdministrator, CancellationToken.None);
        var eigen = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, fremd.Problem);
        Assert.IsTrue(eigen.Ok);
    }

    [TestMethod]
    [DataRow("unbekannt")]
    [DataRow("")]
    public async Task Abschliessen_UnknownState_IsNotFound(string state)
    {
        var umgebung = new Umgebung();
        await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, abschluss.Problem);
        Assert.IsEmpty(umgebung.Dienst.Anfragen);
    }

    [TestMethod]
    public async Task Abschliessen_KeepsABoundedNumberOfStartedSignIns_DroppingTheOldest()
    {
        var umgebung = new Umgebung();
        var (aeltester, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);
        for (var i = 0; i < PostfachAnmeldung.MaxOffen; i++)
        {
            umgebung.Zeit.Weiter(TimeSpan.FromSeconds(1));
            await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);
        }

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(aeltester, Code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, abschluss.Problem);
    }

    [TestMethod]
    public async Task Abschliessen_WithoutRefreshToken_IsRefused()
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json($$"""{ "access_token": "{{Zugriff1}}", "token_type": "Bearer", "expires_in": 3599 }""") };
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Google);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.Abgelehnt, "no_refresh_token"), (abschluss.Problem!.Value, abschluss.Fehlercode));
        Assert.IsEmpty(umgebung.Google.Zugriffe, "Without lasting access nobody asks whose mailbox it is.");
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"AADSTS70000: code-vom-anbieter-beispiel abgelaufen"}""", PostfachProblem.AnmeldungUngueltig, "invalid_grant")]
    [DataRow(HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"client-geheimnis-microsoft falsch"}""", PostfachProblem.Abgelehnt, "invalid_client")]
    [DataRow(HttpStatusCode.ServiceUnavailable, "", PostfachProblem.Voruebergehend, "503")]
    public async Task Abschliessen_Refused_BecomesAProblem(HttpStatusCode status, string body, PostfachProblem erwartet, string code)
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json(body, status) };
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual((erwartet, code), (abschluss.Problem!.Value, abschluss.Fehlercode));
        umgebung.KeinGeheimnisImProtokoll();
    }

    [TestMethod]
    public async Task Abschliessen_WithoutClientSecret_IsNotSetUp()
    {
        var umgebung = new Umgebung();
        umgebung.Geheimnisse.Werte.TryRemove(PostfachGeheimnisse.MicrosoftClientSecret, out _);
        var (state, _) = await umgebung.BeginnenAsync(PostfachAnbieter.Microsoft);

        var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.NichtEingerichtet, "no_client_secret"), (abschluss.Problem!.Value, abschluss.Fehlercode));
        Assert.IsEmpty(umgebung.Dienst.Anfragen);
    }

    [TestMethod]
    public async Task Uebernehmen_StoresTheRefreshToken_AndTheAccessHoldsWithoutRenewal()
    {
        var umgebung = new Umgebung();
        var anmeldungId = await umgebung.AbgeschlossenAsync(PostfachAnbieter.Microsoft);
        var anfragen = umgebung.Dienst.Anfragen.Count;

        var problem = await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Verbindung, CancellationToken.None);
        var zugriff = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.IsNull(problem);
        Assert.AreEqual(Auffrischen1, umgebung.Geheimnisse.Werte[PostfachGeheimnisse.Token(Verbindung)].Wert);
        Assert.AreEqual(Zugriff1, zugriff.Wert!.Token);
        Assert.HasCount(anfragen, umgebung.Dienst.Anfragen, "The access of the sign-in is used while it holds.");
        Assert.AreEqual(PostfachProblem.NichtGefunden, await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Guid.NewGuid(), CancellationToken.None), "Taken over once.");
    }

    [TestMethod]
    public async Task Uebernehmen_UnknownOrAfterFiveMinutes_IsNotFound()
    {
        var umgebung = new Umgebung();
        var anmeldungId = await umgebung.AbgeschlossenAsync(PostfachAnbieter.Microsoft);
        umgebung.Zeit.Weiter(TimeSpan.FromMinutes(5));

        Assert.AreEqual(PostfachProblem.NichtGefunden, await umgebung.Anmeldung.UebernehmenAsync(Guid.NewGuid(), Verbindung, CancellationToken.None));
        Assert.AreEqual(PostfachProblem.NichtGefunden, await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Verbindung, CancellationToken.None));
        Assert.IsFalse(umgebung.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(Verbindung)));
    }

    [TestMethod]
    public async Task Uebernehmen_StoreFails_IsPassing_AndCanBeTriedAgain()
    {
        var umgebung = new Umgebung();
        var anmeldungId = await umgebung.AbgeschlossenAsync(PostfachAnbieter.Microsoft);
        umgebung.Geheimnisse.Fehler = "503";

        var erst = await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Verbindung, CancellationToken.None);
        umgebung.Geheimnisse.Fehler = null;
        var dann = await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Verbindung, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.Voruebergehend, erst);
        Assert.IsNull(dann);
    }

    [TestMethod]
    public async Task Uebernehmen_WithoutStore_IsNotSetUp()
    {
        var umgebung = new Umgebung();
        var anmeldungId = await umgebung.AbgeschlossenAsync(PostfachAnbieter.Microsoft);
        umgebung.Geheimnisse.Fehler = NichtEingerichteterGeheimnisspeicher.Code;

        Assert.AreEqual(PostfachProblem.NichtEingerichtet, await umgebung.Anmeldung.UebernehmenAsync(anmeldungId, Verbindung, CancellationToken.None));
    }

    [TestMethod]
    public async Task Zugriff_WithoutStoredToken_IsNoLongerValid()
    {
        var umgebung = new Umgebung();

        var zugriff = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.AnmeldungUngueltig, "no_token"), (zugriff.Problem!.Value, zugriff.Fehlercode));
        Assert.IsEmpty(umgebung.Dienst.Anfragen);
    }

    [TestMethod]
    public async Task Zugriff_RenewsOnce_WhileManyAskAtTheSameTime()
    {
        var freigabe = new TaskCompletionSource();
        var umgebung = new Umgebung();
        umgebung.TokenAntwortAsync = async (_, token) =>
        {
            await freigabe.Task.WaitAsync(token);
            return Json($$"""{ "access_token": "{{Zugriff2}}", "expires_in": 3600, "refresh_token": "{{Auffrischen2}}" }""");
        };
        umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt.AddHours(-1));

        var alle = Enumerable.Range(0, 10).Select(_ => umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None)).ToArray();
        await Task.Delay(100);
        freigabe.SetResult();
        var zugriffe = await Task.WhenAll(alle);

        Assert.IsTrue(zugriffe.All(zugriff => zugriff.Wert?.Token == Zugriff2));
        var erneuerung = umgebung.Dienst.Anfragen.Single();
        Assert.AreEqual(("POST", "https://login.microsoftonline.com/consumers/oauth2/v2.0/token"), (erneuerung.Methode, erneuerung.Roh));
        var felder = erneuerung.Formular();
        Assert.AreEqual(("refresh_token", Auffrischen1, MicrosoftSecret), (felder["grant_type"], felder["refresh_token"], felder["client_secret"]));
        Assert.AreEqual("offline_access Mail.Read User.Read", felder["scope"]);
    }

    [TestMethod]
    public async Task Zugriff_IsRenewed_OnceLessThanTwoMinutesRemain()
    {
        var umgebung = new Umgebung();
        umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt);
        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

        umgebung.Zeit.Weiter(TimeSpan.FromMinutes(57));
        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);
        umgebung.Zeit.Weiter(TimeSpan.FromSeconds(61));
        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

        Assert.HasCount(2, umgebung.Dienst.Anfragen, "Valid for an hour: renewed at first, and again with less than two minutes left.");
        Assert.AreEqual("https://oauth2.googleapis.com/token", umgebung.Dienst.Anfragen[1].Roh);
    }

    [TestMethod]
    [DataRow("invalid_grant")]
    [DataRow("interaction_required")]
    [DataRow("consent_required")]
    public async Task Zugriff_ConsentNoLongerHolds_IsNoLongerValid(string fehler)
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json($$"""{ "error": "{{fehler}}", "error_description": "{{Auffrischen1}} ungültig für {{Konto}}", "error_codes": [70000] }""", HttpStatusCode.BadRequest) };
        umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt);

        var zugriff = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.AreEqual((PostfachProblem.AnmeldungUngueltig, fehler), (zugriff.Problem!.Value, zugriff.Fehlercode));
        umgebung.KeinGeheimnisImProtokoll();
    }

    [TestMethod]
    [DataRow(HttpStatusCode.BadRequest, """{"error":"invalid_client"}""", PostfachProblem.Abgelehnt, "invalid_client")]
    [DataRow(HttpStatusCode.BadRequest, """{"error":"unauthorized_client"}""", PostfachProblem.Abgelehnt, "unauthorized_client")]
    [DataRow(HttpStatusCode.TooManyRequests, "", PostfachProblem.Voruebergehend, "429")]
    [DataRow(HttpStatusCode.BadGateway, "<html>Fehler</html>", PostfachProblem.Voruebergehend, "502")]
    [DataRow(HttpStatusCode.OK, """{"token_type":"Bearer"}""", PostfachProblem.Abgelehnt, "malformed")]
    public async Task Zugriff_OtherRefusals_BecomeProblems(HttpStatusCode status, string body, PostfachProblem erwartet, string code)
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json(body, status) };
        umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt);

        var zugriff = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

        Assert.AreEqual((erwartet, code), (zugriff.Problem!.Value, zugriff.Fehlercode));
    }

    [TestMethod]
    public async Task Zugriff_TooSlowOrNoNetworkOrStoreDown_IsPassing()
    {
        var langsam = new Umgebung(optionen => optionen.Timeout = TimeSpan.FromMilliseconds(100)) { TokenAntwortAsync = (_, token) => NieAsync(token) };
        var ohneNetz = new Umgebung { TokenAntwort = _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "weg") };
        var speicherWeg = new Umgebung();
        foreach (var umgebung in new[] { langsam, ohneNetz, speicherWeg })
        {
            umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt);
        }

        speicherWeg.Geheimnisse.Fehler = "Forbidden";

        Assert.AreEqual((PostfachProblem.Voruebergehend, "timeout"), Ergebnis(await langsam.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None)));
        Assert.AreEqual((PostfachProblem.Voruebergehend, "network"), Ergebnis(await ohneNetz.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None)));
        Assert.AreEqual((PostfachProblem.Voruebergehend, "Forbidden"), Ergebnis(await speicherWeg.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None)));
    }

    [TestMethod]
    public async Task Zugriff_Microsoft_ReplacesTheStoredRefreshTokenAtMostOnceADay()
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json($$"""{ "access_token": "{{Zugriff2}}", "expires_in": 3600, "refresh_token": "{{Auffrischen2}}" }""") };
        var name = PostfachGeheimnisse.Token(Verbindung);
        umgebung.Geheimnisse.Legen(name, Auffrischen1, umgebung.Zeit.Jetzt.AddHours(-23));

        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);
        var nachEinerErneuerung = umgebung.Geheimnisse.Werte[name].Wert;
        umgebung.Zeit.Weiter(TimeSpan.FromHours(1));
        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);
        umgebung.Zeit.Weiter(TimeSpan.FromHours(1));
        await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.AreEqual(Auffrischen1, nachEinerErneuerung, "Written 23 hours ago: stays.");
        Assert.AreEqual(Auffrischen2, umgebung.Geheimnisse.Werte[name].Wert, "A day old: replaced by the newer one.");
        Assert.AreEqual(1, umgebung.Geheimnisse.Schreibvorgaenge, "One new version within the day.");
        Assert.HasCount(3, umgebung.Dienst.Anfragen);
        Assert.AreEqual(Auffrischen1, umgebung.Dienst.Anfragen[1].Formular()["refresh_token"]);
        Assert.AreEqual(Auffrischen2, umgebung.Dienst.Anfragen[2].Formular()["refresh_token"], "The newer one is used from then on.");
    }

    [TestMethod]
    public async Task Zugriff_Google_KeepsTheStoredRefreshToken()
    {
        var umgebung = new Umgebung { TokenAntwort = _ => Json($$"""{ "access_token": "{{Zugriff2}}", "expires_in": 3599, "scope": "https://www.googleapis.com/auth/gmail.readonly", "token_type": "Bearer" }""") };
        umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt.AddDays(-30));

        var zugriff = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

        Assert.AreEqual(Zugriff2, zugriff.Wert!.Token);
        Assert.AreEqual(0, umgebung.Geheimnisse.Schreibvorgaenge);
        var felder = umgebung.Dienst.Anfragen.Single().Formular();
        Assert.AreEqual((GoogleSecret, "refresh_token"), (felder["client_secret"], felder["grant_type"]));
        Assert.IsFalse(felder.ContainsKey("scope"));
    }

    [TestMethod]
    public async Task Vergessen_Google_WithdrawsAtGoogle_AndRemovesTheToken()
    {
        var umgebung = new Umgebung();
        await umgebung.UebernommenAsync(PostfachAnbieter.Google);
        var vorher = umgebung.Dienst.Anfragen.Count;

        var problem = await umgebung.Anmeldung.VergessenAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

        Assert.IsNull(problem);
        var widerruf = umgebung.Dienst.Anfragen[vorher];
        Assert.AreEqual(("POST", "https://oauth2.googleapis.com/revoke"), (widerruf.Methode, widerruf.Roh));
        Assert.AreEqual(Auffrischen1, widerruf.Formular()["token"]);
        Assert.IsFalse(umgebung.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(Verbindung)));
        var danach = await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);
        Assert.AreEqual("no_token", danach.Fehlercode, "The access in memory is gone too.");
    }

    [TestMethod]
    public async Task Vergessen_Google_WithdrawalFails_StillRemoves()
    {
        var abgelehnt = new Umgebung { WiderrufAntwort = _ => Json("""{"error":"invalid_token"}""", HttpStatusCode.BadRequest) };
        var ohneNetz = new Umgebung { WiderrufAntwort = _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "weg") };
        foreach (var umgebung in new[] { abgelehnt, ohneNetz })
        {
            umgebung.Geheimnisse.Legen(PostfachGeheimnisse.Token(Verbindung), Auffrischen1, umgebung.Zeit.Jetzt);

            var problem = await umgebung.Anmeldung.VergessenAsync(Verbindung, PostfachAnbieter.Google, CancellationToken.None);

            Assert.IsNull(problem);
            Assert.IsFalse(umgebung.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(Verbindung)));
            Assert.HasCount(1, umgebung.Dienst.Anfragen);
        }
    }

    [TestMethod]
    public async Task Vergessen_Microsoft_OnlyRemoves()
    {
        var umgebung = new Umgebung();
        await umgebung.UebernommenAsync(PostfachAnbieter.Microsoft);
        var vorher = umgebung.Dienst.Anfragen.Count;

        var problem = await umgebung.Anmeldung.VergessenAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.IsNull(problem);
        Assert.HasCount(vorher, umgebung.Dienst.Anfragen, "Microsoft offers no revocation for an app.");
        Assert.IsFalse(umgebung.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(Verbindung)));
        Assert.AreEqual("no_token", (await umgebung.Anmeldung.ZugriffAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None)).Fehlercode);
    }

    [TestMethod]
    public async Task Vergessen_StoreDown_SaysSo_AndPretendsNothing()
    {
        var umgebung = new Umgebung();
        await umgebung.UebernommenAsync(PostfachAnbieter.Microsoft);
        umgebung.Geheimnisse.Fehler = "503";

        var problem = await umgebung.Anmeldung.VergessenAsync(Verbindung, PostfachAnbieter.Microsoft, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.Voruebergehend, problem);
        Assert.IsTrue(umgebung.Geheimnisse.Werte.ContainsKey(PostfachGeheimnisse.Token(Verbindung)));
    }

    [TestMethod]
    public async Task WholeFlow_SendsSecretsOnlyToTheFixedHosts_AndLogsNoneOfThem()
    {
        foreach (var anbieter in Enum.GetValues<PostfachAnbieter>())
        {
            var umgebung = new Umgebung { TokenAntwort = _ => Json($$"""{ "access_token": "{{Zugriff1}}", "expires_in": 60, "refresh_token": "{{Auffrischen1}}" }""") };
            var (state, _) = await umgebung.BeginnenAsync(anbieter);
            var abschluss = await umgebung.Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None);
            await umgebung.Anmeldung.UebernehmenAsync(abschluss.Wert!.AnmeldungId, Verbindung, CancellationToken.None);
            await umgebung.Anmeldung.ZugriffAsync(Verbindung, anbieter, CancellationToken.None);
            await umgebung.Anmeldung.VergessenAsync(Verbindung, anbieter, CancellationToken.None);

            Assert.IsNotEmpty(umgebung.Dienst.Anfragen);
            foreach (var anfrage in umgebung.Dienst.Anfragen)
            {
                // Only the token endpoints (and Google's revocation) are asked, each over https at its fixed host.
                var host = anbieter == PostfachAnbieter.Microsoft ? "login.microsoftonline.com" : "oauth2.googleapis.com";
                Assert.AreEqual(("POST", "https", host), (anfrage.Methode, anfrage.Adresse.Scheme, anfrage.Adresse.Host));
                Assert.IsNull(anfrage.Authorization);
            }

            Assert.IsNotEmpty(umgebung.Logger.Zeilen);
            umgebung.KeinGeheimnisImProtokoll(state);
        }
    }

    private static (PostfachProblem?, string?) Ergebnis<T>(PostfachAntwort<T> antwort) => (antwort.Problem, antwort.Fehlercode);

    /// <summary>The sign-in with both providers set up, a secret store holding both client secrets, and both providers recorded.</summary>
    private sealed class Umgebung
    {
        public Umgebung(Action<PostfachOptions>? einstellen = null, IGeheimnisspeicher? speicher = null, string? publicUrl = "https://buchhaltung.example.invalid/")
        {
            Optionen = PostfachTestHttp.Optionen().Value;
            einstellen?.Invoke(Optionen);
            Geheimnisse = new TestGeheimnisspeicher(Zeit);
            Geheimnisse.Legen(PostfachGeheimnisse.MicrosoftClientSecret, MicrosoftSecret, Zeit.Jetzt);
            Geheimnisse.Legen(PostfachGeheimnisse.GoogleClientSecret, GoogleSecret, Zeit.Jetzt);
            Dienst = new AufzeichnenderDienst(AntwortAsync);
            var optionen = Options.Create(Optionen);
            Anmeldung = new PostfachAnmeldung(
                new EinClient(Dienst),
                speicher ?? Geheimnisse,
                [Microsoft, Google],
                optionen,
                Options.Create(new AppOptions { PublicUrl = publicUrl }),
                Zeit,
                Logger);
        }

        public PostfachOptions Optionen { get; }

        public StellbareZeit Zeit { get; } = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));

        public TestGeheimnisspeicher Geheimnisse { get; }

        public AufzeichnenderDienst Dienst { get; }

        public PostfachAnmeldung Anmeldung { get; }

        public ListLogger<PostfachAnmeldung> Logger { get; } = new();

        public KontoPostfach Microsoft { get; } = new(PostfachAnbieter.Microsoft, "konto-ms-1");

        public KontoPostfach Google { get; } = new(PostfachAnbieter.Google, Konto);

        /// <summary>The answer of both token endpoints; when not set, <see cref="TokenAntwortAsync"/>.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage>? TokenAntwort { get; init; }

        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> TokenAntwortAsync { get; set; } =
            (_, _) => Task.FromResult(Json($$"""{ "access_token": "{{Zugriff1}}", "token_type": "Bearer", "expires_in": 3600, "refresh_token": "{{Auffrischen1}}" }"""));

        public Func<HttpRequestMessage, HttpResponseMessage> WiderrufAntwort { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        public async Task<(string State, string Challenge)> BeginnenAsync(PostfachAnbieter anbieter)
        {
            var beginn = await Anmeldung.BeginnenAsync(anbieter, Administrator, CancellationToken.None);
            var abfrage = Abfrage(new Uri(beginn.Wert!.Adresse));
            return (abfrage["state"], abfrage["code_challenge"]);
        }

        public async Task<Guid> AbgeschlossenAsync(PostfachAnbieter anbieter)
        {
            var (state, _) = await BeginnenAsync(anbieter);
            return (await Anmeldung.AbschliessenAsync(state, Code, Administrator, CancellationToken.None)).Wert!.AnmeldungId;
        }

        public async Task UebernommenAsync(PostfachAnbieter anbieter) =>
            Assert.IsNull(await Anmeldung.UebernehmenAsync(await AbgeschlossenAsync(anbieter), Verbindung, CancellationToken.None));

        public void KeinGeheimnisImProtokoll(params string[] weitere)
        {
            string[] geheim = [Code, Zugriff1, Zugriff2, Auffrischen1, Auffrischen2, MicrosoftSecret, GoogleSecret, Konto, "abgelaufen", "falsch", .. weitere];
            Logger.EnthaeltNichts(geheim);
        }

        private Task<HttpResponseMessage> AntwortAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            (request.Method.Method, request.RequestUri!.AbsolutePath) switch
            {
                ("POST", "/revoke") => Task.FromResult(WiderrufAntwort(request)),
                ("POST", _) => TokenAntwort is { } antwort ? Task.FromResult(antwort(request)) : TokenAntwortAsync(request, cancellationToken),
                _ => Task.FromResult(Json("{}", HttpStatusCode.NotFound)),
            };
    }

    /// <summary>
    /// A mailbox that only says whose it is, and keeps the access it was asked with (the connectors have their own tests
    /// against the recorded providers).
    /// </summary>
    private sealed class KontoPostfach(PostfachAnbieter anbieter, string kennung) : IPostfach
    {
        private readonly ConcurrentQueue<string> _zugriffe = new();

        public PostfachAnbieter Anbieter => anbieter;

        /// <summary>The access of every call, in order.</summary>
        public IReadOnlyList<string> Zugriffe => [.. _zugriffe];

        public Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken)
        {
            _zugriffe.Enqueue(zugriff.Token);
            return Task.FromResult(new PostfachAntwort<PostfachKonto>(new PostfachKonto(kennung, Konto)));
        }

        public Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    /// <summary>A secret store whose time of writing a test sets, that counts writes of tokens and can be made to fail.</summary>
    private sealed class TestGeheimnisspeicher(TimeProvider time) : IGeheimnisspeicher
    {
        private int _schreibvorgaenge;

        public ConcurrentDictionary<string, Geheimnis> Werte { get; } = new();

        /// <summary>While set, every call fails with this code.</summary>
        public string? Fehler { get; set; }

        /// <summary>How often a token (not a client secret) was written.</summary>
        public int Schreibvorgaenge => _schreibvorgaenge;

        public bool IsAvailable => true;

        public void Legen(string name, string wert, DateTimeOffset geaendertAm) => Werte[name] = new Geheimnis(wert, geaendertAm);

        public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken)
        {
            Pruefen();
            return Task.FromResult(Werte.TryGetValue(name, out var geheimnis) ? geheimnis : null);
        }

        public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken)
        {
            Pruefen();
            Interlocked.Increment(ref _schreibvorgaenge);
            Werte[name] = new Geheimnis(wert, time.GetUtcNow());
            return Task.CompletedTask;
        }

        public Task EntfernenAsync(string name, CancellationToken cancellationToken)
        {
            Pruefen();
            Werte.TryRemove(name, out _);
            return Task.CompletedTask;
        }

        private void Pruefen()
        {
            if (Fehler is { } code)
            {
                throw new GeheimnisspeicherException(code);
            }
        }
    }
}
