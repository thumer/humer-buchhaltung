using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Steuerwissen;

namespace HumerBuchhaltung.Infrastructure.Tests.Steuerwissen;

/// <summary>Cutting a text into sections, the search by words and vectors, and the duty to cite. Invented texts only.</summary>
[TestClass]
public sealed class SteuerwissenRegelnTests
{
    [TestMethod]
    public void AusText_FollowsTheHeadings_AndKeepsSectionsShort()
    {
        var lang = string.Join(" ", Enumerable.Repeat("Ein erfundener Satz über die Musterpauschale.", 60));

        var abschnitte = UnterlagenText.AusText($"# Einleitung\n\nErster Absatz.\n\n## Höhe\n\n{lang}\n\nLetzter Absatz.");

        Assert.AreEqual(("Einleitung", "Erster Absatz."), (abschnitte[0].Ueberschrift, abschnitte[0].Text));
        Assert.IsTrue(abschnitte.Skip(1).All(abschnitt => abschnitt.Ueberschrift == "Höhe"));
        Assert.IsTrue(abschnitte.All(abschnitt => abschnitt.Text.Length <= Domain.Steuerwissen.UnterlagenAbschnitt.MaxZeichen));
        Assert.IsTrue(abschnitte.Last().Text.EndsWith("Letzter Absatz.", StringComparison.Ordinal));
        Assert.IsNull(abschnitte[0].Seite);
    }

    [TestMethod]
    public void AusPdf_WithoutTextLayer_IsNull_AndBrokenFilesToo()
    {
        Assert.IsNull(UnterlagenText.AusPdf("%PDF-1.4 kaputt"u8.ToArray(), CancellationToken.None, out _));
    }

    [TestMethod]
    public void Wortanteil_IgnoresFillerWords_CaseAndUmlauts()
    {
        var woerter = SuchRegeln.Suchwoerter("Wie hoch ist die Musterpauschale für Überstunden 2026?");

        CollectionAssert.AreEquivalent(new[] { "musterpauschal", "uberstund" }, woerter.ToArray());
        Assert.AreEqual(1.0, SuchRegeln.Wortanteil(woerter, "Die MUSTERPAUSCHALEN für ueberstunden"), 0.001);
        Assert.AreEqual(0.0, SuchRegeln.Wortanteil(woerter, "Etwas ganz anderes."), 0.001);
    }

    [TestMethod]
    public void Vectors_RoundTripAsBytes_AndCompareByCosine()
    {
        var vektor = AzureOpenAiAssistentModell.Einheit([3f, 4f]);

        var bytes = SuchRegeln.AlsBytes(vektor);

        CollectionAssert.AreEqual(vektor, SuchRegeln.AusBytes(bytes));
        Assert.AreEqual(1.0, SuchRegeln.Aehnlichkeit(vektor, bytes)!.Value, 0.0001);
        Assert.IsNull(SuchRegeln.Aehnlichkeit([1f, 0f, 0f], bytes), "Vectors of another length do not compare.");
    }

    [TestMethod]
    public void MitBelegpflicht_MarksAnAnswerWithoutCitationOfAUnterlage_OnlyWhenTheToolWasUsed()
    {
        var unterlage = new AssistentVerweis("V1", VerweisArt.Unterlage, "x:1", "Beispiel", 2026);
        var buchung = new AssistentVerweis("V2", VerweisArt.Buchung, "y", "RE-1", 2026);

        Assert.AreEqual("Text", AssistentRegeln.MitBelegpflicht("Text", [unterlage], belegpflicht: true));
        Assert.EndsWith(AssistentRegeln.AusAllgemeinemWissen, AssistentRegeln.MitBelegpflicht("Text", [buchung], belegpflicht: true));
        Assert.AreEqual("Text", AssistentRegeln.MitBelegpflicht("Text", [], belegpflicht: false));
    }

    [TestMethod]
    public async Task DemoStandIn_MakesTheSameVectorForTheSameText_UnitLength()
    {
        var modell = new DemoAssistentModell([], Microsoft.Extensions.Options.Options.Create(new AssistentOptions()));

        var antwort = await modell.EinbettenAsync(new EinbettungsAnfrage("Test", ["Die Musterpauschale beträgt", "Die Musterpauschale beträgt"]), CancellationToken.None);

        CollectionAssert.AreEqual(antwort.Vektoren![0], antwort.Vektoren[1]);
        Assert.HasCount(new AssistentOptions().EmbeddingDimensionen, antwort.Vektoren[0], "As long as the vectors of the service, so that none counts as of another length.");
        Assert.AreEqual(1.0, Math.Sqrt(antwort.Vektoren[0].Sum(wert => (double)wert * wert)), 0.0001);
    }
}
