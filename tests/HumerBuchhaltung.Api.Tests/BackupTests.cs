using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using HumerBuchhaltung.Domain.Backup;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Who gets at the backup. The device that fetches it is the one caller without a person's
/// session, so every door around it is tried here.
/// </summary>
[TestClass]
public sealed class BackupTests
{
    private static ApiFactory s_factory = null!;
    private static readonly CapturingLoggerProvider s_logs = new();
    private static string s_keyId = null!;

    internal sealed record TokenRow(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt);

    internal sealed record CreatedTokenBody(string Token, TokenRow Info);

    internal sealed record KeyRow(string KeyId, DateTimeOffset CreatedAt);

    internal sealed record RunRow(DateTimeOffset CompletedAt, string SetName, long DatabaseBytes, int FileCount, long FileBytes, string ClientVersion);

    internal sealed record StatusBody(string State, KeyRow? Key, TokenRow[] Tokens, RunRow[] RecentRuns, int OverdueAfterHours);

    private sealed record PlanBody(string AppVersion, DateTimeOffset ServerTime, string KeyId);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services => services.AddLogging(logging => logging.AddProvider(s_logs).SetMinimumLevel(LogLevel.Trace)),
        };
        await s_factory.InitializeAsync();

        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        using (var key = RSA.Create(3072))
        {
            await RegisterKeyAsync(admin, key);
            s_keyId = HumerBuchhaltung.Backup.BackupEncryption.KeyId(key);
        }
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    internal static async Task RegisterKeyAsync(HttpClient admin, RSA key)
    {
        using var response = await admin.PutAsJsonAsync("/api/admin/backup/key", new { publicKeyPem = key.ExportSubjectPublicKeyInfoPem() });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    internal static async Task<CreatedTokenBody> CreateTokenAsync(HttpClient admin, string name = "NAS im Keller")
    {
        using var response = await admin.PostAsJsonAsync("/api/admin/backup/tokens", new { name });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedTokenBody>())!;
    }

    /// <summary>A client like the device that fetches backups: no cookies of a person, only the token.</summary>
    internal static HttpClient DeviceClient(ApiFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<HttpClient> SignInAdminAsync()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        return admin;
    }

    [TestMethod]
    [DataRow("/api/backup/plan")]
    [DataRow("/api/backup/database")]
    [DataRow("/api/backup/files/beleg-1.pdf")]
    public async Task BackupEndpoints_WithoutToken_StayClosed(string path)
    {
        using var visitor = s_factory.CreateClient();

        using var response = await visitor.GetAsync(path);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    [DataRow("/api/backup/plan")]
    [DataRow("/api/backup/database")]
    public async Task BackupEndpoints_WithTheSessionOfAnAdministrator_StayClosed(string path)
    {
        using var admin = await SignInAdminAsync();

        using var response = await admin.GetAsync(path);

        // The complete data of all Mandanten leaves only through the token; a signed-in person, whatever their rights, is not enough.
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    [DataRow("hbk_")]
    [DataRow("hbk_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [DataRow("irgendetwas")]
    public async Task UnknownToken_IsRefused(string token)
    {
        using var device = DeviceClient(s_factory, token);

        using var response = await device.GetAsync("/api/backup/plan");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task Token_OpensTheBackup_AndNothingElse()
    {
        using var admin = await SignInAdminAsync();
        var created = await CreateTokenAsync(admin);
        using var device = DeviceClient(s_factory, created.Token);

        using var plan = await device.GetAsync("/api/backup/plan");
        using var mandanten = await device.GetAsync("/api/mandanten");
        using var users = await device.GetAsync("/api/users");
        using var administration = await device.GetAsync("/api/admin/backup");
        using var audit = await device.GetAsync("/api/admin/audit");

        Assert.AreEqual(HttpStatusCode.OK, plan.StatusCode);
        Assert.AreEqual(s_keyId, (await plan.Content.ReadFromJsonAsync<PlanBody>())!.KeyId);
        foreach (var closed in new[] { mandanten, users, administration, audit })
        {
            Assert.AreEqual(HttpStatusCode.Unauthorized, closed.StatusCode, $"The backup token opened {closed.RequestMessage!.RequestUri}.");
        }
    }

    [TestMethod]
    public async Task RevokedToken_StopsWorkingAtOnce()
    {
        using var admin = await SignInAdminAsync();
        var created = await CreateTokenAsync(admin);
        using var device = DeviceClient(s_factory, created.Token);
        using var before = await device.GetAsync("/api/backup/plan");

        using var revoke = await admin.DeleteAsync($"/api/admin/backup/tokens/{created.Info.Id}");
        using var after = await device.GetAsync("/api/backup/plan");
        var status = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        Assert.AreEqual(HttpStatusCode.OK, before.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.IsNotNull(status!.Tokens.Single(token => token.Id == created.Info.Id).RevokedAt);
    }

    [TestMethod]
    public async Task ReportOfTheDevice_NeedsTheClientHeader_LikeEveryChangingRequest()
    {
        using var admin = await SignInAdminAsync();
        var created = await CreateTokenAsync(admin);
        using var device = DeviceClient(s_factory, created.Token);
        var report = new { setName = "2026-11-29T02-30-00Z", databaseBytes = 1000, fileCount = 2, fileBytes = 300, clientVersion = "test" };

        using var withoutHeader = await device.PostAsJsonAsync("/api/backup/completed", report);
        device.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "backup");
        using var withHeader = await device.PostAsJsonAsync("/api/backup/completed", report);

        Assert.AreEqual(HttpStatusCode.BadRequest, withoutHeader.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, withHeader.StatusCode);
    }

    [TestMethod]
    public async Task FileThatDoesNotExist_Or_ANameThatLeavesTheStorage_IsNotFound()
    {
        using var admin = await SignInAdminAsync();
        using var device = DeviceClient(s_factory, (await CreateTokenAsync(admin)).Token);

        using var missing = await device.GetAsync("/api/backup/files/gibt-es-nicht.pdf");
        using var outside = await device.GetAsync("/api/backup/files/..%2F..%2Fappsettings.json");

        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, outside.StatusCode);
    }

    [TestMethod]
    public async Task FileThatIsStillBeingWritten_IsNeitherListedNorHandedOut()
    {
        // Its own application: other tests of this class must not add files while this one counts them.
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var documents = factory.Services.GetRequiredService<HumerBuchhaltung.Application.Backup.IDocumentStore>();
        var seenWhileWriting = new List<string>();
        using var content = new ObservedStream(new byte[200_000], () =>
        {
            // Called in the middle of the write, like a backup that asks for its plan at that moment.
            seenWhileWriting.AddRange(Directory.EnumerateFiles(factory.DocumentFolder).Select(Path.GetFileName)!);
            seenWhileWriting.AddRange(documents.ListAsync(CancellationToken.None).ToBlockingEnumerable().Select(document => document.Name));
        });

        await documents.WriteAsync("beleg-2026-0007.pdf", content, CancellationToken.None);
        var afterwards = documents.ListAsync(CancellationToken.None).ToBlockingEnumerable().Select(document => document.Name).ToArray();

        Assert.IsTrue(content.Observed, "The test must have looked while the file was being written.");
        Assert.IsEmpty(seenWhileWriting, "A half-written file showed up.");
        CollectionAssert.AreEqual(new[] { "beleg-2026-0007.pdf" }, afterwards);
    }

    [TestMethod]
    public async Task BackupAdministration_IsForAdministratorsOnly()
    {
        var (user, _) = await s_factory.SignInNewUserAsync();
        using var http = user;
        using var visitor = s_factory.CreateWebClient();
        using var otherKey = RSA.Create(3072);

        using var status = await http.GetAsync("/api/admin/backup");
        using var key = await http.PutAsJsonAsync("/api/admin/backup/key", new { publicKeyPem = otherKey.ExportSubjectPublicKeyInfoPem() });
        using var token = await http.PostAsJsonAsync("/api/admin/backup/tokens", new { name = "eigenes Gerät" });
        using var revoke = await http.DeleteAsync($"/api/admin/backup/tokens/{Guid.NewGuid()}");
        using var anonymous = await visitor.PostAsJsonAsync("/api/admin/backup/tokens", new { name = "fremdes Gerät" });

        foreach (var response in new[] { status, key, token, revoke })
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [TestMethod]
    public async Task Token_IsShownOnce_AndIsNeitherStoredNorLoggedNorRecorded()
    {
        using var admin = await SignInAdminAsync();

        var created = await CreateTokenAsync(admin, "Protokolltest-NAS");
        using var device = DeviceClient(s_factory, created.Token);
        using var used = await device.GetAsync("/api/backup/plan");
        var statusText = await admin.GetStringAsync("/api/admin/backup");
        var auditText = await admin.GetStringAsync("/api/admin/audit?take=200");
        var hash = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(created.Token)));

        Assert.StartsWith("hbk_", created.Token);
        Assert.AreEqual(HttpStatusCode.OK, used.StatusCode);
        Assert.DoesNotContain(created.Token, statusText, "The token can be read again after it was created.");
        Assert.DoesNotContain(hash, statusText);
        Assert.Contains("Protokolltest-NAS", auditText, "Creating a token is recorded.");
        Assert.DoesNotContain(created.Token, auditText);
        Assert.DoesNotContain(hash, auditText);
        Assert.IsNull(s_logs.Lines.FirstOrDefault(line => line.Contains(created.Token, StringComparison.Ordinal)), "A log line contains the token.");

        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var stored = await context.Set<BackupToken>().SingleAsync(token => token.Id == created.Info.Id);
        Assert.AreEqual(hash, stored.TokenHash, "Only the hash of the token is kept.");
        Assert.IsNotNull(stored.LastUsedAt);
    }

    [TestMethod]
    public async Task KeyThatIsTooSmallOrNoKey_IsRefused_WithAMessageThatSaysWhy()
    {
        using var admin = await SignInAdminAsync();
        using var small = RSA.Create(2048);

        using var tooSmall = await admin.PutAsJsonAsync("/api/admin/backup/key", new { publicKeyPem = small.ExportSubjectPublicKeyInfoPem() });
        using var privateKey = await admin.PutAsJsonAsync("/api/admin/backup/key", new { publicKeyPem = "kein Schlüssel" });
        var status = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        Assert.AreEqual(HttpStatusCode.BadRequest, tooSmall.StatusCode);
        Assert.Contains("3072", await tooSmall.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.BadRequest, privateKey.StatusCode);
        Assert.AreEqual(s_keyId, status!.Key?.KeyId, "A refused key must not replace the registered one.");
    }

    [TestMethod]
    public async Task TokenWithoutAName_IsRefused()
    {
        using var admin = await SignInAdminAsync();

        using var empty = await admin.PostAsJsonAsync("/api/admin/backup/tokens", new { name = "  " });
        using var tooLong = await admin.PostAsJsonAsync("/api/admin/backup/tokens", new { name = new string('x', 101) });

        Assert.AreEqual(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [TestMethod]
    public async Task SetUp_FromNothingToACurrentBackup_IsShownStepByStep()
    {
        // Its own application: the steps depend on there being no key and no backup yet.
        await using var factory = new ApiFactory();
        await factory.InitializeAsync();
        var (adminClient, _) = await factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var key = RSA.Create(3072);
        using var replacement = RSA.Create(3072);

        var atFirst = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");
        var created = await CreateTokenAsync(admin);
        using var device = DeviceClient(factory, created.Token);
        device.DefaultRequestHeaders.Add(ApiFactory.ClientHeader, "backup");
        using var planWithoutKey = await device.GetAsync("/api/backup/plan");
        using var databaseWithoutKey = await device.GetAsync("/api/backup/database");
        var withTokenOnly = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        await RegisterKeyAsync(admin, key);
        var waiting = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        await InsertRunAsync(factory.ConnectionString, created.Info.Id, DateTimeOffset.UtcNow.AddHours(-37));
        var overdue = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        using var report = await device.PostAsJsonAsync(
            "/api/backup/completed",
            new { setName = "2026-11-29T02-30-00Z", databaseBytes = 4096, fileCount = 3, fileBytes = 2048, clientVersion = "1.0.0" });
        var current = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");

        await RegisterKeyAsync(admin, replacement);
        var replaced = await admin.GetFromJsonAsync<StatusBody>("/api/admin/backup");
        var auditText = await admin.GetStringAsync("/api/admin/audit?take=200");

        Assert.AreEqual("NotSetUp", atFirst!.State);
        Assert.AreEqual("NotSetUp", withTokenOnly!.State, "Without a key there is no backup.");
        Assert.AreEqual(HttpStatusCode.Conflict, planWithoutKey.StatusCode, "Without a key nothing is handed out: there is nothing it could be encrypted for.");
        Assert.AreEqual(HttpStatusCode.Conflict, databaseWithoutKey.StatusCode);
        Assert.AreEqual("Waiting", waiting!.State);
        Assert.AreEqual("Overdue", overdue!.State, "A last backup older than a day and a half must show.");
        Assert.AreEqual(36, overdue.OverdueAfterHours);
        Assert.AreEqual(HttpStatusCode.NoContent, report.StatusCode);
        Assert.AreEqual("Current", current!.State);
        Assert.AreEqual("2026-11-29T02-30-00Z", current.RecentRuns[0].SetName);
        Assert.AreEqual(4096, current.RecentRuns[0].DatabaseBytes);
        Assert.AreEqual(HumerBuchhaltung.Backup.BackupEncryption.KeyId(replacement), replaced!.Key?.KeyId);
        Assert.Contains("BackupKey", auditText, "Which key the backups are encrypted for is recorded.");
        Assert.Contains("BackupToken", auditText);
    }

    /// <summary>A stream that calls back once, after part of it has been read.</summary>
    private sealed class ObservedStream(byte[] content, Action observe) : MemoryStream(content)
    {
        public bool Observed { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            if (!Observed && Position > 0)
            {
                Observed = true;
                observe();
            }

            return read;
        }
    }

    private static async Task InsertRunAsync(string connectionString, Guid tokenId, DateTimeOffset completedAt)
    {
        await using var context = StandaloneAppDbContext.Create(connectionString);
        context.Add(BackupRun.Record(Guid.CreateVersion7(), tokenId, completedAt, "2026-11-27T02-30-00Z", "test", 1, 0, 0, "test"));
        await context.SaveChangesAsync();
    }
}
