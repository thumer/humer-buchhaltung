using System.Text.RegularExpressions;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Steuerwissen;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace HumerBuchhaltung.Infrastructure.Tests.Steuerwissen;

/// <summary>
/// Cutting a PDF into sections from its text layer: wrapped running text, headings set apart, a paragraph across a page, a
/// hyphenated word – every word stored once, in its order, nothing invented. And the pattern the database narrows the search
/// by. A generated PDF with invented text.
/// </summary>
[TestClass]
public sealed class UnterlagenTextTests
{
    private const double Zeile = 14;
    private const double Abstand = 30;

    /// <summary>A PDF from pages of lines; a line is placed one line height below the one before, or a gap below with <c>abgesetzt</c>.</summary>
    private static byte[] Pdf(params (bool Abgesetzt, string Text)[][] seiten)
    {
        var builder = new PdfDocumentBuilder();
        var schrift = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var zeilen in seiten)
        {
            var seite = builder.AddPage(PageSize.A4);
            var hoehe = 780.0;
            foreach (var (abgesetzt, text) in zeilen)
            {
                hoehe -= abgesetzt ? Abstand : Zeile;
                seite.AddText(text, 11, new PdfPoint(72, hoehe), schrift);
            }
        }

        return builder.Build();
    }

    private static readonly (bool, string)[] Seite1 =
    [
        (false, "Kapitel Eins"),
        (true, "Dies ist ein erfundener Absatz mit Zeilen"),
        (false, "die umbrochen sind und einen Pauschal-"),
        (false, "betrag nennen, dazu Umsatz- und"),
        (false, "Vorsteuer und weitere Testwoerter"),
        (false, "bis zum Ende des Absatzes."),
        (true, "Abschnitt Zwei"),
        (true, "Kurze Zeile"),
        (false, "ohne Punkt am Ende einer Zeile"),
        (false, "der auf der naechsten Seite"),
    ];

    private static readonly (bool, string)[] Seite2 =
    [
        (false, "weitergeht."),
        (false, "Noch ein Satz im selben Absatz steht hier."),
        (true, "Ein zweiter Absatz der zweiten Seite endet."),
    ];

    private static readonly (bool, string)[] Seite3 =
    [
        (false, "Kapitel Drei"),
        (true, "Der letzte erfundene Absatz hat zwei"),
        (false, "Zeilen und endet mit einem Punkt."),
        (true, "Ende der Unterlage"),
    ];

    private static IEnumerable<string> Woerter(string text) => text.Split([' ', '\n', '·'], StringSplitOptions.RemoveEmptyEntries);

    [TestMethod]
    public void AusPdf_KeepsEveryWordOnce_InItsOrder_JoinsWrappedLinesAndHyphens_AndFindsOnlyRealHeadings()
    {
        var abschnitte = UnterlagenText.AusPdf(Pdf(Seite1, Seite2, Seite3), CancellationToken.None, out var zuGross)!;

        // What a reader of the stored sections sees: each heading once where it begins, then the texts.
        var gelesen = new List<string>();
        string? vorige = null;
        foreach (var abschnitt in abschnitte)
        {
            if (abschnitt.Ueberschrift is { } ueberschrift && ueberschrift != vorige)
            {
                gelesen.AddRange(Woerter(ueberschrift));
            }

            vorige = abschnitt.Ueberschrift;
            gelesen.AddRange(Woerter(abschnitt.Text));
        }

        var erwartet = Seite1.Concat(Seite2).Concat(Seite3).SelectMany(zeile => Woerter(zeile.Item2)).ToList();
        erwartet[erwartet.IndexOf("Pauschal-")] = "Pauschalbetrag";
        erwartet.Remove("betrag");
        Assert.IsFalse(zuGross);
        CollectionAssert.AreEqual(erwartet, gelesen, string.Join(" ", gelesen));
        CollectionAssert.AreEqual(
            new[] { "Kapitel Eins", "Abschnitt Zwei", "Kapitel Drei" },
            abschnitte.Select(abschnitt => abschnitt.Ueberschrift).Where(ueberschrift => ueberschrift is not null).Distinct().ToArray(),
            "Only lines set apart before and after are headings – not a short wrapped line, not the last line of the Unterlage: " + string.Join(" | ", abschnitte.Select(abschnitt => $"{abschnitt.Seite}/{abschnitt.Ueberschrift}/{abschnitt.Text}")));
        StringAssert.Contains(abschnitte[0].Text, "Zeilen die umbrochen sind", "The lines of a paragraph are joined with a space.");
        StringAssert.Contains(abschnitte[0].Text, "Umsatz- und Vorsteuer", "A hyphen before „und“ stays.");
        Assert.IsTrue(abschnitte.Any(abschnitt => abschnitt.Seite == 1 && abschnitt.Text.Contains("naechsten Seite weitergeht.", StringComparison.Ordinal)), "A paragraph goes on across the page.");
        Assert.AreEqual(((string?)null, "Ende der Unterlage"), (abschnitte[^1].Ueberschrift, abschnitte[^1].Text), "A heading without text after it is text.");
    }

    [TestMethod]
    public void AusText_HeadingsInARow_AreKeptTogether_AndALastHeadingIsText()
    {
        var abschnitte = UnterlagenText.AusText("# Kapitel\n## Unterkapitel\n\nDer Text.\n\n# Nachwort");

        Assert.AreEqual(("Kapitel · Unterkapitel", "Der Text."), (abschnitte[0].Ueberschrift, abschnitte[0].Text));
        Assert.AreEqual(((string?)null, "Nachwort"), (abschnitte[^1].Ueberschrift, abschnitte[^1].Text), "A last heading is text of its own.");
    }

    [TestMethod]
    public void AusText_MoreThanTheMostSections_AreAllReturned_SoThatTheServiceRefusesThem()
    {
        var text = string.Join("\n", Enumerable.Range(1, UnterlagenText.MaxAbschnitte + 1).Select(nummer => $"# Teil {nummer}\n\nText {nummer}.\n"));

        var abschnitte = UnterlagenText.AusText(text);

        Assert.HasCount(UnterlagenText.MaxAbschnitte + 1, abschnitte, "Nothing is cut off silently.");
    }

    [TestMethod]
    public void Abschnitt_LongerThanAllowed_IsRefused_NotCut()
    {
        Assert.ThrowsExactly<ArgumentException>(() => UnterlageAbschnitt.Create(Guid.NewGuid(), Guid.NewGuid(), 1, null, null, new string('x', UnterlagenAbschnitt.MaxZeichen + 1)));
        Assert.ThrowsExactly<ArgumentException>(() => UnterlageAbschnitt.Create(Guid.NewGuid(), Guid.NewGuid(), 1, null, new string('x', UnterlagenAbschnitt.UeberschriftMaxLength + 1), "Text."));
    }

    /// <summary>What SQL Server does with a LIKE pattern, for the test: „%“ any run, „[…]“ one of, case ignored.</summary>
    private static bool Like(string text, string muster) =>
        Regex.IsMatch(text, "^" + Regex.Replace(muster, @"\[[^\]]+\]|%|[^\[%]+", teil => teil.Value == "%" ? ".*" : teil.Value.StartsWith('[') ? teil.Value : Regex.Escape(teil.Value)) + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    [TestMethod]
    [DataRow("Groesse der Grundstuecksflaeche", "Die Größe der Grundstücksfläche.")]
    [DataRow("Strasse", "In der Teststraße.")]
    [DataRow("Strasse", "In der Teststrasse.")]
    [DataRow("Dauer", "Die DAUER der Nutzung.")]
    [DataRow("Café Pauschale", "Im Cafe gilt die Pauschalen-Regel.")]
    [DataRow("Fuer Uebernachtung", "Für die Übernachtung.")]
    public void LikeMuster_MatchesEveryTextTheShareOfWordsFinds(string frage, string text)
    {
        var suchwoerter = SuchRegeln.Suchwoerter(frage);

        Assert.IsGreaterThan(0.0, SuchRegeln.Wortanteil(suchwoerter, text));
        foreach (var wort in suchwoerter.Where(wort => SuchRegeln.Wortanteil([wort], text) > 0))
        {
            Assert.IsTrue(Like(text, SuchRegeln.LikeMuster(wort)), $"{wort}: {SuchRegeln.LikeMuster(wort)}");
        }
    }

    [TestMethod]
    public void LikeMuster_LeavesOutTextsWithoutTheWord()
    {
        Assert.IsFalse(Like("Ein ganz anderer Text.", SuchRegeln.LikeMuster(SuchRegeln.Suchwoerter("Musterpauschale")[0])));
    }
}
