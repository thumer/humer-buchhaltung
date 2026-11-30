using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Fahrten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Fahrtenliste as the Beleg of its Buchung: written as a PDF when a year is taken over, discarded
/// when the transfer is taken back, in the Jahresmappe beside its Buchung, and added afterwards to a
/// transfer stored before. All values fictitious.
/// </summary>
[TestClass]
public sealed class FahrtenlisteBelegTests
{
    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id);

    private sealed record Books(HttpClient Client, Guid MandantId, string Path, Guid Anna, Guid Bernd, Guid Partner, Guid Strecke) : IDisposable
    {
        public string Fahrten => $"{Path}/fahrten";

        public string Uebernahme => $"{Fahrten}/jahre/2026/uebernahme";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    [TestMethod]
    public async Task Transfer_LaysTheFahrtenlisteToItsBuchung_AndTakingItBackDiscardsIt()
    {
        using var books = await NewBooksAsync();
        await TripsAsync(books);

        var jahr = await PostOkAsync(books.Client, books.Uebernahme, new { geschaeftspartnerId = books.Partner });
        var uebernahme = jahr.GetProperty("uebernahme");
        var buchungId = uebernahme.GetProperty("buchungId").GetGuid();
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");
        var belegId = buchung.GetProperty("belegIds").EnumerateArray().Single().GetGuid();
        var beleg = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{belegId}");
        var text = await PdfTextAsync(books, belegId);

        Assert.IsTrue(uebernahme.GetProperty("zuruecknehmbar").GetBoolean(), "Its own Beleg does not keep the transfer from being taken back.");
        Assert.AreEqual(("Fahrtenliste 2026.pdf", "application/pdf", "Zugeordnet"), (beleg.GetProperty("fileName").GetString(), beleg.GetProperty("mediaType").GetString(), beleg.GetProperty("zustand").GetString()));
        foreach (var expected in new[]
                 {
                     "Fahrtenliste 2026",
                     "12.06.2026", "Wohnhaus – Musterwiese (hin und", "Überspannungsableiter eingebaut", "Bernd Beispiel", "1: Anna Muster", "0,50 + 1 × 0,15", "10,92",
                     "11.08.2026", "Musterweg 1 – Elektro Probe, Wels", "Ersatzwechselrichter ausgesucht", "Anna Muster", "21,70",
                     "Summe (2 Fahrten)", "60,2", "32,62 €",
                     "Kilometergeld je Kilometer", "0,50 €", "Zuschlag je Mitfahrer und Kilometer", "0,15 €", "30.000 km",
                     "Beleg der Buchung „Fahrtenliste 2026“", "Übernommen am", "von Testperson",
                 })
        {
            Assert.Contains(expected, text);
        }

        // Taken back: the PDF is laid off and discarded with its file kept, the Buchung goes.
        using var undo = await books.Client.DeleteAsync(books.Uebernahme);
        var verworfen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{belegId}");
        using var buchungGone = await books.Client.GetAsync($"{books.Path}/buchungen/{buchungId}");

        Assert.AreEqual(HttpStatusCode.OK, undo.StatusCode, await undo.Content.ReadAsStringAsync());
        Assert.AreEqual("Verworfen", verworfen.GetProperty("zustand").GetString());
        Assert.AreEqual(JsonValueKind.Null, verworfen.GetProperty("buchungId").ValueKind);
        Assert.AreEqual(HttpStatusCode.NotFound, buchungGone.StatusCode);

        // Taken over again: a new PDF, a new Beleg.
        var wieder = await PostOkAsync(books.Client, books.Uebernahme, new { geschaeftspartnerId = books.Partner });
        var neueBuchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{wieder.GetProperty("uebernahme").GetProperty("buchungId").GetGuid()}");
        Assert.AreNotEqual(belegId, neueBuchung.GetProperty("belegIds").EnumerateArray().Single().GetGuid());
    }

    [TestMethod]
    public async Task Jahresmappe_HasTheFahrtenlisteBesideItsBuchung_NoLongerWithoutBeleg()
    {
        using var books = await NewBooksAsync();
        await TripsAsync(books);
        await PostOkAsync(books.Client, books.Uebernahme, new { geschaeftspartnerId = books.Partner });

        using var response = await books.Client.GetAsync($"{books.Path}/export/jahresmappe?jahr=2026");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        var pfad = "Fahrtenprobe/2026/Belege/4. Quartal/2026-12-31_Beteiligte-privat-bezahlt_Fahrtenliste-2026.pdf";
        var eintrag = archive.Entries.SingleOrDefault(entry => entry.FullName == pfad);
        Assert.IsNotNull(eintrag, string.Join(", ", archive.Entries.Select(entry => entry.FullName)));

        using var index = new XLWorkbook(new MemoryStream(await ReadAsync(archive.Entries.Single(entry => entry.FullName == "Fahrtenprobe/2026/Belegverzeichnis 2026.xlsx"))));
        var zeile = index.Worksheet("Buchungen").RowsUsed().Single(row => row.Cell(3).GetString() == "Fahrtenliste 2026");
        Assert.AreEqual("Belege/4. Quartal/2026-12-31_Beteiligte-privat-bezahlt_Fahrtenliste-2026.pdf", zeile.Cell(7).GetString());
        Assert.AreEqual(string.Empty, zeile.Cell(8).GetString(), "Proved by its Fahrtenliste.");
    }

    [TestMethod]
    public async Task TransferStoredBefore_GetsItsFahrtenliste_Once()
    {
        using var books = await NewBooksAsync();
        Guid buchungId;
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fahrt = Fahrt.Create(
                Guid.CreateVersion7(),
                books.MandantId,
                new FahrtData(new DateOnly(2025, 11, 20), null, "Musterweg 1", "Gewerbepark 7", 6.3m, true, "Schrauben gekauft", books.Bernd, 0, null, null),
                BuchhaltungSamples.ByTester.At);
            context.Add(fahrt);
            await context.SaveChangesAsync();
            var auswertung = Fahrtenliste.Auswerten(2025, Regelwerke.ForJahr(2025).Kilometergeld, [FahrtPosten.Of(fahrt)]);
            var kategorie = context.Set<Kategorie>().Single(entry => entry.MandantId == books.MandantId && entry.Name == "Fahrtkosten");
            var buchung = Buchung.Record(
                Guid.CreateVersion7(),
                books.MandantId,
                new BuchungData(BuchungArt.Ausgabe, books.Partner, FahrtenJahresuebernahme.Belegnummer(2025), new DateOnly(2025, 12, 31), new DateOnly(2025, 12, 31), new DateOnly(2025, 12, 31), Zahlungsweg.PrivatAusgelegt, null, null, [new BuchungPositionData("Kilometergeld laut Fahrtenliste 2025", kategorie.Id, "VSt0", auswertung.Summe.Betrag, 0m, auswertung.Summe.Betrag, null)]),
                Herkunft.Manuell,
                BuchhaltungSamples.ByTester);
            context.Add(buchung);
            await context.SaveChangesAsync();
            context.Add(FahrtenJahresuebernahme.Create(Guid.CreateVersion7(), books.MandantId, auswertung, buchung.Id, BuchhaltungSamples.ByTester));
            await context.SaveChangesAsync();
            buchungId = buchung.Id;
        }

        int erstes;
        int zweites;
        await using (var scope = s_factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(books.MandantId);
            var service = ActivatorUtilities.CreateInstance<FahrtenService>(scope.ServiceProvider);
            erstes = await service.AnhaengeNachtragenAsync(CancellationToken.None);
            zweites = await service.AnhaengeNachtragenAsync(CancellationToken.None);
        }

        var nachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");
        var belegId = nachher.GetProperty("belegIds").EnumerateArray().Single().GetGuid();
        Assert.AreEqual((1, 0), (erstes, zweites));
        Assert.Contains("Schrauben gekauft", await PdfTextAsync(books, belegId));
    }

    // --- The books -------------------------------------------------------------------------------

    private static async Task<Books> NewBooksAsync()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        Guid mandantId;
        using (admin)
        {
            (client, var user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name = "Fahrtenprobe", type = "Personengemeinschaft" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        var anna = await CreateAsync(client, $"{path}/personen", new { firstName = "Anna", lastName = "Muster" });
        var bernd = await CreateAsync(client, $"{path}/personen", new { firstName = "Bernd", lastName = "Beispiel" });
        var fahrtkosten = await CreateAsync(client, $"{path}/kategorien", new
        {
            name = "Fahrtkosten",
            kind = "Ausgabe",
            isActive = true,
            auswertungszeilen = new[] { new { jahr = 2025, zeile = "ReiseUndFahrtspesen" }, new { jahr = 2026, zeile = "ReiseUndFahrtspesen" } },
        });
        var partner = await CreateAsync(client, $"{path}/geschaeftspartner", new { name = "Beteiligte (privat bezahlt)", isSupplier = true, defaultKategorieId = fahrtkosten.Id });
        var strecke = await CreateAsync(client, $"{path}/strecken", new { name = "Wohnhaus – Musterwiese", von = "Musterweg 1", nach = "Feldweg", kmEinfach = 8.4m, hinUndZurueck = true });
        return new Books(client, mandantId, path, anna.Id, bernd.Id, partner.Id, strecke.Id);
    }

    /// <summary>To the meadow with a passenger, and to the electrician without a saved route.</summary>
    private static async Task TripsAsync(Books books)
    {
        await PostOkAsync(books.Client, books.Fahrten, new { datum = "2026-06-12", streckeId = books.Strecke, zweck = "Überspannungsableiter eingebaut", fahrerId = books.Bernd, mitfahrer = 1, mitfahrerNamen = "Anna Muster" });
        await PostOkAsync(books.Client, books.Fahrten, new { datum = "2026-08-11", von = "Musterweg 1", nach = "Elektro Probe, Wels", kmEinfach = 21.7m, hinUndZurueck = true, zweck = "Ersatzwechselrichter ausgesucht", fahrerId = books.Anna });
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> PdfTextAsync(Books books, Guid belegId)
    {
        var bytes = await books.Client.GetByteArrayAsync($"{books.Path}/belege/{belegId}/file");
        using var document = PdfDocument.Open(bytes);
        return string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }

    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry)
    {
        await using var stream = await entry.OpenAsync();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }
}
