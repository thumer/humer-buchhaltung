using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Infrastructure.Tests.Start;

/// <summary>Every hint and every case of a Pflichtveranlagung of the Fachkern has a German sentence of its own.</summary>
[TestClass]
public sealed class VeranlagungTexteTests
{
    private const string HinweisFallback = "Bitte diesen Punkt ansehen.";
    private const string PflichtgrundFallback = "Ein Fall der Pflichtveranlagung.";

    [TestMethod]
    public void Hinweis_EveryCode_HasItsOwnSentence()
    {
        foreach (var code in Enum.GetValues<VeranlagungHinweisCode>())
        {
            var ohne = VeranlagungTexte.Hinweis(new VeranlagungHinweis(code, PruefSchwere.BitteAnsehen), null, null);
            var mit = VeranlagungTexte.Hinweis(new VeranlagungHinweis(code, PruefSchwere.BitteAnsehen, VeranlagungZeile.Fachliteratur, null, 1_234.5m), "Fachliteratur", "Fachbuch");

            Assert.AreNotEqual(HinweisFallback, ohne, $"{code} has no sentence.");
            Assert.AreNotEqual(HinweisFallback, mit, $"{code} has no sentence.");
            Assert.EndsWith(".", ohne, $"{code}: a whole sentence.");
        }
    }

    [TestMethod]
    public void Hinweis_WithAnAmount_ShowsItAsTheScreensDo()
    {
        var text = VeranlagungTexte.Hinweis(new VeranlagungHinweis(VeranlagungHinweisCode.MobiliarVortragBleibt, PruefSchwere.BitteAnsehen, VeranlagungZeile.ErgonomischesMobiliar, null, 189m), "Ergonomisch geeignetes Mobiliar", null);

        StringAssert.Contains(text, "ein Vortrag von 189,00 €");
    }

    [TestMethod]
    public void Pflichtgrund_EveryCase_HasItsOwnSentence()
    {
        foreach (var grund in Enum.GetValues<PflichtveranlagungGrund>())
        {
            Assert.AreNotEqual(PflichtgrundFallback, VeranlagungTexte.Pflichtgrund(grund), $"{grund} has no sentence.");
        }
    }

    [TestMethod]
    public void Texte_2024_SayHomeoffice_LaterYearsTelearbeit()
    {
        var homeoffice = Regelwerke.ForJahr(2024).Veranlagung!.Telearbeit!.Begriffe;
        var telearbeit = Regelwerke.ForJahr(2025).Veranlagung!.Telearbeit!.Begriffe;
        static string Text(VeranlagungHinweisCode code, TelearbeitBegriffe begriffe) =>
            VeranlagungTexte.Hinweis(new VeranlagungHinweis(code, PruefSchwere.Hinweis, null, null, 150m), null, null, begriffe);

        Assert.AreEqual("Die Differenz zum Homeoffice-Pauschale (150,00 €) berücksichtigt das Finanzamt automatisch aus dem Lohnzettel. Bitte nicht eintragen.", Text(VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch, homeoffice));
        Assert.AreEqual("Die Differenz zur Telearbeitspauschale (150,00 €) berücksichtigt das Finanzamt automatisch aus dem Lohnzettel. Bitte nicht eintragen.", Text(VeranlagungHinweisCode.TelearbeitDifferenzAutomatisch, telearbeit));
        StringAssert.Contains(Text(VeranlagungHinweisCode.DigitaleArbeitsmittelGekuerzt, homeoffice), "um das Homeoffice-Pauschale gekürzt");
        StringAssert.Contains(Text(VeranlagungHinweisCode.MobiliarZuWenigTelearbeitstage, homeoffice), "die nötigen Homeoffice-Tage laut Lohnzettel");
        Assert.AreEqual("Der Arbeitgeber hat mehr Homeoffice-Pauschale steuerfrei ausgezahlt, als zusteht.", VeranlagungTexte.Pflichtgrund(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch, homeoffice));
        Assert.AreEqual("Der Arbeitgeber hat mehr Telearbeitspauschale steuerfrei ausgezahlt, als zusteht.", VeranlagungTexte.Pflichtgrund(PflichtveranlagungGrund.TelearbeitspauschaleZuHoch));
    }

    [TestMethod]
    public void Offen_NamesTheYear()
    {
        Assert.AreEqual("Veranlagung 2025 offen", VeranlagungTexte.Offen(VeranlagungOffenArt.Offen, 2025));
        Assert.AreEqual("Lohnzettel 2025 fehlt", VeranlagungTexte.Offen(VeranlagungOffenArt.LohnzettelFehlt, 2025));
    }
}
