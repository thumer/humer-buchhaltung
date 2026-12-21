using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Infrastructure.Assistent;

namespace HumerBuchhaltung.Infrastructure.Tests.Assistent;

/// <summary>The checks of the settings and the stand-in for structured answers in demo mode.</summary>
[TestClass]
public sealed class AssistentEinstellungenTests
{
    [TestMethod]
    public void Fehler_DefaultsAreUsable_ButHalfSetUpOrZeroLimitsAreNot()
    {
        Assert.IsEmpty(new AssistentOptions().Fehler());
        Assert.IsEmpty(new AssistentOptions { Enabled = true, Endpoint = "https://beispiel.openai.azure.com/" }.Fehler());

        var fehler = new AssistentOptions { Enabled = true, MaxRunden = 0, MonatslimitTokens = -1, Timeout = TimeSpan.Zero }.Fehler();

        Assert.HasCount(4, fehler, string.Join(" | ", fehler));
        Assert.IsTrue(fehler.Any(entry => entry.Contains("Endpoint", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Fehler_CheapTier_DefaultsAreUsable_ButNoLimitNoEffortOrNegativePricesAreNot()
    {
        var vorgabe = new AssistentOptions();
        Assert.AreEqual((string.Empty, "none", 500_000L), (vorgabe.GuenstigesDeployment, vorgabe.GuenstigerReasoningEffort, vorgabe.MonatslimitTokensPostfach));
        Assert.IsEmpty(new AssistentOptions { GuenstigesDeployment = "gpt-6-luna", GuenstigePreise = new AssistentPreisOptions { EingabeJeMillion = 0.11m, AusgabeJeMillion = 0.55m, Stand = "Test" } }.Fehler());

        var fehler = new AssistentOptions
        {
            MonatslimitTokensPostfach = 0,
            GuenstigerReasoningEffort = " ",
            GuenstigePreise = new AssistentPreisOptions { AusgabeJeMillion = -1m },
        }.Fehler();

        Assert.HasCount(3, fehler, string.Join(" | ", fehler));
        Assert.IsTrue(fehler.Any(entry => entry.Contains("MonatslimitTokensPostfach", StringComparison.Ordinal)));
        Assert.IsTrue(fehler.Any(entry => entry.Contains("GuenstigerReasoningEffort", StringComparison.Ordinal)));
        Assert.IsTrue(fehler.Any(entry => entry.Contains("GuenstigePreise", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void GuenstigePreise_OwnWithADeploymentOfItsOwn_ElseTheStandardOnes()
    {
        var standard = new AssistentPreisOptions { EingabeJeMillion = 2.1877m, AusgabeJeMillion = 10.9384m, Stand = "Standard" };
        var guenstig = new AssistentPreisOptions { EingabeJeMillion = 0.11m, AusgabeJeMillion = 0.55m, Stand = "Günstig" };

        Assert.AreEqual("Günstig", new AssistentOptions { GuenstigesDeployment = "gpt-6-luna", Preise = standard, GuenstigePreise = guenstig }.GuenstigePreiseOderNichts?.Stand);
        Assert.AreEqual("Standard", new AssistentOptions { GuenstigesDeployment = " ", Preise = standard, GuenstigePreise = guenstig }.GuenstigePreiseOderNichts?.Stand, "The standard deployment answers, at its prices.");
        Assert.IsNull(new AssistentOptions { GuenstigesDeployment = "gpt-6-luna", Preise = standard }.GuenstigePreiseOderNichts, "A cheap deployment without prices is not priced at all.");
    }

    [TestMethod]
    public async Task DemoStandIn_AnswersAStructuredRequestByItsSchemaName_OrSaysItIsNotSetUp()
    {
        var modell = new DemoAssistentModell([new Antwort()]);

        var bekannt = await modell.StrukturiertAsync(new StrukturierteAnfrage("Prüfe.", "Daten", "pruefung", "{}", 100), CancellationToken.None);
        var unbekannt = await modell.StrukturiertAsync(new StrukturierteAnfrage("Ordne zu.", "Daten", "bank", "{}", 100), CancellationToken.None);

        Assert.AreEqual("""{"hinweise":[]}""", bekannt.Json);
        Assert.IsGreaterThan(0, bekannt.Verbrauch.Eingabe, "It counts like a call.");
        Assert.AreEqual(ModellProblem.NichtEingerichtet, unbekannt.Problem);
    }

    private sealed class Antwort : IDemoStrukturierteAntwort
    {
        public string SchemaName => "pruefung";

        public string Antworten(StrukturierteAnfrage anfrage) => """{"hinweise":[]}""";
    }
}
