using System.Globalization;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Regelwerk;

[TestClass]
public sealed class SteuerschluesselWahlTests
{
    private static readonly Jahresregelwerk Jahr2026 = Regelwerke.ForJahr(2026);

    [TestMethod]
    [DataRow("96.80", "19.36", "VSt20")]
    [DataRow("38.18", "3.82", "VSt10")]
    public void NachBetraegen_Ausgabe_ChoosesTheRateTheAmountsImply(string netto, string steuer, string expected)
    {
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Ausgabe, decimal.Parse(netto, CultureInfo.InvariantCulture), decimal.Parse(steuer, CultureInfo.InvariantCulture), null);

        Assert.AreEqual(expected, treffer.Schluessel!.Code);
        Assert.IsEmpty(treffer.Befunde, string.Join(", ", treffer.Befunde));
    }

    [TestMethod]
    public void NachBetraegen_CentDifference_KeepsTheKey_AndSaysSo()
    {
        // 14.08 × 20 % = 2.82 (2.816); a receipt that prints 2.81 still fits 20 %.
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Ausgabe, 14.08m, 2.81m, 20m);

        Assert.AreEqual("VSt20", treffer.Schluessel!.Code);
        Assert.AreEqual(2.82m, treffer.GerechneteUmsatzsteuer);
        CollectionAssert.AreEqual(new[] { SteuerschluesselBefund.CentDifferenz }, treffer.Befunde.ToArray());
    }

    [TestMethod]
    public void NachBetraegen_StatedRateThatTheAmountsContradict_IsReported()
    {
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Einnahme, 100m, 20m, 10m);

        Assert.AreEqual("USt20", treffer.Schluessel!.Code);
        CollectionAssert.Contains(treffer.Befunde.ToArray(), SteuerschluesselBefund.SatzWeichtAb);
    }

    [TestMethod]
    public void NachBetraegen_NoFittingRate_FallsBackToTheStatedOne_OnlyAsAProposal()
    {
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Ausgabe, 100m, 15m, 20m);

        Assert.AreEqual("VSt20", treffer.Schluessel!.Code);
        CollectionAssert.AreEqual(new[] { SteuerschluesselBefund.PasstZuKeinemSatz }, treffer.Befunde.ToArray());
    }

    [TestMethod]
    public void NachBetraegen_TwentyPercentEinnahme_NeverLandsOnAKeyReservedForTheEigenverbrauch()
    {
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Einnahme, 250.00m, 50.00m, 20m);
        var ohneSatz = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Einnahme, 250.00m, 50.00m, null);

        Assert.AreEqual("USt20", treffer.Schluessel!.Code);
        Assert.AreEqual("USt20", ohneSatz.Schluessel!.Code);
    }

    [TestMethod]
    public void Waehlbar_LeavesOutRestrictedKeysAndTheErwerb()
    {
        var einnahmen = SteuerschluesselWahl.Waehlbar(Jahr2026, KategorieKind.Einnahme).Select(key => key.Code).ToArray();
        var ausgaben = SteuerschluesselWahl.Waehlbar(Jahr2026, KategorieKind.Ausgabe).Select(key => key.Code).ToArray();

        CollectionAssert.DoesNotContain(einnahmen, "EVUSt20");
        CollectionAssert.DoesNotContain(einnahmen, "EVohneUSt");
        CollectionAssert.DoesNotContain(ausgaben, "IGE20");
        CollectionAssert.Contains(einnahmen, "USt20");
        CollectionAssert.Contains(ausgaben, "VSt20");
    }

    [TestMethod]
    public void NachBetraegen_NoFittingRate_NeverFallsBackToARestrictedKey()
    {
        var treffer = SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Einnahme, 100m, 15m, 20m);

        Assert.AreEqual("USt20", treffer.Schluessel!.Code);
    }

    [TestMethod]
    public void NachBetraegen_WithoutUmsatzsteuer_IsNotDecidedHere()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => SteuerschluesselWahl.NachBetraegen(Jahr2026, KategorieKind.Ausgabe, 100m, 0m, null));
    }
}
