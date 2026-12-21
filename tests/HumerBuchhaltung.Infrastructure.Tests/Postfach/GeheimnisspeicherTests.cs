using System.Net;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;
using static HumerBuchhaltung.Infrastructure.Tests.Postfach.PostfachTestHttp;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The secret stores: in memory (demo mode, tests), not set up, and Azure Key Vault against a recorded stand-in of the
/// vault – reading a missing secret, removing for good (delete, wait, purge), writing over a deleted one, and failures
/// as short codes without the message of the vault. Every value is invented.
/// </summary>
[TestClass]
public sealed class GeheimnisspeicherTests
{
    private const string Vault = "https://kv-beispiel.vault.azure.net/";
    private const string Name = "postfach-token-0123456789abcdef0123456789abcdef";
    private const string Wert = "auffrischen-beispiel";

    [TestMethod]
    public async Task Speicher_WritesReadsAndRemoves_WithTheTimeOfWriting()
    {
        var zeit = new StellbareZeit(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
        var speicher = new SpeicherGeheimnisspeicher(zeit);

        await speicher.SetzenAsync(Name, "erst", CancellationToken.None);
        zeit.Weiter(TimeSpan.FromHours(1));
        await speicher.SetzenAsync(Name, Wert, CancellationToken.None);
        var gelesen = await speicher.LesenAsync(Name, CancellationToken.None);
        await speicher.EntfernenAsync(Name, CancellationToken.None);
        await speicher.EntfernenAsync(Name, CancellationToken.None);

        Assert.IsTrue(speicher.IsAvailable);
        Assert.AreEqual(new Geheimnis(Wert, zeit.Jetzt), gelesen);
        Assert.IsNull(await speicher.LesenAsync(Name, CancellationToken.None));
        Assert.AreEqual("Geheimnis", gelesen!.ToString(), "Never the value by accident.");
    }

    [TestMethod]
    public async Task NichtEingerichtet_ReadsNothing_AndRefusesToWrite()
    {
        var speicher = new NichtEingerichteterGeheimnisspeicher();

        Assert.IsFalse(speicher.IsAvailable);
        Assert.IsNull(await speicher.LesenAsync(Name, CancellationToken.None));
        Assert.AreEqual("not_configured", (await Assert.ThrowsAsync<GeheimnisspeicherException>(() => speicher.SetzenAsync(Name, Wert, CancellationToken.None))).Code);
        Assert.AreEqual("not_configured", (await Assert.ThrowsAsync<GeheimnisspeicherException>(() => speicher.EntfernenAsync(Name, CancellationToken.None))).Code);
    }

    [TestMethod]
    public async Task KeyVault_ReadsTheValueAndWhenItWasWritten()
    {
        var dienst = Tresor(request => request.Method == HttpMethod.Get
            ? Json($$"""{ "value": "{{Wert}}", "id": "{{Vault}}secrets/{{Name}}/v1", "attributes": { "enabled": true, "created": 1766300000, "updated": 1766303600 } }""")
            : Json("{}", HttpStatusCode.BadRequest));

        var geheimnis = await Speicher(dienst).LesenAsync(Name, CancellationToken.None);

        Assert.AreEqual(new Geheimnis(Wert, DateTimeOffset.FromUnixTimeSeconds(1766303600)), geheimnis);
        Assert.AreEqual($"/secrets/{Name}", Authentifiziert(dienst).Single().Adresse.AbsolutePath.TrimEnd('/'));
    }

    [TestMethod]
    public async Task KeyVault_MissingSecret_IsNull()
    {
        var dienst = Tresor(_ => Json($$"""{ "error": { "code": "SecretNotFound", "message": "A secret with (name/id) {{Name}} was not found in this key vault." } }""", HttpStatusCode.NotFound));

        Assert.IsNull(await Speicher(dienst).LesenAsync(Name, CancellationToken.None));
    }

    [TestMethod]
    public async Task KeyVault_Writes()
    {
        var dienst = Tresor(_ => Json($$"""{ "value": "{{Wert}}", "id": "{{Vault}}secrets/{{Name}}/v2", "attributes": { "enabled": true } }"""));

        await Speicher(dienst).SetzenAsync(Name, Wert, CancellationToken.None);

        var schreiben = Authentifiziert(dienst).Single();
        Assert.AreEqual(("PUT", $"/secrets/{Name}"), (schreiben.Methode, schreiben.Adresse.AbsolutePath));
        Assert.Contains($"\"value\":\"{Wert}\"", schreiben.Inhalt);
    }

    [TestMethod]
    public async Task KeyVault_Remove_DeletesWaitsAndPurges()
    {
        var dienst = Tresor(request => (request.Method.Method, request.RequestUri!.AbsolutePath.TrimEnd('/')) switch
        {
            ("DELETE", $"/secrets/{Name}") => Json(Geloescht()),
            ("GET", $"/deletedsecrets/{Name}") => Json(Geloescht()),
            ("DELETE", $"/deletedsecrets/{Name}") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => Json("{}", HttpStatusCode.BadRequest),
        });

        await Speicher(dienst).EntfernenAsync(Name, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { $"DELETE /secrets/{Name}", $"GET /deletedsecrets/{Name}", $"DELETE /deletedsecrets/{Name}" },
            Authentifiziert(dienst).Select(anfrage => $"{anfrage.Methode} {anfrage.Adresse.AbsolutePath.TrimEnd('/')}").ToArray(),
            "Deleted, waited for, then purged: the token is gone for good.");
    }

    [TestMethod]
    public async Task KeyVault_Remove_MissingSecret_StillPurgesALeftOver_AndIsFine()
    {
        var dienst = Tresor(request => (request.Method.Method, request.RequestUri!.AbsolutePath.TrimEnd('/')) switch
        {
            ("DELETE", $"/deletedsecrets/{Name}") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => Json("""{ "error": { "code": "SecretNotFound", "message": "nicht da" } }""", HttpStatusCode.NotFound),
        });
        var nichts = Tresor(_ => Json("""{ "error": { "code": "SecretNotFound", "message": "nicht da" } }""", HttpStatusCode.NotFound));

        await Speicher(dienst).EntfernenAsync(Name, CancellationToken.None);
        await Speicher(nichts).EntfernenAsync(Name, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { $"DELETE /secrets/{Name}", $"DELETE /deletedsecrets/{Name}" },
            Authentifiziert(dienst).Select(anfrage => $"{anfrage.Methode} {anfrage.Adresse.AbsolutePath.TrimEnd('/')}").ToArray());
    }

    [TestMethod]
    public async Task KeyVault_WriteOverADeletedSecret_PurgesItFirst()
    {
        var puts = 0;
        var dienst = Tresor(request => (request.Method.Method, request.RequestUri!.AbsolutePath.TrimEnd('/')) switch
        {
            ("PUT", _) when Interlocked.Increment(ref puts) == 1 => Json("""{ "error": { "code": "Conflict", "message": "Secret is currently in a deleted but recoverable state." } }""", HttpStatusCode.Conflict),
            ("PUT", _) => Json($$"""{ "value": "{{Wert}}", "id": "{{Vault}}secrets/{{Name}}/v3", "attributes": { "enabled": true } }"""),
            ("DELETE", $"/deletedsecrets/{Name}") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => Json("{}", HttpStatusCode.BadRequest),
        });

        await Speicher(dienst).SetzenAsync(Name, Wert, CancellationToken.None);

        CollectionAssert.AreEqual(
            new[] { $"PUT /secrets/{Name}", $"DELETE /deletedsecrets/{Name}", $"PUT /secrets/{Name}" },
            Authentifiziert(dienst).Select(anfrage => $"{anfrage.Methode} {anfrage.Adresse.AbsolutePath.TrimEnd('/')}").ToArray());
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden, """{ "error": { "code": "Forbidden", "message": "Caller is not authorized to perform action on postfach-token-geheim", "innererror": { "code": "ForbiddenByRbac" } } }""", "Forbidden")]
    [DataRow(HttpStatusCode.ServiceUnavailable, "", "503")]
    public async Task KeyVault_Failure_IsAShortCode_WithoutTheMessageOfTheVault(HttpStatusCode status, string body, string code)
    {
        var dienst = Tresor(_ => Json(body, status));
        var logger = new ListLogger<KeyVaultGeheimnisspeicher>();

        var fehler = await Assert.ThrowsAsync<GeheimnisspeicherException>(() => Speicher(dienst, logger).SetzenAsync(Name, Wert, CancellationToken.None));

        Assert.AreEqual(code, fehler.Code);
        Assert.IsNull(fehler.InnerException, "The exception of the vault carries its answer.");
        Assert.DoesNotContain("Caller", fehler.Message);
        logger.EnthaeltNichts(Wert, Name, "Caller", "postfach-token");
    }

    [TestMethod]
    public async Task KeyVault_NotReachable_IsAShortCode()
    {
        var dienst = Tresor(_ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "kv-beispiel.vault.azure.net"));

        var fehler = await Assert.ThrowsAsync<GeheimnisspeicherException>(() => Speicher(dienst).LesenAsync(Name, CancellationToken.None));

        Assert.AreEqual("unreachable", fehler.Code);
    }

    private static string Geloescht() =>
        $$"""{ "recoveryId": "{{Vault}}deletedsecrets/{{Name}}", "deletedDate": 1766303600, "scheduledPurgeDate": 1766908400, "id": "{{Vault}}secrets/{{Name}}/v1", "attributes": { "enabled": true } }""";

    private static KeyVaultGeheimnisspeicher Speicher(AufzeichnenderDienst dienst, ListLogger<KeyVaultGeheimnisspeicher>? logger = null)
    {
        var optionen = new SecretClientOptions { Transport = new HttpClientTransport(new HttpClient(dienst)), DisableChallengeResourceVerification = true };
        optionen.Retry.MaxRetries = 0;
        optionen.Retry.Delay = TimeSpan.FromMilliseconds(1);
        return new KeyVaultGeheimnisspeicher(new SecretClient(new Uri(Vault), new TresorZugang(), optionen), logger ?? new ListLogger<KeyVaultGeheimnisspeicher>(), TimeSpan.Zero);
    }

    /// <summary>The vault as it answers: a request without access gets the challenge that names where to sign in.</summary>
    private static AufzeichnenderDienst Tresor(Func<HttpRequestMessage, HttpResponseMessage> antwort) =>
        new(request =>
        {
            if (request.Headers.Authorization is null)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001\", resource=\"https://vault.azure.net\"");
                return challenge;
            }

            Assert.AreEqual("Bearer zugang-zum-tresor", request.Headers.Authorization.ToString());
            return antwort(request);
        });

    private static IReadOnlyList<AufgezeichneteAnfrage> Authentifiziert(AufzeichnenderDienst dienst) =>
        [.. dienst.Anfragen.Where(anfrage => anfrage.Authorization is not null)];

    private sealed class TresorZugang : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("zugang-zum-tresor", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
