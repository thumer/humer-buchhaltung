using System.Text.Json;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace HumerBuchhaltung.Infrastructure.Tests.Steuerwissen;

/// <summary>
/// The rules for scans: which PDF is read by text recognition, how the Markdown of the service is split into pages and
/// cleaned, and that its sections keep their pages. Generated PDFs and invented Markdown in the form the service documents.
/// </summary>
[TestClass]
public sealed class ErkannterTextTests
{
    private const string Satz = "Dieser erfundene Absatz steht fuer Text, den ein PDF in seiner Textschicht hat.";

    /// <summary>A PDF whose pages hold the given lines; an empty page has none (a scanned page has only a picture).</summary>
    private static byte[] Pdf(params string[][] seiten)
    {
        var builder = new PdfDocumentBuilder();
        var schrift = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var zeilen in seiten)
        {
            var seite = builder.AddPage(PageSize.A4);
            var hoehe = 780.0;
            foreach (var zeile in zeilen)
            {
                hoehe -= 14;
                seite.AddText(zeile, 11, new PdfPoint(72, hoehe), schrift);
            }
        }

        return builder.Build();
    }

    [TestMethod]
    [DataRow(new int[0], true, DisplayName = "No page")]
    [DataRow(new[] { 10, 15 }, true, DisplayName = "Less than 40 characters in all")]
    [DataRow(new[] { 30, 30 }, false, DisplayName = "Little text, but every page has some")]
    [DataRow(new[] { 500, 0, 500, 500 }, true, DisplayName = "A quarter of the pages without text")]
    [DataRow(new[] { 500, 0, 500, 500, 500 }, false, DisplayName = "One empty page in five: the text layer stands")]
    [DataRow(new[] { 500, 19, 19, 500, 500, 500, 500, 500 }, true, DisplayName = "19 characters count as without text")]
    [DataRow(new[] { 500, 20, 20, 500, 500, 500, 500, 500 }, false, DisplayName = "20 characters count as text")]
    public void IstScan_ByTheShareOfPagesWithoutText(int[] zeichenJeSeite, bool scan)
    {
        Assert.AreEqual(scan, ErkannterText.IstScan(zeichenJeSeite));
    }

    [TestMethod]
    public void PdfLesen_TextLayer_IsNoScan_AndKeepsItsSections()
    {
        var lesung = UnterlagenText.PdfLesen(Pdf([Satz], [Satz]), CancellationToken.None, out var zuGross)!;

        Assert.IsFalse(zuGross);
        Assert.IsFalse(lesung.Scan);
        Assert.AreEqual(2, lesung.Seiten);
        CollectionAssert.AreEqual(new int?[] { 1, 2 }, lesung.Abschnitte.Select(abschnitt => abschnitt.Seite).ToArray());
    }

    [TestMethod]
    public void PdfLesen_PagesWithoutText_IsAScan_WithItsPageCount_AndNoSections()
    {
        var lesung = UnterlagenText.PdfLesen(Pdf([], [], []), CancellationToken.None, out _)!;

        Assert.IsTrue(lesung.Scan);
        Assert.AreEqual(3, lesung.Seiten);
        Assert.AreEqual(0, lesung.Abschnitte.Count);
    }

    [TestMethod]
    public void PdfLesen_MixedPdf_HalfScanned_IsAScan_ButKeepsItsTextLayerForWhenRecognitionIsRefused()
    {
        var lesung = UnterlagenText.PdfLesen(Pdf([Satz], [], [Satz], []), CancellationToken.None, out _)!;

        Assert.IsTrue(lesung.Scan);
        Assert.AreEqual(2, lesung.Abschnitte.Count);
    }

    [TestMethod]
    public void PdfLesen_OneBlankPageInMany_IsNoScan()
    {
        var lesung = UnterlagenText.PdfLesen(Pdf([Satz], [], [Satz], [Satz], [Satz]), CancellationToken.None, out _)!;

        Assert.IsFalse(lesung.Scan);
    }

    [TestMethod]
    public void Absaetze_RemovesPageMarks_TurnsTablesIntoRows_KeepsFigureTextAndHeadings_TakesBackEscapes()
    {
        const string Markdown = """
            <!-- PageHeader="Beispielverlag · Musterheft" -->

            # Erfundene Überschrift

            Ein Absatz, der über
            zwei Zeilen geht und \*Sternchen\* sowie 3 \# Rauten enthält.

            - erster Punkt
            - zweiter Punkt

            <table>
            <caption>Tabelle 1: Beispiele</caption>
            <tr><th>Posten</th><th>Betrag</th></tr>
            <tr><td rowspan="2">Arbeitsmittel &amp; Bücher</td><td>120,00 €</td></tr>
            <tr><td>80,00 €</td></tr>
            </table>

            ![Stempel eines Beispielamts](figures/1.1)
            ![QRCode](barcodes/1.2 "https://beispiel.invalid/code")

            ☒ angekreuzt ☐ leer

            <!-- PageFooter="Seite 1 von 1" -->
            <!-- PageNumber="1" -->
            <!-- PageBreak -->
            """;

        var absaetze = ErkannterText.Absaetze(Markdown);

        CollectionAssert.AreEqual(
            new[]
            {
                "# Erfundene Überschrift",
                "Ein Absatz, der über zwei Zeilen geht und *Sternchen* sowie 3 # Rauten enthält.",
                "- erster Punkt",
                "- zweiter Punkt",
                "Tabelle 1: Beispiele",
                "Posten | Betrag",
                "Arbeitsmittel & Bücher | 120,00 €",
                "80,00 €",
                "Stempel eines Beispielamts",
                "☒ angekreuzt ☐ leer",
            },
            absaetze.Select(absatz => absatz.Ueberschrift ? "# " + absatz.Text : absatz.Text).ToArray());
        Assert.IsFalse(absaetze.Any(absatz => absatz.Text.Contains("Seite 1 von 1", StringComparison.Ordinal) || absatz.Text.Contains("Beispielverlag", StringComparison.Ordinal)), "Header and footer go.");
        Assert.IsFalse(absaetze.Any(absatz => absatz.Text.Contains("beispiel.invalid", StringComparison.Ordinal)), "A barcode goes.");
    }

    [TestMethod]
    public void Absaetze_EscapedHashAtTheStart_IsText_AndAnOverlongHeadingIsText()
    {
        var lang = new string('x', 301);

        var absaetze = ErkannterText.Absaetze($"\\# 12 ist keine Überschrift\n\n# {lang}");

        Assert.AreEqual(2, absaetze.Count);
        Assert.IsFalse(absaetze[0].Ueberschrift);
        Assert.AreEqual("# 12 ist keine Überschrift", absaetze[0].Text);
        Assert.IsFalse(absaetze[1].Ueberschrift, "Nothing of a heading too long for its field is lost.");
    }

    [TestMethod]
    public void Seiten_BySpans_InUtf16_KeepPageNumbers_AndLeaveOutPagesBeyondTheMost()
    {
        // „𝔄“ takes two UTF-16 units: the spans of the service count them, as .NET strings do.
        const string Erste = "# 𝔄 Erste Seite\n\nText der ersten Seite.";
        const string Zweite = "Text der zweiten Seite.";
        const string Dritte = "Text der dritten Seite.";
        var markdown = $"{Erste}\n<!-- PageBreak -->\n{Zweite}\n<!-- PageBreak -->\n{Dritte}";
        var json = JsonSerializer.Serialize(new
        {
            contents = new[]
            {
                new
                {
                    markdown,
                    startPageNumber = 4,
                    pages = new[]
                    {
                        new { pageNumber = 4, spans = new[] { new { offset = 0, length = Erste.Length } } },
                        new { pageNumber = 5, spans = new[] { new { offset = markdown.IndexOf(Zweite, StringComparison.Ordinal), length = Zweite.Length } } },
                        new { pageNumber = 6, spans = new[] { new { offset = markdown.IndexOf(Dritte, StringComparison.Ordinal), length = Dritte.Length } } },
                    },
                },
            },
        });
        using var result = JsonDocument.Parse(json);

        var seiten = ErkannterText.Seiten(result.RootElement, maxSeiten: 5);

        CollectionAssert.AreEqual(new[] { 4, 5 }, seiten.Select(seite => seite.Nummer).ToArray());
        Assert.AreEqual(Erste, seiten[0].Markdown);
        Assert.AreEqual(Zweite, seiten[1].Markdown);
    }

    [TestMethod]
    public void Seiten_WithoutSpans_SplitAtPageBreaks_CountedFromTheFirstPage()
    {
        using var result = JsonDocument.Parse("""{ "contents": [{ "markdown": "Erste\n<!-- PageBreak -->\nZweite", "startPageNumber": 2 }] }""");

        var seiten = ErkannterText.Seiten(result.RootElement, maxSeiten: 200);

        CollectionAssert.AreEqual(new[] { 2, 3 }, seiten.Select(seite => seite.Nummer).ToArray());
        StringAssert.Contains(seiten[1].Markdown, "Zweite");
    }

    [TestMethod]
    public void Seiten_SpansOutsideTheText_FallBackToPageBreaks()
    {
        using var result = JsonDocument.Parse("""{ "contents": [{ "markdown": "Kurz", "pages": [{ "pageNumber": 1, "spans": [{ "offset": 2, "length": 40 }] }] }] }""");

        var seiten = ErkannterText.Seiten(result.RootElement, maxSeiten: 200);

        Assert.AreEqual("Kurz", seiten.Single().Markdown);
    }

    [TestMethod]
    public void AusSeiten_CutsLikeEveryText_ANewSectionAtEachPage_WithItsNumber()
    {
        var abschnitte = UnterlagenText.AusSeiten(
        [
            new ErkannteSeite(1, "# Kapitel eins\n\nErster erfundener Absatz.\n\n<!-- PageBreak -->"),
            new ErkannteSeite(2, "Zweiter erfundener Absatz.\n\n<table><tr><td>A</td><td>1</td></tr></table>"),
        ]);

        Assert.AreEqual(2, abschnitte.Count);
        Assert.AreEqual(1, abschnitte[0].Seite);
        Assert.AreEqual("Kapitel eins", abschnitte[0].Ueberschrift);
        Assert.AreEqual("Erster erfundener Absatz.", abschnitte[0].Text);
        Assert.AreEqual(2, abschnitte[1].Seite);
        Assert.AreEqual("Zweiter erfundener Absatz.\n\nA | 1", abschnitte[1].Text);
    }

    [TestMethod]
    public void AusSeiten_NothingButPageMarks_GivesNoSection()
    {
        var abschnitte = UnterlagenText.AusSeiten([new ErkannteSeite(1, "<!-- PageNumber=\"1\" -->\n<!-- PageBreak -->"), new ErkannteSeite(2, "  ")]);

        Assert.AreEqual(0, abschnitte.Count);
    }
}
