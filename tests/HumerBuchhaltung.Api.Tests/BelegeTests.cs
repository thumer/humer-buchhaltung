using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Belege through the API: upload with the check by content, duplicates, showing the file,
/// laying to a Buchung, discarding, the hints about Buchungen entered twice, and every forbidden
/// access. All files are built in the tests and contain nothing but a marker.
/// </summary>
[TestClass]
public sealed class BelegeTests
{
    private static ApiFactory s_factory = null!;
    private static SwitchableDocumentStore s_store = null!;

    internal sealed record BelegBody(
        Guid Id,
        string? FileName,
        string MediaType,
        long Size,
        string Sha256,
        string Herkunft,
        DateTimeOffset EingegangenAm,
        string Zustand,
        Guid? BuchungId,
        DateTimeOffset? VerworfenAm,
        int Version);

    internal sealed record UploadBody(BelegBody Beleg, bool Duplicate);

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record HintBody(Guid BuchungId, string[] Reasons, string Status, string Belegnummer, DateOnly Belegdatum, decimal Brutto);

    private sealed record ChangeRow(string Field, string? Before, string? After);

    private sealed record AuditRow(string EntityType, string EntityLabel, string Action, ChangeRow[] Changes);

    private sealed record AuditPageBody(AuditRow[] Entries);

    /// <summary>A Mandant, a client of a user working in it, and the start of its routes.</summary>
    private sealed record Workspace(HttpClient Client, Guid MandantId, string Path, AppUser User) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                // The real store of the factory, behind a switch that lets the next write fail.
                var real = services.Single(descriptor => descriptor.ServiceType == typeof(IDocumentStore));
                services.RemoveAll<IDocumentStore>();
                services.AddSingleton<IDocumentStore>(provider =>
                    s_store = new SwitchableDocumentStore((IDocumentStore)ActivatorUtilities.CreateInstance(provider, real.ImplementationType!)));
            },
        };
        await s_factory.InitializeAsync();
        _ = s_factory.Services.GetRequiredService<IDocumentStore>();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    internal static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string path, byte[] content, string fileName, string query = "")
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        return await client.PostAsync($"{path}/belege{query}", form);
    }

    private static async Task<UploadBody> UploadOkAsync(Workspace work, byte[] content, string fileName, string query = "")
    {
        using var response = await UploadAsync(work.Client, work.Path, content, fileName, query);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<UploadBody>())!;
    }

    private static async Task<Workspace> NewWorkspaceAsync(string name = "Sonnenstrom Muster")
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return new Workspace(client, mandant.Id, $"/api/mandanten/{mandant.Id}", user);
        }
    }

    /// <summary>An open Buchung and a reported one in the Mandant, written straight into the database (the Buchungen API is not part of this test).</summary>
    private static async Task<(Buchung Open, Buchung Reported)> AddBuchungenAsync(Guid mandantId)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        var stammdaten = await BuchhaltungSamples.AddStammdatenAsync(context, mandantId);
        var open = Buchung.Record(Guid.CreateVersion7(), mandantId, BuchhaltungSamples.Wartung(stammdaten, "WR-2026-301"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
        var reported = Buchung.Record(Guid.CreateVersion7(), mandantId, BuchhaltungSamples.Wartung(stammdaten, "WR-2026-302"), Herkunft.Manuell, BuchhaltungSamples.ByTester);
        var meldung = UvaMeldung.Create(
            Guid.CreateVersion7(), mandantId, 2026, MeldezeitraumArt.Quartal, 3, new DateOnly(2026, 11, 14), [new("060", 54.00m)], -54.00m, "2026.1", BuchhaltungSamples.ByTester);
        context.AddRange(open, reported, meldung);
        await context.SaveChangesAsync();
        reported.MarkGemeldet(meldung.Id);
        await context.SaveChangesAsync();
        return (open, reported);
    }

    /// <summary>
    /// How many files in the document store have exactly this content; tests running at the same time store other contents,
    /// and may delete theirs while this one looks (a file gone in between is not a copy).
    /// </summary>
    private static int StoredCopiesOf(byte[] content) =>
        Directory.EnumerateFiles(s_factory.DocumentFolder).Count(path => HasContent(path, content));

    private static bool HasContent(string path, byte[] content)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length == content.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(content);
        }
        catch (IOException)
        {
            // Deleted or still being written by another test between listing and reading.
            return false;
        }
    }

    private static async Task<int> CountBelegeAsync(Guid mandantId)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return await context.Set<Beleg>().CountAsync(beleg => beleg.MandantId == mandantId);
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Detail;

    [TestMethod]
    [DataRow("pdf", "Rechnung Oktober.pdf", "application/pdf")]
    [DataRow("jpeg", "IMG_2041.JPG", "image/jpeg")]
    [DataRow("png", "Kassenbon.png", "image/png")]
    [DataRow("webp", "Foto.webp", "image/webp")]
    public async Task Upload_EachAcceptedKind_IsStored_AndServedWithTheTypeOfItsContent(string kind, string fileName, string mediaType)
    {
        using var work = await NewWorkspaceAsync();
        var content = kind switch
        {
            "pdf" => TestFiles.Pdf(fileName),
            "jpeg" => TestFiles.Jpeg(fileName),
            "png" => TestFiles.Png(fileName),
            _ => TestFiles.Webp(fileName),
        };

        var uploaded = await UploadOkAsync(work, content, fileName, "?herkunft=Foto");
        using var file = await work.Client.GetAsync($"{work.Path}/belege/{uploaded.Beleg.Id}/file");
        var bytes = await file.Content.ReadAsByteArrayAsync();
        var listed = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege");

        Assert.IsFalse(uploaded.Duplicate);
        Assert.AreEqual(mediaType, uploaded.Beleg.MediaType);
        Assert.AreEqual(fileName, uploaded.Beleg.FileName);
        Assert.AreEqual(content.Length, uploaded.Beleg.Size);
        Assert.AreEqual(Convert.ToHexStringLower(SHA256.HashData(content)), uploaded.Beleg.Sha256);
        Assert.AreEqual("Foto", uploaded.Beleg.Herkunft);
        Assert.AreEqual("Offen", uploaded.Beleg.Zustand);
        Assert.AreEqual(HttpStatusCode.OK, file.StatusCode);
        CollectionAssert.AreEqual(content, bytes);
        Assert.AreEqual(mediaType, file.Content.Headers.ContentType!.MediaType);
        Assert.AreEqual("inline", file.Content.Headers.ContentDisposition!.DispositionType);
        Assert.AreEqual(fileName, file.Content.Headers.ContentDisposition.FileNameStar);
        Assert.AreEqual(uploaded.Beleg.Id, listed!.Single().Id);
    }

    [TestMethod]
    public async Task File_IsFramedOnlyByTheApplication_NeverCached_AndServedInRanges()
    {
        using var work = await NewWorkspaceAsync();
        var content = TestFiles.Pdf("Bereiche");
        var uploaded = await UploadOkAsync(work, content, "Bereiche.pdf");

        using var file = await work.Client.GetAsync($"{work.Path}/belege/{uploaded.Beleg.Id}/file");
        using var download = await work.Client.GetAsync($"{work.Path}/belege/{uploaded.Beleg.Id}/file?download=true");
        using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, $"{work.Path}/belege/{uploaded.Beleg.Id}/file");
        rangeRequest.Headers.Range = new RangeHeaderValue(0, 4);
        using var range = await work.Client.SendAsync(rangeRequest);
        using var page = await work.Client.GetAsync($"{work.Path}/belege");

        var policy = file.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'self'", policy, "The application's own pages may show the file in a frame.");
        Assert.Contains("default-src 'none'", policy, "The file itself may load nothing.");
        Assert.DoesNotContain("script-src", policy);
        Assert.AreEqual("SAMEORIGIN", file.Headers.GetValues("X-Frame-Options").Single());
        Assert.AreEqual("same-origin", file.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
        Assert.AreEqual("nosniff", file.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.IsTrue(file.Headers.CacheControl!.NoStore, "A Beleg must not stay in any cache.");
        Assert.AreEqual("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.AreEqual(HttpStatusCode.PartialContent, range.StatusCode);
        Assert.AreEqual("%PDF-", Encoding.ASCII.GetString(await range.Content.ReadAsByteArrayAsync()));

        // Everything else keeps the general policy that forbids every frame.
        Assert.Contains("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.AreEqual("DENY", page.Headers.GetValues("X-Frame-Options").Single());
    }

    [TestMethod]
    [DataRow("program", "rechnung.pdf")]
    [DataRow("pdf", "foto.jpg")]
    [DataRow("program", "rechnung")]
    public async Task Upload_DisguisedFile_IsRefused_AndNothingIsStored(string kind, string fileName)
    {
        using var work = await NewWorkspaceAsync();
        var content = kind == "program" ? TestFiles.Program() : TestFiles.Pdf(Guid.NewGuid().ToString());

        using var response = await UploadAsync(work.Client, work.Path, content, fileName);

        Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.IsNotNull(await DetailAsync(response));
        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId));
        Assert.AreEqual(0, StoredCopiesOf(content), "A refused file must not reach the document store.");
    }

    [TestMethod]
    public async Task Upload_Heic_IsRefused_WithAdviceHowToSendIt()
    {
        using var work = await NewWorkspaceAsync();

        using var response = await UploadAsync(work.Client, work.Path, TestFiles.Heic(), "IMG_0001.HEIC");

        Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Contains("JPEG", (await DetailAsync(response))!);
        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId));
    }

    [TestMethod]
    public async Task Upload_LargerThanTheLimit_Is413_AndNothingIsStored()
    {
        using var work = await NewWorkspaceAsync();
        var content = new byte[(25 * 1024 * 1024) + 1];
        TestFiles.Pdf("gross").CopyTo(content, 0);

        using var response = await UploadAsync(work.Client, work.Path, content, "Scan.pdf");

        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("25 MB", (await DetailAsync(response))!);
        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId));
        Assert.AreEqual(0, StoredCopiesOf(content));
    }

    [TestMethod]
    public async Task Upload_WithoutAFile_IsRefused()
    {
        using var work = await NewWorkspaceAsync();
        using var empty = await UploadAsync(work.Client, work.Path, [], "leer.pdf");
        using var formWithoutFile = new MultipartFormDataContent { { new StringContent("nichts"), "note" } };
        using var noFile = await work.Client.PostAsync($"{work.Path}/belege", formWithoutFile);
        using var json = await work.Client.PostAsJsonAsync($"{work.Path}/belege", new { file = "JVBERi0=" });
        using var herkunft = await UploadAsync(work.Client, work.Path, TestFiles.Pdf("Herkunft"), "a.pdf", "?herkunft=Bank");

        Assert.AreEqual(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, noFile.StatusCode);
        Assert.IsTrue((await noFile.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("file"));
        Assert.IsTrue((await json.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("file"), "Anything but a multipart form carries no file.");
        Assert.IsTrue((await herkunft.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("herkunft"));
        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId));
    }

    [TestMethod]
    public async Task Upload_SameFileAgain_StoresNothing_AndAnswersWithTheExisting_AlsoWhenDiscarded()
    {
        using var work = await NewWorkspaceAsync();
        using var other = await NewWorkspaceAsync("Anderer Mandant");
        var content = TestFiles.Png("doppelt");

        var first = await UploadOkAsync(work, content, "IMG_1.png");
        var second = await UploadOkAsync(work, content, "anders benannt.png");
        using var discard = await work.Client.PostAsync($"{work.Path}/belege/{first.Beleg.Id}/discard", null);
        var third = await UploadOkAsync(work, content, "IMG_1.png");
        var inOtherMandant = await UploadOkAsync(other, content, "IMG_1.png");

        Assert.IsFalse(first.Duplicate);
        Assert.IsTrue(second.Duplicate);
        Assert.AreEqual(first.Beleg.Id, second.Beleg.Id);
        Assert.AreEqual("IMG_1.png", second.Beleg.FileName, "The existing Beleg keeps its name.");
        Assert.AreEqual(HttpStatusCode.OK, discard.StatusCode);
        Assert.IsTrue(third.Duplicate);
        Assert.AreEqual("Verworfen", third.Beleg.Zustand, "The answer says that the existing Beleg is discarded.");
        Assert.IsNotNull(third.Beleg.VerworfenAm);
        Assert.AreEqual(1, await CountBelegeAsync(work.MandantId));
        Assert.IsFalse(inOtherMandant.Duplicate, "Another Mandant's Belege are not compared.");
        Assert.AreNotEqual(first.Beleg.Id, inOtherMandant.Beleg.Id);
        Assert.AreEqual(2, StoredCopiesOf(content), "One stored file per Mandant; uploading it again stored nothing.");
    }

    [TestMethod]
    public async Task Upload_WhenTheStoreFails_LeavesNoBelegBehind()
    {
        using var work = await NewWorkspaceAsync();
        var content = TestFiles.Pdf("Speicher kaputt");
        s_store.FailNextWriteOf = Convert.ToHexStringLower(SHA256.HashData(content));
        try
        {
            using var response = await UploadAsync(work.Client, work.Path, content, "kaputt.pdf");
            Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        finally
        {
            s_store.FailNextWriteOf = null;
        }

        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId), "A failed write must not leave a Beleg without its file.");

        var retry = await UploadOkAsync(work, TestFiles.Pdf("Speicher kaputt"), "kaputt.pdf");
        Assert.IsFalse(retry.Duplicate, "Nothing of the failed attempt counts as stored.");
    }

    [TestMethod]
    public async Task Upload_WithABuchung_LaysTheBelegToIt_ButNotToABuchungOfAnotherMandant()
    {
        using var work = await NewWorkspaceAsync();
        using var other = await NewWorkspaceAsync("Fremder Mandant");
        var (open, _) = await AddBuchungenAsync(work.MandantId);
        var (foreign, _) = await AddBuchungenAsync(other.MandantId);

        var linked = await UploadOkAsync(work, TestFiles.Pdf("mit Buchung"), "a.pdf", $"?buchungId={open.Id}");
        using var refused = await UploadAsync(work.Client, work.Path, TestFiles.Pdf("fremde Buchung"), "b.pdf", $"?buchungId={foreign.Id}");
        var again = await UploadOkAsync(work, TestFiles.Pdf("später zugeordnet"), "c.pdf");
        var duplicateLinked = await UploadOkAsync(work, TestFiles.Pdf("später zugeordnet"), "c.pdf", $"?buchungId={open.Id}");
        var ofBuchung = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?buchungId={open.Id}");

        Assert.AreEqual(open.Id, linked.Beleg.BuchungId);
        Assert.AreEqual("Zugeordnet", linked.Beleg.Zustand);
        Assert.AreEqual(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.AreEqual(2, await CountBelegeAsync(work.MandantId), "The refused upload stored nothing.");
        Assert.IsNull(again.Beleg.BuchungId);
        Assert.IsTrue(duplicateLinked.Duplicate);
        Assert.AreEqual(open.Id, duplicateLinked.Beleg.BuchungId, "An existing Beleg that waits is laid to the Buchung asked for.");
        CollectionAssert.AreEqual(new[] { linked.Beleg.Id, again.Beleg.Id }, ofBuchung!.Select(beleg => beleg.Id).ToArray());
    }

    [TestMethod]
    public async Task LinkUnlinkDiscardRestore_FollowTheRulesOfTheBeleg()
    {
        using var work = await NewWorkspaceAsync();
        var (open, reported) = await AddBuchungenAsync(work.MandantId);
        var beleg = (await UploadOkAsync(work, TestFiles.Pdf("Regeln"), "Regeln.pdf")).Beleg;
        var path = $"{work.Path}/belege/{beleg.Id}";

        using var link = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = open.Id });
        using var linkAgain = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = open.Id });
        using var linkOther = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = reported.Id });
        using var discardLinked = await work.Client.PostAsync($"{path}/discard", null);
        using var unlink = await work.Client.DeleteAsync($"{path}/buchung");
        using var discard = await work.Client.PostAsync($"{path}/discard", null);
        using var linkDiscarded = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = open.Id });
        using var restore = await work.Client.PostAsync($"{path}/restore", null);
        using var restoreAgain = await work.Client.PostAsync($"{path}/restore", null);
        using var linkReported = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = reported.Id });
        using var unlinkReported = await work.Client.DeleteAsync($"{path}/buchung");
        using var withoutBuchung = await work.Client.PutAsJsonAsync($"{path}/buchung", new { });
        using var unknownBuchung = await work.Client.PutAsJsonAsync($"{path}/buchung", new { buchungId = Guid.NewGuid() });
        using var unknownBeleg = await work.Client.PostAsync($"{work.Path}/belege/{Guid.NewGuid()}/discard", null);

        Assert.AreEqual(HttpStatusCode.OK, link.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, linkAgain.StatusCode, "Laying it to the same Buchung again changes nothing.");
        Assert.AreEqual(HttpStatusCode.Conflict, linkOther.StatusCode);
        Assert.Contains("anderen Buchung", (await DetailAsync(linkOther))!);
        Assert.AreEqual(HttpStatusCode.Conflict, discardLinked.StatusCode);
        Assert.AreEqual("Offen", (await unlink.Content.ReadFromJsonAsync<BelegBody>())!.Zustand);
        Assert.AreEqual("Verworfen", (await discard.Content.ReadFromJsonAsync<BelegBody>())!.Zustand);
        Assert.AreEqual(HttpStatusCode.Conflict, linkDiscarded.StatusCode);
        Assert.Contains("verworfen", (await DetailAsync(linkDiscarded))!);
        Assert.AreEqual("Offen", (await restore.Content.ReadFromJsonAsync<BelegBody>())!.Zustand);
        Assert.AreEqual(HttpStatusCode.Conflict, restoreAgain.StatusCode);
        Assert.AreEqual(reported.Id, (await linkReported.Content.ReadFromJsonAsync<BelegBody>())!.BuchungId, "A reported Buchung can get its Beleg later.");
        Assert.AreEqual(HttpStatusCode.OK, unlinkReported.StatusCode);
        Assert.IsTrue((await withoutBuchung.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.ContainsKey("buchungId"));
        Assert.AreEqual(HttpStatusCode.NotFound, unknownBuchung.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, unknownBeleg.StatusCode);

        // The file stays stored through all of it.
        using var file = await work.Client.GetAsync($"{path}/file");
        Assert.AreEqual(HttpStatusCode.OK, file.StatusCode);
    }

    [TestMethod]
    public async Task List_ShowsTheQueueOldestFirst_AndEachState()
    {
        using var work = await NewWorkspaceAsync();
        var (open, _) = await AddBuchungenAsync(work.MandantId);
        var first = (await UploadOkAsync(work, TestFiles.Pdf("eins"), "eins.pdf")).Beleg;
        var second = (await UploadOkAsync(work, TestFiles.Png("zwei"), "zwei.png")).Beleg;
        var linked = (await UploadOkAsync(work, TestFiles.Pdf("drei"), "drei.pdf", $"?buchungId={open.Id}")).Beleg;
        var discarded = (await UploadOkAsync(work, TestFiles.Pdf("vier"), "vier.pdf")).Beleg;
        using var discard = await work.Client.PostAsync($"{work.Path}/belege/{discarded.Id}/discard", null);

        var offen = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege");
        var zugeordnet = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?filter=Zugeordnet");
        var verworfen = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?filter=Verworfen");
        var alle = await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?filter=Alle&take=3");
        var single = await work.Client.GetFromJsonAsync<BelegBody>($"{work.Path}/belege/{second.Id}");

        CollectionAssert.AreEqual(new[] { first.Id, second.Id }, offen!.Select(beleg => beleg.Id).ToArray());
        CollectionAssert.AreEqual(new[] { linked.Id }, zugeordnet!.Select(beleg => beleg.Id).ToArray());
        CollectionAssert.AreEqual(new[] { discarded.Id }, verworfen!.Select(beleg => beleg.Id).ToArray());
        CollectionAssert.AreEqual(new[] { discarded.Id, linked.Id, second.Id }, alle!.Select(beleg => beleg.Id).ToArray(), "Newest first, as many as asked for.");
        Assert.AreEqual("zwei.png", single!.FileName);
    }

    [TestMethod]
    public async Task DuplicateHints_NameBuchungenWithTheSameNumberOrTheSameAmountAndDate()
    {
        using var work = await NewWorkspaceAsync();
        var (open, reported) = await AddBuchungenAsync(work.MandantId);
        Guid storniert;
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var original = await context.Set<Buchung>().SingleAsync(buchung => buchung.Id == reported.Id);
            var storno = Buchung.Storno(Guid.CreateVersion7(), original, new DateOnly(2026, 11, 29), null, "Doppelt", BuchhaltungSamples.ByTester);
            context.Add(storno);
            await context.SaveChangesAsync();
            storniert = original.Id;
        }

        async Task<HintBody[]> HintsAsync(object query)
        {
            using var response = await work.Client.PostAsJsonAsync($"{work.Path}/belege/duplicate-hints", query);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<HintBody[]>())!;
        }

        var byNumber = await HintsAsync(new { geschaeftspartnerId = open.GeschaeftspartnerId, belegnummer = " wr-2026-301 " });
        var byAmount = await HintsAsync(new { geschaeftspartnerId = open.GeschaeftspartnerId, belegdatum = "2026-08-14", brutto = 344.00m });
        var both = await HintsAsync(new { geschaeftspartnerId = open.GeschaeftspartnerId, belegnummer = "WR-2026-301", belegdatum = "2026-08-14", brutto = 344.00m, art = "Ausgabe" });
        var otherArt = await HintsAsync(new { belegdatum = "2026-08-14", brutto = 344.00m, art = "Einnahme" });
        var itself = await HintsAsync(new { geschaeftspartnerId = open.GeschaeftspartnerId, belegnummer = "WR-2026-301", exceptBuchungId = open.Id });
        var cancelled = await HintsAsync(new { geschaeftspartnerId = open.GeschaeftspartnerId, belegnummer = "WR-2026-302" });
        var otherAmount = await HintsAsync(new { belegdatum = "2026-08-14", brutto = 344.01m });
        var nothing = await HintsAsync(new { belegnummer = "WR-2026-301" });

        Assert.AreEqual(open.Id, byNumber.Single().BuchungId);
        CollectionAssert.AreEqual(new[] { "SamePartnerAndBelegnummer" }, byNumber[0].Reasons);
        Assert.AreEqual("Geprueft", byNumber[0].Status);
        Assert.AreEqual(open.Id, byAmount.Single().BuchungId, "The cancelled Buchung of the same day is no duplicate.");
        Assert.AreEqual(344.00m, byAmount[0].Brutto);
        CollectionAssert.AreEqual(new[] { "SamePartnerAndBelegnummer", "SameAmountAndDate" }, both.Single().Reasons);
        Assert.IsEmpty(otherArt);
        Assert.IsEmpty(itself);
        Assert.IsEmpty(cancelled, $"Buchung {storniert} is cancelled; booking its document anew is right.");
        Assert.IsEmpty(otherAmount);
        Assert.IsEmpty(nothing, "A Belegnummer without a partner says nothing.");
    }

    [TestMethod]
    public async Task ChangeLog_RecordsUploadLinkAndDiscard()
    {
        using var work = await NewWorkspaceAsync();
        var (open, _) = await AddBuchungenAsync(work.MandantId);
        var beleg = (await UploadOkAsync(work, TestFiles.Pdf("Protokoll"), "Protokoll.pdf")).Beleg;
        using var link = await work.Client.PutAsJsonAsync($"{work.Path}/belege/{beleg.Id}/buchung", new { buchungId = open.Id });
        using var unlink = await work.Client.DeleteAsync($"{work.Path}/belege/{beleg.Id}/buchung");
        using var discard = await work.Client.PostAsync($"{work.Path}/belege/{beleg.Id}/discard", null);

        var page = await work.Client.GetFromJsonAsync<AuditPageBody>($"{work.Path}/audit?take=50");

        var entries = page!.Entries.Where(entry => entry.EntityType == "Beleg").ToList();
        Assert.HasCount(4, entries);
        Assert.IsTrue(entries.All(entry => entry.EntityLabel == "Protokoll.pdf"));
        var created = entries.Single(entry => entry.Action == "Created");
        CollectionAssert.Contains(created.Changes, new ChangeRow("MediaType", null, "application/pdf"));
        CollectionAssert.Contains(created.Changes, new ChangeRow("Sha256", null, beleg.Sha256));
        Assert.IsTrue(entries.Any(entry => entry.Changes.Any(change => change.Field == "Buchung" && change.After == open.DisplayLabel)), "Laying it to a Buchung names the Buchung.");
        Assert.IsTrue(entries.Any(entry => entry.Changes.Any(change => change.Field == "VerworfenAm" && change.After is not null)));
    }

    // --- Deleting for good -----------------------------------------------------------------------------

    private static Task<HttpResponseMessage> DeleteAsync(Workspace work, Guid belegId, string query = "") =>
        work.Client.DeleteAsync($"{work.Path}/belege/{belegId}{query}");

    [TestMethod]
    public async Task Delete_WaitingBeleg_RemovesRowAndFile_KeepsTheLog_AndTheSameFileCanComeAgain()
    {
        using var work = await NewWorkspaceAsync();
        var content = TestFiles.Pdf($"Testscan {Guid.NewGuid():N}");
        var beleg = (await UploadOkAsync(work, content, "testscan.pdf")).Beleg;

        using var delete = await DeleteAsync(work, beleg.Id);

        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode, await delete.Content.ReadAsStringAsync());
        using var gone = await work.Client.GetAsync($"{work.Path}/belege/{beleg.Id}");
        Assert.AreEqual(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.AreEqual(0, StoredCopiesOf(content), "The file goes with the row.");
        var log = await work.Client.GetFromJsonAsync<AuditPageBody>($"{work.Path}/audit?take=50");
        var deleted = log!.Entries.Single(entry => entry.EntityType == "Beleg" && entry.Action == "Deleted");
        Assert.AreEqual("testscan.pdf", deleted.EntityLabel);
        Assert.AreEqual(beleg.Sha256, deleted.Changes.Single(change => change.Field == "Sha256").Before, "The log explains a missing Beleg by its checksum.");

        // Deleted means gone: the same file again is a new Beleg, not a duplicate of the deleted one.
        var again = await UploadOkAsync(work, content, "testscan.pdf");
        Assert.IsFalse(again.Duplicate);
        Assert.AreNotEqual(beleg.Id, again.Beleg.Id);
        Assert.AreEqual(1, StoredCopiesOf(content));
    }

    [TestMethod]
    public async Task Delete_DiscardedBeleg_IsAllowed()
    {
        using var work = await NewWorkspaceAsync();
        var beleg = (await UploadOkAsync(work, TestFiles.Png($"Privat {Guid.NewGuid():N}"), "privat.png")).Beleg;
        using (await work.Client.PostAsync($"{work.Path}/belege/{beleg.Id}/discard", null))
        {
        }

        using var delete = await DeleteAsync(work, beleg.Id);

        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode);
        Assert.AreEqual(0, await CountBelegeAsync(work.MandantId));
    }

    [TestMethod]
    public async Task Delete_BelegOfAConfirmedBuchung_IsRefused_UntilItIsLaidOff()
    {
        using var work = await NewWorkspaceAsync();
        var (open, _) = await AddBuchungenAsync(work.MandantId);
        var content = TestFiles.Pdf($"Rechnung {Guid.NewGuid():N}");
        var beleg = (await UploadOkAsync(work, content, "rechnung.pdf", $"?buchungId={open.Id}")).Beleg;

        using var refused = await DeleteAsync(work, beleg.Id);
        Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
        StringAssert.Contains(await DetailAsync(refused), "bestätigte Buchung");
        Assert.AreEqual(1, StoredCopiesOf(content));

        // Laid off a Buchung that is not reported: it never documented anything reported, so it may go.
        using (await work.Client.DeleteAsync($"{work.Path}/belege/{beleg.Id}/buchung"))
        {
        }

        using var delete = await DeleteAsync(work, beleg.Id);
        Assert.AreEqual(HttpStatusCode.OK, delete.StatusCode, await delete.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Delete_BelegThatOnceProvedAReportedBuchung_StaysRefused_AlsoAfterItWasLaidOff()
    {
        using var work = await NewWorkspaceAsync();
        var (_, reported) = await AddBuchungenAsync(work.MandantId);
        var beleg = (await UploadOkAsync(work, TestFiles.Pdf($"Gemeldet {Guid.NewGuid():N}"), "gemeldet.pdf", $"?buchungId={reported.Id}")).Beleg;
        using (var unlink = await work.Client.DeleteAsync($"{work.Path}/belege/{beleg.Id}/buchung"))
        {
            Assert.AreEqual(HttpStatusCode.OK, unlink.StatusCode, "Laying off is allowed; deleting is not.");
        }

        using var refused = await DeleteAsync(work, beleg.Id);

        Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
        StringAssert.Contains(await DetailAsync(refused), "gemeldet");
        Assert.AreEqual(1, await CountBelegeAsync(work.MandantId));
    }

    [TestMethod]
    public async Task Delete_GeneratedBeleg_IsRefused()
    {
        using var work = await NewWorkspaceAsync();
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            books.Add(Beleg.Create(Guid.CreateVersion7(), work.MandantId, $"beleg-{Guid.NewGuid():N}.pdf", "Fahrtenliste 2026.pdf", "application/pdf", 100, new string('a', 64), Herkunft.Erzeugt, urheber: null, DateTimeOffset.UtcNow));
            await books.SaveChangesAsync();
        }

        var erzeugt = (await work.Client.GetFromJsonAsync<BelegBody[]>($"{work.Path}/belege?filter=Alle"))!.Single();
        using var refused = await DeleteAsync(work, erzeugt.Id);

        Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
        StringAssert.Contains(await DetailAsync(refused), "selbst erzeugt");
    }

    [TestMethod]
    public async Task Delete_BelegOfAVorschlagNotMadeByTheRecognition_IsRefused_UntilTheVorschlagIsRejected()
    {
        using var work = await NewWorkspaceAsync();
        Guid vorschlagId;
        await using (var books = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var stammdaten = await BuchhaltungSamples.AddStammdatenAsync(books, work.MandantId);
            var vorschlag = Buchung.Propose(Guid.CreateVersion7(), work.MandantId, BuchhaltungSamples.Wartung(stammdaten, "WR-2026-777"), Herkunft.Email, "Postfach-Import", DateTimeOffset.UtcNow);
            books.Add(vorschlag);
            await books.SaveChangesAsync();
            vorschlagId = vorschlag.Id;
        }

        var beleg = (await UploadOkAsync(work, TestFiles.Pdf($"Mail {Guid.NewGuid():N}"), "mail.pdf", $"?buchungId={vorschlagId}")).Beleg;

        using var refused = await DeleteAsync(work, beleg.Id, "?mitVorschlag=true");

        Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
        StringAssert.Contains(await DetailAsync(refused), "zuerst ablehnen");
    }

    /// <summary>Every route with the ways in that must fail: another Mandant, administrator without assignment, half a session, none, a backup token.</summary>
    [TestMethod]
    public async Task EveryRoute_RefusesEveryoneWithoutAccess_IncludingTheFile()
    {
        using var work = await NewWorkspaceAsync();
        using var stranger = await NewWorkspaceAsync("Mandant eines anderen");
        var (open, _) = await AddBuchungenAsync(work.MandantId);
        var beleg = (await UploadOkAsync(work, TestFiles.Pdf("geheim"), "geheim.pdf")).Beleg;
        var strangersOwn = (await UploadOkAsync(stranger, TestFiles.Pdf("eigener"), "eigen.pdf")).Beleg;

        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using (await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword))
        {
        }

        using var anonymous = s_factory.CreateWebClient();
        using var device = s_factory.CreateWebClient();
        using (var key = RSA.Create(3072))
        {
            await BackupTests.RegisterKeyAsync(admin, key);
        }

        device.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await BackupTests.CreateTokenAsync(admin, $"NAS {Guid.NewGuid():N}")).Token);

        var routes = new (HttpMethod Method, string Path, Func<HttpContent?> Body)[]
        {
            (HttpMethod.Get, "belege", () => null),
            (HttpMethod.Post, "belege", () => new MultipartFormDataContent { { new ByteArrayContent(TestFiles.Pdf("fremd")), "file", "fremd.pdf" } }),
            (HttpMethod.Get, $"belege/{beleg.Id}", () => null),
            (HttpMethod.Get, $"belege/{beleg.Id}/file", () => null),
            (HttpMethod.Put, $"belege/{beleg.Id}/buchung", () => JsonContent.Create(new { buchungId = open.Id })),
            (HttpMethod.Delete, $"belege/{beleg.Id}/buchung", () => null),
            (HttpMethod.Post, $"belege/{beleg.Id}/discard", () => null),
            (HttpMethod.Post, $"belege/{beleg.Id}/restore", () => null),
            (HttpMethod.Delete, $"belege/{beleg.Id}", () => null),
            (HttpMethod.Delete, $"belege/{beleg.Id}?mitVorschlag=true", () => null),
            (HttpMethod.Post, "belege/duplicate-hints", () => JsonContent.Create(new { belegdatum = "2026-08-14", brutto = 344.00m })),
        };

        foreach (var (method, route, body) in routes)
        {
            foreach (var (caller, expected, who) in new[]
                     {
                         (stranger.Client, HttpStatusCode.NotFound, "user of another Mandant"),
                         (admin, HttpStatusCode.NotFound, "administrator without assignment"),
                         (passwordOnly, HttpStatusCode.Forbidden, "session without second factor"),
                         (anonymous, HttpStatusCode.Unauthorized, "no session"),
                         (device, HttpStatusCode.Unauthorized, "backup token"),
                     })
            {
                using var request = new HttpRequestMessage(method, $"{work.Path}/{route}") { Content = body() };
                using var response = await caller.SendAsync(request);
                Assert.AreEqual(expected, response.StatusCode, $"{method} {route} as {who}");
            }
        }

        // The stranger's own Mandant does not open the door to a Beleg of this one, not even the file.
        using var viaOwnMandant = await stranger.Client.GetAsync($"{stranger.Path}/belege/{beleg.Id}/file");
        using var linkForeignBuchung = await stranger.Client.PutAsJsonAsync($"{stranger.Path}/belege/{strangersOwn.Id}/buchung", new { buchungId = open.Id });
        using var discardForeign = await stranger.Client.PostAsync($"{stranger.Path}/belege/{beleg.Id}/discard", null);
        using var deleteForeign = await stranger.Client.DeleteAsync($"{stranger.Path}/belege/{beleg.Id}");
        var strangersList = await stranger.Client.GetFromJsonAsync<BelegBody[]>($"{stranger.Path}/belege?filter=Alle");
        Assert.AreEqual(HttpStatusCode.NotFound, viaOwnMandant.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, linkForeignBuchung.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, discardForeign.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, deleteForeign.StatusCode);
        CollectionAssert.AreEqual(new[] { strangersOwn.Id }, strangersList!.Select(entry => entry.Id).ToArray());

        // Nothing of all that changed the Beleg.
        var unchanged = await work.Client.GetFromJsonAsync<BelegBody>($"{work.Path}/belege/{beleg.Id}");
        Assert.AreEqual(beleg.Version, unchanged!.Version);
        Assert.AreEqual(1, await CountBelegeAsync(work.MandantId));
    }

    /// <summary>
    /// Lets the write of one content (by its SHA-256) fail, like a storage that is not reachable,
    /// without disturbing the tests that store other files at the same time.
    /// </summary>
    private sealed class SwitchableDocumentStore(IDocumentStore inner) : IDocumentStore
    {
        public string? FailNextWriteOf { get; set; }

        public IAsyncEnumerable<StoredDocument> ListAsync(CancellationToken cancellationToken) => inner.ListAsync(cancellationToken);

        public Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken) => inner.OpenReadAsync(name, cancellationToken);

        public Task DeleteAsync(string name, CancellationToken cancellationToken) => inner.DeleteAsync(name, cancellationToken);

        public async Task WriteAsync(string name, Stream content, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            if (FailNextWriteOf is { } hash && Convert.ToHexStringLower(SHA256.HashData(copy.ToArray())) == hash)
            {
                FailNextWriteOf = null;
                throw new IOException("The storage is not reachable (simulated).");
            }

            copy.Position = 0;
            await inner.WriteAsync(name, copy, cancellationToken);
        }
    }
}
