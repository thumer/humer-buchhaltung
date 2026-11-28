using ClosedXML.Excel;
using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace HumerBuchhaltung.Infrastructure.Tests.Compatibility;

/// <summary>
/// Proves that the chosen libraries actually run on the target platforms
/// (.NET 11, Windows ARM64 on the development machine, Linux x64 in GitHub Actions and Azure).
/// </summary>
[TestClass]
public sealed class LibraryCompatibilityTests
{
    [TestMethod]
    public void Excel_CanBeWrittenAndReadBack()
    {
        using var stream = new MemoryStream();
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Einnahmen");
            sheet.Cell(1, 1).Value = "Betrag";
            sheet.Cell(2, 1).Value = 1234.56m;
            workbook.SaveAs(stream);
        }

        stream.Position = 0;
        using var reloaded = new XLWorkbook(stream);
        var raw = reloaded.Worksheet("Einnahmen").Cell(2, 1).GetValue<decimal>();

        // Excel stores numbers as floating point, so reading leaves a tiny remainder.
        // Every amount read from Excel is therefore rounded to cents.
        Assert.AreEqual(1234.56m, MoneyRounding.ToCents(raw));
    }

    [TestMethod]
    public void Pdf_CanBeGenerated()
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var pdf = Document.Create(document =>
                document.Page(page =>
                {
                    page.Margin(40);
                    page.Content().Text("Prüfseite mit Umlauten: äöüß €");
                }))
            .GeneratePdf();

        Assert.IsTrue(pdf.Length > 500, "PDF is unexpectedly small.");
        CollectionAssert.AreEqual("%PDF"u8.ToArray(), pdf[..4]);
    }

    [TestMethod]
    public async Task Database_CanBeCreatedAndReached()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestDatabase.NewConnectionString())
            .Options;

        await using var context = new AppDbContext(options);
        try
        {
            await context.Database.EnsureCreatedAsync();

            Assert.IsTrue(await context.Database.CanConnectAsync());
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }
}
