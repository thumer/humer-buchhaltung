using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClosedXML.Excel;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Export;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The exports (S1-10) through the API, each file opened and read: the workbook cell by cell, the PDFs
/// by their text, the Jahresmappe entry by entry. The books are the fictitious worked year of the
/// Einnahmen-Ausgaben-Rechnung (Domain.Tests/Auswertung/Musterjahr.cs) with a Steuerprofil, a reported
/// third quarter with a Buchung entered after the report, and a few stored Belege.
/// </summary>
[TestClass]
public sealed class ExportTests
{
    /// <summary>The fourth quarter runs, the first three are over: as on the day these tests were written.</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly CapturingLoggerProvider s_logs = new();

    private const int MaxBelege = 10;

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    /// <summary>A stored Beleg of the books: its file as uploaded and what the API said about it.</summary>
    private sealed record GespeicherterBeleg(Guid Id, string Sha256, byte[] Content);

    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Name, string Path, Dictionary<string, Guid> Ids, Dictionary<string, GespeicherterBeleg> Belege) : IDisposable
    {
        public string Export(string route) => $"{Path}/export/{route}";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        // As talkative as the framework can be: whatever it writes must not name a file, a partner or a Mandant.
        s_factory = new ApiFactory(("Logging:LogLevel:Microsoft.AspNetCore", "Trace"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTime(Now));

                // Small enough that a Mandant of a test can exceed it, large enough for the worked year.
                services.RemoveAll<JahresmappeGrenzen>();
                services.AddSingleton(new JahresmappeGrenzen(MaxBelege, 50L * 1024 * 1024, TimeSpan.FromMinutes(5)));
                services.AddLogging(logging => logging
                    .AddProvider(s_logs)
                    .SetMinimumLevel(LogLevel.Trace)
                    .AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    // --- Excel -----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Excel_EverySumOfEverySheet_IsTheServicesFigure()
    {
        using var books = await NewBooksAsync();
        var rechnung = await RechnungAsync(books);
        var register = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/wirtschaftsgueter?jahr=2026");

        using var response = await books.Client.GetAsync(books.Export("excel?jahr=2026"));
        using var workbook = await WorkbookAsync(response, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{books.Name} 2026 Auswertungen.xlsx");

        CollectionAssert.AreEqual(
            new[] { "Übersicht", "Einnahmen-Ausgaben", "UVA 1. Quartal", "UVA 2. Quartal", "UVA 3. Quartal", "UVA 4. Quartal", "Anlagenverzeichnis" },
            workbook.Worksheets.Select(sheet => sheet.Name).ToArray());

        var ea = workbook.Worksheet("Einnahmen-Ausgaben");
        var kopf = RowWith(ea, 1, "Datum");
        CollectionAssert.AreEqual(new[] { "Datum", "Name", "Art", "Netto", "Beleg-Nr.", "Anlage", "Hinweis" }, Enumerable.Range(1, 7).Select(column => kopf.Cell(column).GetString()).ToArray());
        foreach (var zeile in rechnung.Zeilen)
        {
            var label = zeile.Code == "Abschreibung" ? "Summe Abschreibung" : $"Summe {zeile.Bezeichnung}";
            var summe = RowWith(ea, 1, label).Cell(4);
            Assert.AreEqual(zeile.Summe, Amount(summe), label);
            if (zeile.Posten.Count > 0)
            {
                Assert.IsTrue(summe.HasFormula, $"{label} is a formula over its items, as in the familiar workbook.");
            }
        }

        Assert.AreEqual(rechnung.SummeEinnahmen, Amount(RowWith(ea, 1, "Summe Einnahmen").Cell(4)));
        Assert.AreEqual(rechnung.SummeAusgaben, Amount(RowWith(ea, 1, "Summe Ausgaben").Cell(4)));
        Assert.AreEqual(rechnung.Ergebnis, Amount(RowWith(ea, 1, "Ergebnis (Verlust)").Cell(4)));
        Assert.AreEqual(rechnung.Ergebnis, Amount(RowWith(ea, 1, "Summe der Anteile").Cell(4)));
        Assert.AreEqual(0m, Amount(RowWith(ea, 1, "Probe: Summe der Anteile weniger Ergebnis").Cell(4)));

        // A data row: a real date, a real number, and why it is less than on the Beleg.
        var handy = RowWith(ea, 5, "HANDY");
        Assert.AreEqual(XLDataType.DateTime, handy.Cell(1).DataType);
        Assert.AreEqual(new DateTime(2026, 12, 31), handy.Cell(1).GetDateTime());
        Assert.AreEqual(XLDataType.Number, handy.Cell(4).DataType);
        Assert.AreEqual(107.73m, Amount(handy.Cell(4)));
        Assert.Contains("40 % Privatanteil", handy.Cell(7).GetString());

        // The cover sheet sets the service's figures beside the sheets' sums: no difference anywhere.
        var uebersicht = workbook.Worksheet("Übersicht");
        var kennzahlen = RowsBelow(uebersicht, RowWith(uebersicht, 1, "Angabe")).ToList();
        Assert.IsGreaterThanOrEqualTo(14, kennzahlen.Count);
        foreach (var row in kennzahlen)
        {
            Assert.AreEqual(0m, Amount(row.Cell(4)), row.Cell(1).GetString());
            Assert.AreEqual(Amount(row.Cell(2)), Amount(row.Cell(3)), row.Cell(1).GetString());
        }

        Assert.AreEqual(rechnung.Ergebnis, Amount(RowWith(uebersicht, 1, "Ergebnis (Verlust)").Cell(2)));
        Assert.AreEqual("Testperson", RowWith(uebersicht, 1, "Exportiert von").Cell(2).GetString());
        Assert.AreEqual(XLDataType.DateTime, RowWith(uebersicht, 1, "Exportiert am").Cell(2).DataType);

        var anlagen = workbook.Worksheet("Anlagenverzeichnis");
        var summen = register.GetProperty("summen");
        var fuss = RowWith(anlagen, 2, "Summe");
        Assert.AreEqual(summen.GetProperty("abschreibung").GetDecimal(), Amount(fuss.Cell(9)));
        Assert.AreEqual(summen.GetProperty("buchwertEnde").GetDecimal(), Amount(fuss.Cell(11)));
        Assert.AreEqual(summen.GetProperty("anschaffungskosten").GetDecimal(), Amount(fuss.Cell(6)));
        var wechselrichter = RowWith(anlagen, 2, "Wechselrichter 15 kW");
        Assert.AreEqual("Elektro Probe, Werkstattgasse 2, 4600 Wels", wechselrichter.Cell(3).GetString(), "The chamber's form asks for name and address of the supplier.");
        Assert.AreEqual(2_890.00m, Amount(wechselrichter.Cell(8)));
        Assert.AreEqual(XLPageOrientation.Landscape, anlagen.PageSetup.PageOrientation);
    }

    [TestMethod]
    public async Task Excel_JustificationSheet_AppearsOnlyWhenAskedFor()
    {
        using var books = await NewBooksAsync();

        using var ohne = await books.Client.GetAsync(books.Export("excel?jahr=2026"));
        using var mit = await books.Client.GetAsync(books.Export("excel?jahr=2026&begruendungen=true"));
        using var ohneMappe = await WorkbookAsync(ohne);
        using var mitMappe = await WorkbookAsync(mit);

        Assert.IsFalse(ohneMappe.Worksheets.Contains("Begründungen"));
        var blatt = mitMappe.Worksheet("Begründungen");
        CollectionAssert.AreEqual(new[] { "Datum", "Name", "Art", "Netto", "Begründung" }, Enumerable.Range(1, 5).Select(column => RowWith(blatt, 1, "Datum").Cell(column).GetString()).ToArray());
        Assert.AreEqual("Lüfter des Wechselrichters ersetzt (Beispieltext)", RowWith(blatt, 3, "RE/26:17 Ä").Cell(5).GetString());
        Assert.AreEqual("Musteranlage laut Kaufvertrag (Beispieltext)", RowWith(blatt, 3, "PV-Tracker Musterwiese").Cell(5).GetString(), "Depreciation is justified by its Wirtschaftsgut.");
        Assert.AreEqual(Amount(RowWith(ohneMappe.Worksheet("Einnahmen-Ausgaben"), 1, "Summe Ausgaben").Cell(4)), Amount(RowWith(blatt, 1, "Summe Ausgaben").Cell(4)));
        Assert.IsFalse(RowsBelow(ohneMappe.Worksheet("Einnahmen-Ausgaben"), RowWith(ohneMappe.Worksheet("Einnahmen-Ausgaben"), 1, "Datum")).Any(row => row.Cell(7).GetString().Contains("Lüfter des Wechselrichters", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Uva_ReportedPeriod_ShowsTheFiguresAsReported_AndSaysThatTodayDiffers()
    {
        using var books = await NewBooksAsync();
        var q3 = (await books.Client.GetFromJsonAsync<UvaAuswertungView>($"{books.Path}/uva/2026-Q3", Json))!;
        var gemeldet060 = q3.Gemeldet.Single(kennzahl => kennzahl.Nummer == "060").Betrag;
        var heute060 = q3.Kennzahlen.Single(kennzahl => kennzahl.Nummer == "060").Betrag;
        Assert.AreNotEqual(gemeldet060, heute060, "The fixture enters a Buchung after the report.");

        using var excel = await books.Client.GetAsync(books.Export("excel?jahr=2026"));
        using var workbook = await WorkbookAsync(excel);
        var blatt = workbook.Worksheet("UVA 3. Quartal");
        var text = string.Join('\n', blatt.CellsUsed().Select(cell => cell.GetString()));

        Assert.Contains("Gemeldet am 10.11.2026", text);
        Assert.Contains("Kennzahlen wie gemeldet", text);
        Assert.Contains("Achtung: Die Buchungen ergeben heute andere Zahlen als gemeldet.", text);
        var kopf = RowWith(blatt, 1, "Kennzahl");
        var zeile060 = RowsBelow(blatt, kopf).First(row => row.Cell(1).GetString() == "060");
        Assert.AreEqual(gemeldet060, Amount(zeile060.Cell(4)), "The figure as reported, not today's.");
        Assert.AreEqual(0m, Amount(zeile060.Cell(8)), "The reported items add up to the reported figure.");
        Assert.AreEqual(gemeldet060, Amount(RowWith(blatt, 1, "Vorsteuer (Kennzahl 060)").Cell(6)));
        Assert.AreEqual("Guthaben", RowWith(blatt, 1, "Ergebnis").Cell(2).GetString());
        var abweichung = RowsBelow(blatt, RowWith(blatt, 1, "Abweichungen: heute gegenüber gemeldet")).First(row => row.Cell(1).GetString() == "060");
        Assert.AreEqual((gemeldet060, heute060), (Amount(abweichung.Cell(4)), Amount(abweichung.Cell(5))));
        Assert.IsTrue(blatt.CellsUsed().Any(cell => cell.GetString() == "NACHTRAG-Q3"), "The Buchung that is in no report is named.");

        var offen = workbook.Worksheet("UVA 4. Quartal");
        Assert.IsTrue(offen.CellsUsed().Any(cell => cell.GetString().StartsWith("Noch nicht gemeldet, der Zeitraum läuft noch", StringComparison.Ordinal)));

        using var pdf = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026&zeitraum=2026-Q3"));
        var pdfText = await PdfTextAsync(pdf, $"{books.Name} UVA 3. Quartal 2026.pdf");
        Assert.Contains("Gemeldet am 10.11.2026", pdfText);
        Assert.Contains("Kennzahlen wie gemeldet", pdfText);
        Assert.Contains("Die Buchungen ergeben heute andere Zahlen als gemeldet.", pdfText);
        Assert.Contains($"Guthaben {Euro(q3.Zeitraum.Gemeldet!.Ergebnis.Betrag)}", pdfText);
    }

    [TestMethod]
    public async Task Uva_AnInnergemeinschaftlicherErwerb_IsListedWithKennzahl065_InExcelAndPdf()
    {
        // Arrange: parts from a fictitious EU supplier in the open fourth quarter, 640,00 € without Umsatzsteuer.
        using var books = await NewBooksAsync();
        using (var create = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Ids["Partner"],
            belegnummer = "EU-2026-0042",
            belegdatum = "2026-10-19",
            leistungsdatum = "2026-10-16",
            zahlungsdatum = "2026-11-03",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ids["Kleinmaterial"], steuerschluessel = "IGE20", netto = 640.00m, umsatzsteuer = 0m, brutto = 640.00m } },
        }))
        {
            Assert.AreEqual(HttpStatusCode.OK, create.StatusCode, await create.Content.ReadAsStringAsync());
        }

        // Act
        using var excel = await books.Client.GetAsync(books.Export("excel?jahr=2026"));
        using var workbook = await WorkbookAsync(excel);
        using var pdf = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026&zeitraum=2026-Q4"));
        var pdfText = await PdfTextAsync(pdf, $"{books.Name} UVA 4. Quartal 2026.pdf");

        // Assert: its own section with the deductible Erwerbsteuer, the Kennzahlen 070, 072 with tax and 065, sums that agree.
        var blatt = workbook.Worksheet("UVA 4. Quartal");
        Assert.AreEqual(128.00m, Amount(RowWith(blatt, 1, "Vorsteuer (Kennzahl 065)").Cell(6)));
        var kopf = RowWith(blatt, 1, "Kennzahl");
        var zeilen = RowsBelow(blatt, kopf).ToList();
        Assert.AreEqual(640.00m, Amount(zeilen.First(row => row.Cell(1).GetString() == "070").Cell(4)));
        Assert.AreEqual(128.00m, Amount(zeilen.First(row => row.Cell(1).GetString() == "072").Cell(6)));
        var zeile065 = zeilen.First(row => row.Cell(1).GetString() == "065");
        Assert.AreEqual((128.00m, 0m), (Amount(zeile065.Cell(4)), Amount(zeile065.Cell(8))), "The items add up to the figure.");
        Assert.Contains("Vorsteuern aus dem innergemeinschaftlichen Erwerb (Kennzahl 065)", pdfText);
        Assert.Contains("EU-2026-0042", pdfText);
    }

    [TestMethod]
    public async Task Uva_ATaxableEigenverbrauch_IsListedWithKennzahl001_AndAnErwerbWithPrivatanteil_NamesNoUmsatzsteuerOfTheBeleg()
    {
        // Arrange: a taxable Eigenverbrauch of 100,00 € and parts from an EU supplier used 25 % privately, both in Q4.
        using var books = await NewBooksAsync();
        async Task<JsonElement> PostOkAsync(string path, object body)
        {
            using var response = await books.Client.PostAsJsonAsync($"{books.Path}/{path}", body);
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        var eigenverbrauch = (await PostOkAsync("kategorien", new { name = "Eigenverbrauch", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Eigenverbrauch" } } })).GetProperty("id").GetGuid();
        await PostOkAsync("buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Ids["Partner"],
            belegnummer = "EV-2026-Q4",
            belegdatum = "2026-11-30",
            zahlungsdatum = "2026-11-30",
            zahlungsweg = "Entnahme",
            positionen = new[] { new { kategorieId = eigenverbrauch, steuerschluessel = "EVUSt20", netto = 100.00m, umsatzsteuer = 20.00m, brutto = 120.00m } },
        });
        await PostOkAsync("buchungen", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Ids["Partner"],
            belegnummer = "EU-2026-0043",
            belegdatum = "2026-10-19",
            leistungsdatum = "2026-10-16",
            zahlungsdatum = "2026-11-03",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ids["Kleinmaterial"], steuerschluessel = "IGE20", netto = 400.00m, umsatzsteuer = 0m, brutto = 400.00m, privatanteilProzent = 25m } },
        });

        // Act
        using var excel = await books.Client.GetAsync(books.Export("excel?jahr=2026"));
        using var workbook = await WorkbookAsync(excel);
        using var pdf = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026&zeitraum=2026-Q4"));
        var pdfText = await PdfTextAsync(pdf, $"{books.Name} UVA 4. Quartal 2026.pdf");

        // Assert: the Eigenverbrauch with its items and a sum that agrees with 001; the Erwerb names its Erwerbsteuer.
        var blatt = workbook.Worksheet("UVA 4. Quartal");
        Assert.AreEqual(100.00m, Amount(RowWith(blatt, 1, "Eigenverbrauch netto (Kennzahl 001)").Cell(4)));
        var zeile001 = RowsBelow(blatt, RowWith(blatt, 1, "Kennzahl")).First(row => row.Cell(1).GetString() == "001");
        Assert.AreEqual((100.00m, 0m), (Amount(zeile001.Cell(4)), Amount(zeile001.Cell(8))), "The items add up to the figure.");
        var erwerb = blatt.RowsUsed().First(row => row.Cell(7).GetString() == "EU-2026-0043");
        Assert.AreEqual("ohne 25 % Privatanteil der Erwerbsteuer", erwerb.Cell(8).GetString());
        Assert.AreEqual(60.00m, Amount(erwerb.Cell(6)), "75 % of the Erwerbsteuer of 80,00 €.");
        Assert.Contains("Eigenverbrauch netto 100,00 (Kennzahl 001)", pdfText);
        Assert.Contains("Privatanteil der Erwerbsteuer", pdfText);
    }
    // --- PDF -------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Pdfs_CarryTheKeyFigures_AndTheJustificationsOnlyWhenAskedFor()
    {
        using var books = await NewBooksAsync();
        var rechnung = await RechnungAsync(books);
        var register = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/wirtschaftsgueter?jahr=2026");

        using var ea = await books.Client.GetAsync(books.Export("pdf/einnahmen-ausgaben?jahr=2026"));
        using var eaMit = await books.Client.GetAsync(books.Export("pdf/einnahmen-ausgaben?jahr=2026&begruendungen=true"));
        using var av = await books.Client.GetAsync(books.Export("pdf/anlagenverzeichnis?jahr=2026"));
        var eaText = await PdfTextAsync(ea, $"{books.Name} 2026 Einnahmen-Ausgaben-Rechnung.pdf");
        var eaMitText = await PdfTextAsync(eaMit, $"{books.Name} 2026 Einnahmen-Ausgaben-Rechnung mit Begründungen.pdf");
        var avText = await PdfTextAsync(av, $"{books.Name} 2026 Anlagenverzeichnis.pdf");

        foreach (var figure in new[] { rechnung.SummeEinnahmen, rechnung.SummeAusgaben, rechnung.SummeAbschreibung, rechnung.Ergebnis })
        {
            Assert.Contains(Euro(figure), eaText);
        }

        Assert.Contains("Ergebnis (Verlust)", eaText);
        Assert.Contains("Seite 1 von", eaText);
        Assert.Contains("Exportiert am 30.11.2026, 11:00 von Testperson", eaText);
        Assert.DoesNotContain("Lüfter des Wechselrichters ersetzt (Beispieltext)", eaText);
        Assert.Contains("Lüfter des Wechselrichters ersetzt (Beispieltext)", eaMitText);
        Assert.Contains("Begründung", eaMitText);

        Assert.Contains("Anlagenverzeichnis 2026", avText);
        Assert.Contains("Anhang: Abschreibungspläne", avText);
        Assert.Contains(Betrag(register.GetProperty("summen").GetProperty("buchwertEnde").GetDecimal()), avText);
        Assert.Contains("Halbjahresregel", avText, "The inverter bought in August is depreciated by half in its first year.");
    }

    // --- Jahresmappe -----------------------------------------------------------------------------

    [TestMethod]
    public async Task Jahresmappe_HasTheFolders_EveryBelegByteForByte_AndAnIndex()
    {
        using var books = await NewBooksAsync();

        var umfang = await books.Client.GetFromJsonAsync<JahresmappeUmfang>(books.Export("jahresmappe/umfang?jahr=2026"));
        using var response = await books.Client.GetAsync(books.Export("jahresmappe?jahr=2026&begruendungen=true"));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("application/zip", response.Content.Headers.ContentType?.MediaType);
        AssertAttachment(response, $"{books.Name} 2026 Jahresmappe.zip");
        Assert.AreEqual("no-store", response.Headers.CacheControl?.ToString());
        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        var entries = archive.Entries.ToDictionary(entry => entry.FullName);

        Assert.AreEqual((5, 2, 1, 1), (umfang!.Belege, umfang.BelegeOhneBuchung, umfang.BelegeAnVorschlaegen, umfang.VerworfeneBelege));
        Assert.IsFalse(umfang.ZuGross);
        var wurzel = "Exportprobe Oe Muster/2026/";
        var erwartet = new[]
        {
            "Belegverzeichnis 2026.xlsx",
            "Auswertungen/Auswertungen 2026.xlsx",
            "Auswertungen/Einnahmen-Ausgaben-Rechnung 2026 mit Begruendungen.pdf",
            "Auswertungen/UVA 2026-Q1 1. Quartal 2026.pdf",
            "Auswertungen/UVA 2026-Q2 2. Quartal 2026.pdf",
            "Auswertungen/UVA 2026-Q3 3. Quartal 2026.pdf",
            "Auswertungen/UVA 2026-Q4 4. Quartal 2026.pdf",
            "Auswertungen/Anlagenverzeichnis 2026.pdf",
            "Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV.pdf",
            "Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV_2.pdf",
            "Belege/2. Quartal/2026-06-18_Elektro-Probe_RE-26-17-Ae.png",
            "Belege/Ohne Buchung/2026-11-30_Rechnung-Groesse-3-4.pdf",
            "Belege/Ohne Buchung/2026-11-30_Kassenzettel-Vorschlag.jpg",
        };
        CollectionAssert.AreEquivalent(erwartet.Select(name => wurzel + name).ToArray(), entries.Keys.ToArray());
        Assert.IsTrue(entries.Keys.All(name => name.All(character => character is >= ' ' and <= '~')), "Entry names are plain ASCII.");

        // Every Beleg exactly as stored; the discarded one is not there.
        foreach (var (pfad, key) in new[] { ("Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV.pdf", "NB-1"), ("Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV_2.pdf", "NB-2"), ("Belege/2. Quartal/2026-06-18_Elektro-Probe_RE-26-17-Ae.png", "RE"), ("Belege/Ohne Buchung/2026-11-30_Rechnung-Groesse-3-4.pdf", "Offen"), ("Belege/Ohne Buchung/2026-11-30_Kassenzettel-Vorschlag.jpg", "Vorschlag") })
        {
            Assert.AreEqual(books.Belege[key].Sha256, Convert.ToHexStringLower(SHA256.HashData(await ReadAsync(entries[wurzel + pfad]))), pfad);
        }

        var hashes = new List<string>();
        foreach (var entry in archive.Entries)
        {
            hashes.Add(Convert.ToHexStringLower(SHA256.HashData(await ReadAsync(entry))));
        }

        CollectionAssert.DoesNotContain(hashes, books.Belege["Verworfen"].Sha256);

        // The index names every Buchung with the files of its Belege and marks those without.
        using var index = new XLWorkbook(new MemoryStream(await ReadAsync(entries[wurzel + "Belegverzeichnis 2026.xlsx"])));
        var buchungen = index.Worksheet("Buchungen");
        Assert.AreEqual(
            "Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV.pdf\nBelege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV_2.pdf",
            RowWith(buchungen, 3, "NB-JAN-NOV").Cell(7).GetString());
        Assert.AreEqual("ohne Beleg", RowWith(buchungen, 3, "POLIZZE").Cell(8).GetString());
        Assert.AreEqual(XLDataType.DateTime, RowWith(buchungen, 3, "POLIZZE").Cell(1).DataType);
        Assert.IsTrue(RowWith(buchungen, 3, "NB-JAN-NOV").Cell(7).HasHyperlink, "A click opens the Beleg beside the index.");
        Assert.AreEqual(
            "Belege/4. Quartal/2026-12-03_Elektro-Probe_NB-JAN-NOV.pdf",
            RowWith(buchungen, 3, "NB-JAN-NOV").Cell(7).GetHyperlink().ExternalAddress.OriginalString,
            "The link points at the file beside the index, relative, with the space of the folder kept.");
        Assert.IsFalse(RowsBelow(buchungen, RowWith(buchungen, 1, "Stichtag")).Any(row => row.Cell(3).GetString() == "VORSCHLAG"), "A Vorschlag is no Buchung of the books yet.");

        // Where each Beleg without a confirmed Buchung waits, said truthfully.
        var ohne = index.Worksheet("Belege ohne Buchung");
        Assert.AreEqual("Wartet", RowWith(ohne, 1, "Eingegangen am").Cell(5).GetString());
        var offen = RowWith(ohne, 3, "Rechnung Größe: 3*4?.pdf");
        Assert.AreEqual(("Belege/Ohne Buchung/2026-11-30_Rechnung-Groesse-3-4.pdf", "in der Belegprüfung"), (offen.Cell(2).GetString(), offen.Cell(5).GetString()));
        Assert.AreEqual("Belege/Ohne Buchung/2026-11-30_Rechnung-Groesse-3-4.pdf", offen.Cell(2).GetHyperlink().ExternalAddress.OriginalString);
        Assert.AreEqual("an einem Vorschlag im Eingang", RowWith(ohne, 3, "Kassenzettel Vorschlag.jpg").Cell(5).GetString());

        // The evaluations in the archive are the same files as the single downloads.
        using var auswertungen = new XLWorkbook(new MemoryStream(await ReadAsync(entries[wurzel + "Auswertungen/Auswertungen 2026.xlsx"])));
        Assert.IsTrue(auswertungen.Worksheets.Contains("Begründungen"));
    }

    [TestMethod]
    public async Task Jahresmappe_BeyondTheLimit_IsRefusedBeforeAnythingIsWritten_WithWhatToDo()
    {
        var (client, _, mandantId) = await NewMandantAsync("Viele Belege");
        using var _ = client;
        var path = $"/api/mandanten/{mandantId}";
        for (var nummer = 0; nummer <= MaxBelege; nummer++)
        {
            using var upload = await BelegeTests.UploadAsync(client, path, TestFiles.Pdf($"Viele {mandantId} {nummer}"), $"beleg-{nummer}.pdf");
            Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode);
        }

        var umfang = await client.GetFromJsonAsync<JahresmappeUmfang>($"{path}/export/jahresmappe/umfang?jahr=2026");
        using var mappe = await client.GetAsync($"{path}/export/jahresmappe?jahr=2026");

        Assert.AreEqual((MaxBelege + 1, true, MaxBelege), (umfang!.Belege, umfang.ZuGross, umfang.MaxBelege));
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, mappe.StatusCode);
        Assert.IsNull(mappe.Content.Headers.ContentDisposition, "Refused before anything is offered for saving.");
        var problem = await mappe.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>();
        Assert.AreEqual("Zu groß für eine Mappe", problem!.Title);
        Assert.Contains($"hätte {MaxBelege + 1} Belege", problem.Detail!);
        Assert.Contains($"höchstens {MaxBelege} Belege und 50 MB", problem.Detail!);
        Assert.Contains("Auswertungen einzeln als Excel oder PDF herunterladen", problem.Detail!);
    }

    [TestMethod]
    public async Task Jahresmappe_OneAtATimePerPerson_ASecondIsRefusedCalmly()
    {
        using var books = await NewBooksAsync();
        var sperre = s_factory.Services.GetRequiredService<Infrastructure.Export.JahresmappeSperre>();

        using (sperre.Betreten(books.User.Id))
        {
            var umfang = await books.Client.GetFromJsonAsync<JahresmappeUmfang>(books.Export("jahresmappe/umfang?jahr=2026"));
            using var zweite = await books.Client.GetAsync(books.Export("jahresmappe?jahr=2026"));

            Assert.IsTrue(umfang!.Laeuft, "The page learns beforehand that one is running.");
            Assert.AreEqual(HttpStatusCode.TooManyRequests, zweite.StatusCode);
            Assert.Contains("gerade schon eine Jahresmappe", (await zweite.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>())!.Detail!);
        }

        using var danach = await books.Client.GetAsync(books.Export("jahresmappe?jahr=2026"));
        Assert.AreEqual(HttpStatusCode.OK, danach.StatusCode);
        _ = await danach.Content.ReadAsByteArrayAsync();

        // The lease goes when the server has finished the response, a moment after the client read its end.
        for (var versuch = 0; versuch < 50 && sperre.Laeuft(books.User.Id); versuch++)
        {
            await Task.Delay(100);
        }

        Assert.IsFalse(sperre.Laeuft(books.User.Id), "The lock ends with the response.");
        using var nochEine = await books.Client.GetAsync(books.Export("jahresmappe?jahr=2026"));
        Assert.AreEqual(HttpStatusCode.OK, nochEine.StatusCode);
    }

    [TestMethod]
    public async Task MandantWithoutSteuerprofil_ExportsWithoutUvaSheets()
    {
        var (client, _, mandantId) = await NewMandantAsync("Ohne Steuerprofil");
        using var _ = client;
        var path = $"/api/mandanten/{mandantId}/export";

        using var excel = await client.GetAsync($"{path}/excel?jahr=2026");
        using var workbook = await WorkbookAsync(excel);
        using var mappe = await client.GetAsync($"{path}/jahresmappe?jahr=2026");
        using var uva = await client.GetAsync($"{path}/pdf/uva?jahr=2026&zeitraum=2026-Q1");

        CollectionAssert.AreEqual(new[] { "Übersicht", "Einnahmen-Ausgaben", "Anlagenverzeichnis" }, workbook.Worksheets.Select(sheet => sheet.Name).ToArray());
        Assert.AreEqual(HttpStatusCode.OK, mappe.StatusCode);
        using var archive = new ZipArchive(new MemoryStream(await mappe.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        Assert.IsFalse(archive.Entries.Any(entry => entry.FullName.Contains("/UVA ", StringComparison.Ordinal)));
        Assert.AreEqual(HttpStatusCode.NotFound, uva.StatusCode, "Without a Steuerprofil there is no Voranmeldungszeitraum.");
    }

    // --- Access and errors -----------------------------------------------------------------------

    /// <summary>Every route with the ways in that must fail: another Mandant, administrator without assignment, half a session, none, a backup token.</summary>
    [TestMethod]
    public async Task EveryRoute_RefusesEveryoneWithoutAccess_IncludingTheDownloads()
    {
        using var books = await NewBooksAsync();
        var (stranger, _, _) = await NewMandantAsync("Fremder Mandant");
        using var _ = stranger;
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

        foreach (var route in Routes)
        {
            foreach (var (caller, expected, who) in new[]
                     {
                         (stranger, HttpStatusCode.NotFound, "user of another Mandant"),
                         (admin, HttpStatusCode.NotFound, "administrator without assignment"),
                         (passwordOnly, HttpStatusCode.Forbidden, "session without second factor"),
                         (anonymous, HttpStatusCode.Unauthorized, "no session"),
                         (device, HttpStatusCode.Unauthorized, "backup token"),
                     })
            {
                using var response = await caller.GetAsync(books.Export(route));
                Assert.AreEqual(expected, response.StatusCode, $"{route} as {who}");
                Assert.IsNull(response.Content.Headers.ContentDisposition, $"{route} as {who} must not offer a file.");
            }

            using var allowed = await books.Client.GetAsync(books.Export(route));
            Assert.AreEqual(HttpStatusCode.OK, allowed.StatusCode, route);
        }
    }

    [TestMethod]
    public async Task WrongYearOrPeriod_IsAClearError()
    {
        using var books = await NewBooksAsync();

        using var ohneJahr = await books.Client.GetAsync(books.Export("excel"));
        using var unsinnig = await books.Client.GetAsync(books.Export("pdf/einnahmen-ausgaben?jahr=1999"));
        var ohne = HumerBuchhaltung.Domain.Regelwerk.Regelwerke.ErstesJahrOhne;
        using var ohneRegelwerk = await books.Client.GetAsync(books.Export($"jahresmappe?jahr={ohne}"));
        using var umfangOhneRegelwerk = await books.Client.GetAsync(books.Export($"jahresmappe/umfang?jahr={ohne}"));
        using var ohneZeitraum = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026"));
        using var falscherZeitraum = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026&zeitraum=2026-Q5"));
        using var anderesJahr = await books.Client.GetAsync(books.Export("pdf/uva?jahr=2026&zeitraum=2025-Q4"));

        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, unsinnig.StatusCode);
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, ohneRegelwerk.StatusCode);
        Assert.Contains($"{ohne}", await ohneRegelwerk.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, umfangOhneRegelwerk.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneZeitraum.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, falscherZeitraum.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, anderesJahr.StatusCode);
        Assert.Contains("Zeitraum aus der Liste", await falscherZeitraum.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Logs_NameNoFileNoPartnerNoMandantNoJustification()
    {
        const string Mandant = "Logprobe Mandant 4711";
        using var books = await NewBooksAsync(Mandant, partnerName: "Logprobe Partner 4711", fileName: "Logprobe-Datei 4711.pdf");

        foreach (var route in Routes.Append("jahresmappe?jahr=2026&begruendungen=true").Append("excel?jahr=2026&begruendungen=true"))
        {
            using var response = await books.Client.GetAsync(books.Export(route));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, route);
        }

        var lines = s_logs.Lines.ToList();
        Assert.IsTrue(lines.Any(line => line.Contains($"Jahresmappe 2026 written for {books.User.Id}", StringComparison.Ordinal)), "The export is logged by year, counts and the ID of the person.");
        Assert.IsTrue(lines.Any(line => line.Contains($"Export Excel of 2026 written for {books.User.Id}", StringComparison.Ordinal)));
        Assert.IsFalse(lines.Any(line => line.Contains(books.User.DisplayName + " ", StringComparison.Ordinal) && line.Contains("Export", StringComparison.Ordinal)), "Never the person's name.");
        foreach (var secret in new[] { "Logprobe", "Lüfter des Wechselrichters", "Musteranlage laut Kaufvertrag (Beispieltext)", "Werkstattgasse", "Jahresmappe.zip", "Auswertungen.xlsx" })
        {
            var leaked = lines.FirstOrDefault(line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
            Assert.IsNull(leaked, $"A log line names '{secret}': {leaked?[..Math.Min(leaked.Length, 200)]}");
        }
    }

    [TestMethod]
    public async Task DemoMode_SonnenstromExportsACompleteYear_WithItsBelegeWithoutBuchung()
    {
        // The demo Belege arrive on the day the demo database is filled: today is fixed in 2026, the year exported.
        await using var factory = new ApiFactory(("App:Mode", "Demo"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTime(Now));
            },
        };
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var own = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");
        var path = $"/api/mandanten/{sonnenstrom.Id}/export";

        using var excel = await demo.GetAsync($"{path}/excel?jahr=2026&begruendungen=true");
        using var workbook = await WorkbookAsync(excel, fileName: "Sonnenstrom Muster GesbR 2026 Auswertungen.xlsx");
        var uebersicht = workbook.Worksheet("Übersicht");
        foreach (var row in RowsBelow(uebersicht, RowWith(uebersicht, 1, "Angabe")))
        {
            Assert.AreEqual(0m, Amount(row.Cell(4)), row.Cell(1).GetString());
        }

        Assert.AreEqual("vollständig", RowWith(uebersicht, 1, "Einnahmen-Ausgaben-Rechnung").Cell(2).GetString());
        Assert.IsTrue(workbook.Worksheets.Contains("UVA 3. Quartal"));

        using var mappe = await demo.GetAsync($"{path}/jahresmappe?jahr=2026");
        Assert.AreEqual(HttpStatusCode.OK, mappe.StatusCode);
        using var archive = new ZipArchive(new MemoryStream(await mappe.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        Assert.IsTrue(archive.Entries.Any(entry => entry.FullName == "Sonnenstrom Muster GesbR/2026/Belegverzeichnis 2026.xlsx"));
        var ohneBuchung = archive.Entries.Where(entry => entry.FullName.StartsWith("Sonnenstrom Muster GesbR/2026/Belege/Ohne Buchung/", StringComparison.Ordinal)).ToList();
        var ausDemPostfach = ohneBuchung.Where(entry => DemoPostfachDokumente.Belege().Any(beleg => entry.Name.Contains(Path.GetFileNameWithoutExtension(beleg.FileName), StringComparison.Ordinal))).ToList();
        Assert.HasCount(6, ohneBuchung.Except(ausDemPostfach).ToList(), "The demo Belege wait in the Belegprüfung; the discarded one stays out.");
        Assert.IsNotEmpty(ausDemPostfach, "And those the demo fetched from the mailbox.");
    }

    // --- The books -------------------------------------------------------------------------------

    private static readonly string[] Routes =
    [
        "excel?jahr=2026",
        "pdf/einnahmen-ausgaben?jahr=2026",
        "pdf/uva?jahr=2026&zeitraum=2026-Q3",
        "pdf/anlagenverzeichnis?jahr=2026",
        "jahresmappe/umfang?jahr=2026",
        "jahresmappe?jahr=2026",
    ];

    private static async Task<(HttpClient Client, AppUser User, Guid MandantId)> NewMandantAsync(string name)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return (client, user, mandant.Id);
        }
    }

    /// <summary>
    /// The worked year of the Einnahmen-Ausgaben-Rechnung, with justifications, a Steuerprofil, the third
    /// quarter reported and a Buchung entered after the report, and stored Belege: two for one Buchung,
    /// one for another, one waiting without Buchung, one discarded.
    /// </summary>
    private static async Task<Books> NewBooksAsync(string name = "Exportprobe Ö/Muster", string partnerName = "Elektro Probe", string fileName = "Rechnung Größe: 3*4?.pdf")
    {
        var (client, user, mandantId) = await NewMandantAsync(name);
        var ids = new Dictionary<string, Guid>();
        var confirmation = new Confirmation(user.Id, Now);
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            T Add<T>(string key, T entity, Guid id)
                where T : class
            {
                ids[key] = id;
                context.Add(entity);
                return entity;
            }

            Kategorie Kategorie(string key, KategorieKind kind, bool wiederkehrend, params (int Jahr, string Zeile)[] zeilen)
            {
                var id = Guid.CreateVersion7();
                return Add(key, Domain.Stammdaten.Kategorie.Create(id, mandantId, new KategorieData(key, kind, true, 10, [], null, Auswertungszeilen: [.. zeilen.Select(zeile => new AuswertungszeileZuordnung(zeile.Jahr, zeile.Zeile))], RegelmaessigWiederkehrend: wiederkehrend)), id);
            }

            context.Add(Steuerprofil.Create(Guid.CreateVersion7(), mandantId, new SteuerprofilData(new DateOnly(2012, 4, 1), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Regelbesteuerung, true, UvaZeitraum.Quartal, null, Versteuerungsart.Istbesteuerung)));
            var wiese = Add("Musterwiese", Standort.Create(Guid.CreateVersion7(), mandantId, new StandortData("Musterwiese", null, null, null, null)), Guid.Empty);
            var haus = Add("Wohnhaus", Standort.Create(Guid.CreateVersion7(), mandantId, new StandortData("Wohnhaus", null, null, null, null)), Guid.Empty);
            var tracker = TechnischeAnlage.Create(Guid.CreateVersion7(), mandantId, new TechnischeAnlageData(wiese.Id, "PV Tracker", AnlageKind.Photovoltaik, 18.4m, null, Einspeisung.Volleinspeisung, new DateOnly(2013, 5, 14), null));
            var dach = TechnischeAnlage.Create(Guid.CreateVersion7(), mandantId, new TechnischeAnlageData(haus.Id, "PV Dach", AnlageKind.Photovoltaik, 6.6m, null, Einspeisung.Ueberschuss, new DateOnly(2024, 9, 16), null));
            Add("Tracker", tracker, tracker.Id);
            Add("Dach", dach, dach.Id);
            var partnerId = Guid.CreateVersion7();
            var partner = Add("Partner", Geschaeftspartner.Create(partnerId, mandantId, new GeschaeftspartnerData(partnerName, null, "Werkstattgasse 2", "4600", "Wels", "AT", true, true, null, [], [], null, null)), partnerId);

            var einspeisung = Kategorie("Einspeisung", KategorieKind.Einnahme, true, (2025, "Erloese"), (2026, "Erloese"));
            var verkauf = Kategorie("Verkauf", KategorieKind.Einnahme, false, (2026, "UebrigeErtraege"));
            var netzkosten = Kategorie("Netzkosten", KategorieKind.Ausgabe, false, (2026, "UebrigeAufwendungen"));
            var versicherung = Kategorie("Versicherung", KategorieKind.Ausgabe, false, (2026, "VersicherungenGebuehrenZinsen"));
            var telefon = Kategorie("Telefon", KategorieKind.Ausgabe, false, (2026, "UebrigeAufwendungen"));
            var instandhaltung = Kategorie("Instandhaltung", KategorieKind.Ausgabe, false, (2025, "Instandhaltung"), (2026, "Instandhaltung"));
            var kleinmaterial = Kategorie("Kleinmaterial", KategorieKind.Ausgabe, false, (2026, "Material"));
            var fachliteratur = Kategorie("Fachliteratur", KategorieKind.Ausgabe, false, (2025, "UebrigeAufwendungen"));
            var anlagenzugang = Kategorie("Anlagenzugang", KategorieKind.Ausgabe, false);

            Buchung Record(string key, BuchungArt art, Kategorie kategorie, string steuerschluessel, decimal netto, decimal ust, DateOnly beleg, DateOnly? leistung, DateOnly? zahlung, TechnischeAnlage? anlage = null, decimal? privatanteil = null, bool vorschlag = false, string? begruendung = null)
            {
                var data = new BuchungData(art, partner.Id, key, beleg, leistung, zahlung, Zahlungsweg.Bank, anlage?.Id, begruendung, [new BuchungPositionData(key, kategorie.Id, steuerschluessel, netto, ust, netto + ust, privatanteil)]);
                var id = Guid.CreateVersion7();
                var buchung = vorschlag
                    ? Buchung.Propose(id, mandantId, data, Herkunft.Email, "Postfach-Import", confirmation.At)
                    : Buchung.Record(id, mandantId, data, Herkunft.Manuell, confirmation);
                return Add(key, buchung, id);
            }

            static DateOnly D(int year, int month, int day) => new(year, month, day);

            Record("GS-WIESE-H1", BuchungArt.Einnahme, einspeisung, "RC", 2_184.37m, 0m, D(2026, 7, 5), D(2026, 6, 30), D(2026, 7, 10), tracker);
            Record("GS-WIESE-H2", BuchungArt.Einnahme, einspeisung, "RC", 1_912.64m, 0m, D(2026, 12, 5), D(2026, 11, 30), D(2026, 12, 10), tracker);
            Record("GS-WIESE-DEZ26", BuchungArt.Einnahme, einspeisung, "RC", 98.15m, 0m, D(2027, 1, 3), D(2026, 12, 31), D(2027, 1, 5), tracker);
            Record("GS-WIESE-DEZ25", BuchungArt.Einnahme, einspeisung, "RC", 87.40m, 0m, D(2026, 1, 3), D(2025, 12, 31), D(2026, 1, 5), tracker);
            Record("GS-DACH", BuchungArt.Einnahme, einspeisung, "RC", 641.33m, 0m, D(2026, 12, 5), D(2026, 11, 30), D(2026, 12, 12), dach);
            Record("AR-ALTMODULE", BuchungArt.Einnahme, verkauf, "USt20", 150.00m, 30.00m, D(2026, 9, 2), null, D(2026, 9, 9), tracker);
            Record("NB-DEZ25", BuchungArt.Ausgabe, netzkosten, "VSt20", 41.20m, 8.24m, D(2025, 12, 31), D(2025, 12, 31), D(2026, 1, 5), tracker);
            Record("NB-JAN-NOV", BuchungArt.Ausgabe, netzkosten, "VSt20", 312.87m, 62.57m, D(2026, 12, 3), D(2026, 11, 30), D(2026, 12, 15), tracker);
            Record("NB-DEZ26", BuchungArt.Ausgabe, netzkosten, "VSt20", 38.90m, 7.78m, D(2026, 12, 31), D(2026, 12, 31), D(2027, 1, 5), tracker);
            Record("POLIZZE", BuchungArt.Ausgabe, versicherung, "VSt0", 486.20m, 0m, D(2026, 1, 15), null, D(2026, 2, 1));
            Record("KONTO", BuchungArt.Ausgabe, versicherung, "VSt0", 74.40m, 0m, D(2026, 12, 31), null, D(2026, 12, 31));
            Record("HANDY", BuchungArt.Ausgabe, telefon, "VSt20", 179.55m, 35.91m, D(2026, 12, 31), null, D(2026, 12, 31), privatanteil: 40m);
            Record("RE/26:17 Ä", BuchungArt.Ausgabe, instandhaltung, "VSt20", 346.50m, 69.30m, D(2026, 6, 18), D(2026, 6, 12), D(2026, 6, 30), tracker, begruendung: "Lüfter des Wechselrichters ersetzt (Beispieltext)");
            var fehlersuche = Record("FEHLERSUCHE", BuchungArt.Ausgabe, instandhaltung, "VSt20", 308.00m, 61.60m, D(2025, 12, 5), D(2025, 12, 3), D(2025, 12, 10), tracker);
            Record("DACHINSPEKTION", BuchungArt.Ausgabe, instandhaltung, "VSt20", 180.00m, 36.00m, D(2026, 12, 18), D(2026, 12, 16), null, dach);
            Record("BUECHER", BuchungArt.Ausgabe, fachliteratur, "VSt10", 45.00m, 4.50m, D(2026, 3, 3), null, D(2026, 3, 3));
            var kauf = Record("WECHSELRICHTER", BuchungArt.Ausgabe, anlagenzugang, "VSt20", 2_890.00m, 578.00m, D(2026, 8, 18), null, D(2026, 8, 28), tracker);
            Record("KABELBINDER", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 24.90m, 4.98m, D(2026, 11, 6), null, D(2026, 11, 6));
            Record("SPEICHER", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 1_450.00m, 290.00m, D(2026, 10, 2), null, D(2026, 10, 9));
            Record("VORSCHLAG", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 99.00m, 19.80m, D(2026, 5, 5), null, D(2026, 5, 5), vorschlag: true);
            await context.SaveChangesAsync();
            var storno = Buchung.Storno(Guid.CreateVersion7(), fehlersuche, D(2026, 1, 14), D(2026, 1, 20), "Doppelt verrechnet", confirmation);
            Add("FEHLERSUCHE-STORNO", storno, storno.Id);

            WirtschaftsgutData Gut(string bezeichnung, TechnischeAnlage anlage, decimal kosten, DateOnly inbetriebnahme, int jahre, Guid? buchung = null, Guid? lieferant = null, string? note = null) =>
                new(
                    bezeichnung,
                    anlage.Id,
                    lieferant,
                    null,
                    inbetriebnahme,
                    kosten,
                    jahre,
                    buchung,
                    buchung is null ? UebernahmeData.MitBuchwert(D(2025, 12, 31), Abschreibungsplan.Berechnen(new AbschreibungInput(kosten, inbetriebnahme, jahre)).ZeileIm(2025).BuchwertEnde, kosten) : null,
                    note);
            foreach (var (key, data) in new[]
            {
                ("Tracker-Gut", Gut("PV-Tracker Musterwiese", tracker, 64_800.00m, D(2013, 5, 14), 20, note: "Musteranlage laut Kaufvertrag (Beispieltext)")),
                ("Dach-Gut", Gut("PV-Anlage Dach", dach, 12_390.00m, D(2024, 9, 16), 20)),
                ("Wechselrichter-Gut", Gut("Wechselrichter 15 kW", tracker, 2_890.00m, D(2026, 8, 18), 10, kauf.Id, partner.Id)),
            })
            {
                var gut = Wirtschaftsgut.Create(Guid.CreateVersion7(), mandantId, data);
                Add(key, gut, gut.Id);
            }

            var bernd = Person.Create(Guid.CreateVersion7(), mandantId, new PersonData("Bernd", "Beispiel", null, null, null, null, null, null, null, null));
            var anna = Person.Create(Guid.CreateVersion7(), mandantId, new PersonData("Anna", "Muster", null, null, null, null, null, null, null, null));
            context.AddRange(bernd, anna);
            context.Add(Beteiligung.Create(Guid.CreateVersion7(), mandantId, bernd.Id, D(2012, 4, 1), 50m));
            context.Add(Beteiligung.Create(Guid.CreateVersion7(), mandantId, anna.Id, D(2012, 4, 1), 50m));
            await context.SaveChangesAsync();
        }

        var path = $"/api/mandanten/{mandantId}";
        using (var melden = await client.PostAsJsonAsync($"{path}/uva/2026-Q3/meldung", new { gemeldetAm = "2026-11-10" }))
        {
            Assert.AreEqual(HttpStatusCode.OK, melden.StatusCode, await melden.Content.ReadAsStringAsync());
        }

        // Entered after the report, as if a Beleg turned up late: today's figures of the quarter differ.
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var nachtrag = Buchung.Record(
                Guid.CreateVersion7(),
                mandantId,
                new BuchungData(BuchungArt.Ausgabe, ids["Partner"], "NACHTRAG-Q3", new DateOnly(2026, 9, 12), null, new DateOnly(2026, 9, 15), Zahlungsweg.Bank, null, null, [new BuchungPositionData("Nachtrag", ids["Netzkosten"], "VSt20", 100.00m, 20.00m, 120.00m, null)]),
                Herkunft.Manuell,
                new Confirmation(user.Id, Now));
            context.Add(nachtrag);
            await context.SaveChangesAsync();
        }

        var books = new Books(client, user, mandantId, name.Replace('/', ' '), path, ids, []);
        books.Belege["NB-1"] = await UploadAsync(books, TestFiles.Pdf($"Netz eins {mandantId}"), "netz-1.pdf", ids["NB-JAN-NOV"]);
        books.Belege["NB-2"] = await UploadAsync(books, TestFiles.Pdf($"Netz zwei {mandantId}"), "netz-2.pdf", ids["NB-JAN-NOV"]);
        books.Belege["RE"] = await UploadAsync(books, TestFiles.Png($"Reparatur {mandantId}"), "IMG_0001.png", ids["RE/26:17 Ä"]);
        books.Belege["Offen"] = await UploadAsync(books, TestFiles.Pdf($"Offen {mandantId}"), fileName, null);
        books.Belege["Vorschlag"] = await UploadAsync(books, TestFiles.Jpeg($"Vorschlag {mandantId}"), "Kassenzettel Vorschlag.jpg", ids["VORSCHLAG"]);
        books.Belege["Verworfen"] = await UploadAsync(books, TestFiles.Png($"Privat {mandantId}"), "privat.png", null);
        using (var discard = await client.PostAsync($"{path}/belege/{books.Belege["Verworfen"].Id}/discard", null))
        {
            Assert.AreEqual(HttpStatusCode.OK, discard.StatusCode);
        }

        return books;
    }

    private static async Task<GespeicherterBeleg> UploadAsync(Books books, byte[] content, string fileName, Guid? buchungId)
    {
        using var response = await BelegeTests.UploadAsync(books.Client, books.Path, content, fileName, buchungId is { } id ? $"?buchungId={id}" : string.Empty);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var body = (await response.Content.ReadFromJsonAsync<BelegeTests.UploadBody>())!;
        return new GespeicherterBeleg(body.Beleg.Id, body.Beleg.Sha256, content);
    }

    // --- Reading the files -----------------------------------------------------------------------

    private static async Task<EinnahmenAusgabenView> RechnungAsync(Books books) =>
        (await books.Client.GetFromJsonAsync<EinnahmenAusgabenView>($"{books.Path}/einnahmen-ausgaben?jahr=2026", Json))!;

    internal static async Task<XLWorkbook> WorkbookAsync(HttpResponseMessage response, string? contentType = null, string? fileName = null)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        if (contentType is not null)
        {
            Assert.AreEqual(contentType, response.Content.Headers.ContentType?.MediaType);
        }

        if (fileName is not null)
        {
            AssertAttachment(response, fileName);
        }

        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
    }

    internal static async Task<string> PdfTextAsync(HttpResponseMessage response, string fileName)
    {
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("application/pdf", response.Content.Headers.ContentType?.MediaType);
        AssertAttachment(response, fileName);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        CollectionAssert.AreEqual("%PDF"u8.ToArray(), bytes[..4]);
        using var document = PdfDocument.Open(bytes);
        Assert.IsTrue(document.NumberOfPages is >= 1 and <= 12, $"{document.NumberOfPages} pages");
        return string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }

    /// <summary>Saved under the name with Mandant and year: the full name in filename*, an ASCII one in filename.</summary>
    private static void AssertAttachment(HttpResponseMessage response, string fileName)
    {
        var disposition = response.Content.Headers.ContentDisposition;
        Assert.IsNotNull(disposition);
        Assert.AreEqual("attachment", disposition.DispositionType);
        Assert.AreEqual(fileName, disposition.FileNameStar);
        Assert.AreEqual(ExportDateinamen.Ascii(fileName), disposition.FileName?.Trim('"'));
        Assert.IsTrue(disposition.FileName!.All(character => character is >= ' ' and <= '~'));
    }

    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry)
    {
        await using var stream = await entry.OpenAsync();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    private static IXLRow RowWith(IXLWorksheet sheet, int column, string text) =>
        sheet.RowsUsed().FirstOrDefault(row => row.Cell(column).GetString() == text)
        ?? throw new AssertFailedException($"Sheet {sheet.Name} has no row with '{text}' in column {column}.");

    /// <summary>The rows after a header up to the next empty one.</summary>
    private static IEnumerable<IXLRow> RowsBelow(IXLWorksheet sheet, IXLRow header)
    {
        for (var row = header.RowNumber() + 1; !sheet.Row(row).IsEmpty(); row++)
        {
            yield return sheet.Row(row);
        }
    }

    /// <summary>Excel keeps numbers as floating point; every amount read from it is rounded to cents.</summary>
    private static decimal Amount(IXLCell cell) => MoneyRounding.ToCents((decimal)cell.Value.GetNumber());

    private static string Betrag(decimal value) => value.ToString("#,##0.00", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = ".", NegativeSign = "-" });

    private static string Euro(decimal value) => $"{Betrag(value)} €";

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
