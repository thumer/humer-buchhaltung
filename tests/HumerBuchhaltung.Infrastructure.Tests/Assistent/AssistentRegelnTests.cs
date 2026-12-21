using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent;

namespace HumerBuchhaltung.Infrastructure.Tests.Assistent;

/// <summary>The rules of the Assistent without database or service: citations, titles, cost, limits of tool results.</summary>
[TestClass]
public sealed class AssistentRegelnTests
{
    private static readonly AssistentVerweis Buchung = new("V1", VerweisArt.Buchung, "0193a5f0-0000-7000-8000-000000000001", "RE-2026-0262, Elektro Probe", 2026);
    private static readonly AssistentVerweis Uva = new("V2", VerweisArt.Uva, "2026-Q3", "UVA 3. Quartal 2026", 2026);

    [TestMethod]
    public void Zitate_KeepOnlyMarksOfVorgaengeTheToolsReturned()
    {
        var (text, zitiert) = AssistentRegeln.Zitate("Siehe [V2] und [V1, V2] sowie [V5] und [K1].", [Buchung, Uva]);

        Assert.AreEqual("Siehe [V2] und [V1][V2] sowie und .", text);
        CollectionAssert.AreEqual(new[] { Uva, Buchung }, zitiert.ToArray(), "In the order of the first mark.");
    }

    [TestMethod]
    public void Zitate_WithoutAnyToolResult_LeaveNoLink()
    {
        var (text, zitiert) = AssistentRegeln.Zitate("Die Buchung [V1] ist erfunden.", []);

        Assert.AreEqual("Die Buchung ist erfunden.", text);
        Assert.IsEmpty(zitiert);
    }

    [TestMethod]
    public void OhneMarken_ReplacesMarksOfAnEarlierAnswerByTheirNames()
    {
        Assert.AreEqual("Vorsteuer laut (UVA 3. Quartal 2026).", AssistentRegeln.OhneMarken("Vorsteuer laut [V2].", [Uva]));
    }

    [TestMethod]
    public void TitelAus_TakesTheFirstLine_ShortenedAtAWord()
    {
        Assert.AreEqual("Wie viel Vorsteuer?", AssistentRegeln.TitelAus("Wie viel Vorsteuer?\nUnd sonst?"));
        Assert.AreEqual("Welche Buchungen des Jahres 2026 haben keinen Beleg und …", AssistentRegeln.TitelAus("Welche Buchungen des Jahres 2026 haben keinen Beleg und warum fehlen sie eigentlich?"));
    }

    [TestMethod]
    public void Euro_CountsCachedInputAtItsOwnPrice_AndWithoutPricesThereIsNone()
    {
        var preise = new AssistentPreise(2.1877m, 0.1094m, 10.9384m, "Testpreise");

        Assert.AreEqual(4.43m, AssistentRegeln.Euro(1_500_000, 500_000, 200_000, preise), "1 Mio. × 2,1877 + 0,5 Mio. × 0,1094 + 0,2 Mio. × 10,9384.");
        Assert.IsNull(AssistentRegeln.Euro(1_000, 0, 1_000, null));
    }

    [TestMethod]
    public void Euro_VectorsAtTheirOwnPrice()
    {
        var preise = new AssistentPreise(2.1877m, 0.1094m, 10.9384m, "Testpreise", EinbettungJeMillion: 0.12m);

        Assert.AreEqual(2.55m, AssistentRegeln.Euro(1_000_000, 0, 0, preise, einbettung: 3_000_000), "1 Mio. × 2,1877 + 3 Mio. Tokens für Vektoren × 0,12.");
    }

    [TestMethod]
    public void Euro_CheapTierAtItsOwnPrices_RoundedOnceFromTheSum()
    {
        var preise = new AssistentPreise(2.1877m, 0.1094m, 10.9384m, "Testpreise");
        var guenstigePreise = new AssistentPreise(0.11m, 0.03m, 0.55m, "Testpreise günstig");

        Assert.AreEqual(
            3.68m,
            AssistentRegeln.Euro(1_000_000, 0, 0, preise, guenstig: new GuenstigeTokens(10_000_000, 2_000_000, 1_000_000, guenstigePreise)),
            "1 Mio. × 2,1877 + 8 Mio. × 0,11 + 2 Mio. gecacht × 0,03 + 1 Mio. × 0,55.");
        Assert.AreEqual(
            0.01m,
            AssistentRegeln.Euro(2_000, 0, 0, preise, guenstig: new GuenstigeTokens(40_000, 0, 0, guenstigePreise)),
            "0,0044 € and 0,0044 € make a cent together, though each alone rounds to nothing.");
    }

    [TestMethod]
    public void Euro_CheapTierWithoutPrices_IsLeftOut_AndAloneItStillCounts()
    {
        var preise = new AssistentPreise(2.1877m, 0.1094m, 10.9384m, "Testpreise");
        var guenstigePreise = new AssistentPreise(0.11m, 0.03m, 0.55m, "Testpreise günstig");

        Assert.AreEqual(2.19m, AssistentRegeln.Euro(1_000_000, 0, 0, preise, guenstig: new GuenstigeTokens(10_000_000, 0, 1_000_000, null)), "Tokens without a price are not guessed at.");
        Assert.AreEqual(0.11m, AssistentRegeln.Euro(1_000, 0, 1_000, null, guenstig: new GuenstigeTokens(1_000_000, 0, 0, guenstigePreise)), "The part that has prices counts.");
        Assert.IsNull(AssistentRegeln.Euro(1_000, 0, 1_000, null, guenstig: new GuenstigeTokens(1_000_000, 0, 0, null)));
    }

    [TestMethod]
    public void Kuerzen_ALongToolResult_SaysSoAndStaysJson()
    {
        var lang = "{\"liste\":\"" + new string('x', 500) + "\"}";

        var gekuerzt = AssistentLauf.Kuerzen(lang, 100);

        using var document = System.Text.Json.JsonDocument.Parse(gekuerzt);
        StringAssert.Contains(document.RootElement.GetProperty("gekuerzt").GetString(), "zu lang");
        Assert.AreEqual(100, document.RootElement.GetProperty("anfang").GetString()!.Length);
        Assert.AreEqual("{}", AssistentLauf.Kuerzen("{}", 100));
    }
}
