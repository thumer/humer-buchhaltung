using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Rechnungen;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace HumerBuchhaltung.Infrastructure.Tests.Rechnungen;

/// <summary>
/// The layout of the invoice PDF for what the API tests read only as text: the order details under a commission line,
/// where the payment note stands, the letterhead, and that the preview's mark moves nothing. Every name, number and amount
/// is fictitious.
/// </summary>
[TestClass]
public sealed class RechnungPdfTests
{
    private static readonly Briefkopf Aussteller = new("Bernd Beispiel", null, "Musterweg 1", "4000 Musterdorf", "+43 000 000000", "bernd@example.invalid", null);

    [TestMethod]
    [DataRow(RechnungArt.Rechnung)]
    [DataRow(RechnungArt.Stornorechnung)]
    public void Render_WithoutOrderDetails_PrintsTheCommissionLineAlone(RechnungArt art)
    {
        var mit = Text(RechnungPdf.Render(Daten(1, art)));
        var ohne = Text(RechnungPdf.Render(Daten(1, art) with { AuftragsangabenDrucken = false }));

        Assert.Contains("Auftragssumme 20.000,00", mit);
        Assert.Contains("AB-118", mit);
        Assert.Contains("Vermittlungsprovision PV-Dach Musterhof", ohne);
        Assert.DoesNotContain("Auftragssumme", ohne);
        Assert.DoesNotContain("AB-118", ohne);
        Assert.DoesNotContain("Provision 3", ohne);
    }

    [TestMethod]
    public void Render_ThePaymentNoteIsLast_AfterTextAndSchlusstext()
    {
        var text = Text(RechnungPdf.Render(Daten(1)));

        var freierText = text.IndexOf("Leistung laut Vereinbarung.", StringComparison.Ordinal);
        var schluss = text.IndexOf("Vielen Dank für die gute Zusammenarbeit.", StringComparison.Ordinal);
        var zahlung = text.IndexOf("Bitte überweisen Sie", StringComparison.Ordinal);
        Assert.IsTrue(freierText > 0 && schluss > freierText && zahlung > schluss, text);
    }

    [TestMethod]
    public void Render_LetterheadPutsStreetAndPlaceOnLinesOfTheirOwn_AndNoSenderLineRepeatsIt()
    {
        using var document = PdfDocument.Open(RechnungPdf.Render(Daten(1)));
        var seite = document.GetPage(1);
        var woerter = seite.GetWords().ToList();

        var strasse = woerter.First(word => word.Text == "Musterweg");
        var ort = woerter.First(word => word.Text == "Musterdorf");
        Assert.IsGreaterThan(ort.BoundingBox.Bottom + 1, strasse.BoundingBox.Bottom, "„PLZ Ort“ stands on the line below the street.");
        Assert.DoesNotContain("·", Zeile(woerter, strasse), "No separator joins street and place.");

        // The country stands on a line of its own, under the place of the issuer and under the place of the recipient.
        var laender = woerter.Where(word => word.Text == "Österreich").OrderByDescending(word => word.BoundingBox.Bottom).ToList();
        Assert.HasCount(2, laender);
        Assert.AreEqual("Österreich", Zeile(woerter, laender[0]));
        Assert.IsGreaterThan(laender[0].BoundingBox.Bottom + 1, ort.BoundingBox.Bottom, "Under „PLZ Ort“ of the issuer.");
        var wels = woerter.First(word => word.Text == "Wels");
        Assert.IsGreaterThan(laender[1].BoundingBox.Bottom + 1, wels.BoundingBox.Bottom, "Under „PLZ Ort“ of the recipient.");
        Assert.IsLessThan(wels.BoundingBox.Left + 60, laender[1].BoundingBox.Left, "In the address of the recipient, not beside it.");

        // Telephone and e-mail follow, each on a line of its own.
        var telefon = woerter.First(word => word.Text == "Tel.");
        var email = woerter.First(word => word.Text == "bernd@example.invalid");
        Assert.IsGreaterThan(telefon.BoundingBox.Bottom + 1, laender[0].BoundingBox.Bottom);
        Assert.IsGreaterThan(email.BoundingBox.Bottom + 1, telefon.BoundingBox.Bottom, "The e-mail address stands on the line below the telephone.");
        Assert.AreEqual("bernd@example.invalid", Zeile(woerter, email));

        // The address of the issuer appears twice: in the letterhead and in the footer; never again above the recipient.
        Assert.AreEqual(2, woerter.Count(word => word.Text == "Musterweg"));
        Assert.DoesNotContain("Bernd Beispiel, Musterweg", seite.Text);
    }

    [TestMethod]
    public void Render_ThePaymentReferenceIsTheNumberAlone_AndTheFooterNamesNoTaxNumber()
    {
        var text = Text(RechnungPdf.Render(Daten(1)));

        Assert.Contains("mit dem Verwendungszweck „2026-001“.", text);
        Assert.DoesNotContain("„Rechnung 2026-001“", text);
        Assert.DoesNotContain("Steuernummer", text);
        Assert.DoesNotContain("Finanzamt", text);
        Assert.AreEqual("Bernd Beispiel · Musterweg 1, 4000 Musterdorf", RechnungPdf.Fusszeile(Aussteller));
        Assert.AreEqual("Bernd Beispiel (GesbR) · Musterweg 1, 4000 Musterdorf · UID ATU11223344", RechnungPdf.Fusszeile(Aussteller with { Rechtsform = "GesbR", Uid = "ATU11223344" }), "The UID of an issuer who has one stays: an invoice needs it.");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(60)]
    public void Render_AsPreview_IsMarkedOnEveryPage_AndBreaksExactlyLikeTheInvoice(int positionen)
    {
        using var rechnung = PdfDocument.Open(RechnungPdf.Render(Daten(positionen)));
        using var vorschau = PdfDocument.Open(RechnungPdf.Render(Daten(positionen) with { Vorschau = true }));

        Assert.AreEqual(rechnung.NumberOfPages, vorschau.NumberOfPages);
        for (var nummer = 1; nummer <= rechnung.NumberOfPages; nummer++)
        {
            var ohne = rechnung.GetPage(nummer).Letters.Select(Ort).ToList();
            var mit = vorschau.GetPage(nummer).Letters.ToList();
            var zeichen = mit.Where(letter => !Wasserzeichen(letter)).Select(Ort).ToList();

            var marke = mit.Where(Wasserzeichen).ToList();
            Assert.AreEqual("Vorschau", string.Concat(marke.Select(letter => letter.Value)), $"Page {nummer} carries the mark.");
            Assert.AreEqual(vorschau.GetPage(nummer).Width / 2, marke.Average(letter => letter.BoundingBox.Centroid.X), 20, "The mark is centred across the page.");
            Assert.AreEqual(vorschau.GetPage(nummer).Height / 2, marke.Average(letter => letter.BoundingBox.Centroid.Y), 20, "The mark is centred down the page.");
            CollectionAssert.AreEqual(ohne, zeichen, $"Page {nummer}: every letter stands where it stands on the invoice.");
        }

        Assert.IsFalse(rechnung.GetPages().SelectMany(page => page.Letters).Any(Wasserzeichen));
        if (positionen > 1)
        {
            Assert.IsGreaterThanOrEqualTo(2, rechnung.NumberOfPages, "Sixty lines run over more than one page.");
        }
    }

    private static bool Wasserzeichen(Letter letter) => letter.FontSize > 40 || letter.PointSize > 40;

    private static string Ort(Letter letter) =>
        FormattableString.Invariant($"{letter.Value}@{letter.StartBaseLine.X:F2},{letter.StartBaseLine.Y:F2}");

    private static string Zeile(IReadOnlyList<Word> woerter, Word wort) =>
        string.Join(' ', woerter.Where(other => Math.Abs(other.BoundingBox.Bottom - wort.BoundingBox.Bottom) < 1).OrderBy(other => other.BoundingBox.Left).Select(other => other.Text));

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }

    private static RechnungPdfDaten Daten(int positionen, RechnungArt art = RechnungArt.Rechnung)
    {
        var zeilen = Enumerable.Range(1, positionen)
            .Select(nr => new RechnungPdfPosition(nr, nr == 1 ? "Vermittlungsprovision PV-Dach Musterhof" : $"Beratungsstunde {nr}", 1m, null, art == RechnungArt.Stornorechnung ? -600m : 600m, "AB-118", 20_000m, 3m))
            .ToList();
        var betraege = Rechnungsbetraege.Berechnen([.. zeilen.Select(zeile => new RechnungsPositionWerte(zeile.Menge, zeile.Einzelpreis, 0m))]);
        return new RechnungPdfDaten(
            Guid.CreateVersion7(),
            art,
            art == RechnungArt.Stornorechnung ? "2026-002" : "2026-001",
            new DateOnly(2026, 12, 15),
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            new DateOnly(2026, 12, 29),
            "Vermittlungsprovision November 2026",
            "Leistung laut Vereinbarung.",
            "Vielen Dank für die gute Zusammenarbeit.",
            Aussteller,
            new RechnungEmpfaenger("Anlagenbau Muster GmbH", "z. Hd. Buchhaltung", "Industriestraße 3", "4600", "Wels", "AT", "ATU11223344"),
            UmsatzsteuerStatus.Kleinunternehmer,
            "Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994",
            zeilen,
            betraege,
            new Zahlungskonto("AT611904300234573201", null, null, "Bernd Beispiel"),
            art == RechnungArt.Stornorechnung ? "2026-001" : null,
            art == RechnungArt.Stornorechnung ? new DateOnly(2026, 12, 15) : null,
            new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
    }
}
