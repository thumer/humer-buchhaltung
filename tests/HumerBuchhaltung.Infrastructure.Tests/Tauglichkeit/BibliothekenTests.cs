using ClosedXML.Excel;
using HumerBuchhaltung.Domain.Geldwerte;
using HumerBuchhaltung.Infrastructure.Datenbank;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HumerBuchhaltung.Infrastructure.Tests.Tauglichkeit;

/// <summary>
/// Belegt, dass die gewählten Bibliotheken auf der Zielplattform tatsächlich laufen
/// (.NET 11, Windows ARM64 am Entwicklungsrechner, Linux x64 in GitHub Actions und Azure).
/// </summary>
[TestClass]
public sealed class BibliothekenTests
{
    /// <summary>
    /// Verbindung zum SQL Server für Tests. Lokal LocalDB, in GitHub Actions ein Container
    /// (Umgebungsvariable HB_TEST_SQL).
    /// </summary>
    internal static string TestServer =>
        LocalDbVerbindung.Aufloesen(
            Environment.GetEnvironmentVariable("HB_TEST_SQL")
            ?? @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true");

    [TestMethod]
    public void Excel_LaesstSichSchreibenUndWiederLesen()
    {
        using var strom = new MemoryStream();
        using (var mappe = new XLWorkbook())
        {
            var blatt = mappe.AddWorksheet("Einnahmen");
            blatt.Cell(1, 1).Value = "Betrag";
            blatt.Cell(2, 1).Value = 1234.56m;
            mappe.SaveAs(strom);
        }

        strom.Position = 0;
        using var gelesen = new XLWorkbook(strom);
        var roh = gelesen.Worksheet("Einnahmen").Cell(2, 1).GetValue<decimal>();

        // Excel speichert Zahlen als Gleitkommawert. Beim Einlesen entsteht ein Rundungsrest,
        // deshalb wird jeder aus Excel gelesene Betrag auf Cent gerundet.
        Assert.AreEqual(1234.56m, Rundung.AufCent(roh));
    }

    [TestMethod]
    public void Pdf_LaesstSichErzeugen()
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var pdf = Document.Create(dokument =>
                dokument.Page(seite =>
                {
                    seite.Margin(40);
                    seite.Content().Text("Prüfseite mit Umlauten: äöüß €");
                }))
            .GeneratePdf();

        Assert.IsTrue(pdf.Length > 500, "PDF ist unerwartet klein.");
        CollectionAssert.AreEqual("%PDF"u8.ToArray(), pdf[..4]);
    }

    [TestMethod]
    public async Task Datenbank_LaesstSichAnlegenUndErreichen()
    {
        var name = $"HumerBuchhaltung_Test_{Guid.NewGuid():N}";
        var optionen = new DbContextOptionsBuilder<BuchhaltungDbContext>()
            .UseSqlServer($"{TestServer};Database={name}")
            .Options;

        await using var kontext = new BuchhaltungDbContext(optionen);
        try
        {
            await kontext.Database.EnsureCreatedAsync();

            Assert.IsTrue(await kontext.Database.CanConnectAsync());
        }
        finally
        {
            await kontext.Database.EnsureDeletedAsync();
        }
    }
}
