using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Infrastructure.Export;

namespace HumerBuchhaltung.Infrastructure.Tests.Export;

/// <summary>The exported Einnahmen-Ausgaben-Rechnung of a Kleinunternehmer does not call its gross Ausgaben „Netto“.</summary>
[TestClass]
public sealed class AusgabenBasisTests
{
    [TestMethod]
    public void BetragSpalte_IsNetto_OnlyWhileTheVorsteuerIsDeducted()
    {
        Assert.AreEqual("Netto", ExportText.BetragSpalte(Vorsteuerabzug.Ja));
        Assert.AreEqual("Betrag", ExportText.BetragSpalte(Vorsteuerabzug.Nein));
        Assert.AreEqual("Betrag", ExportText.BetragSpalte(Vorsteuerabzug.Teilweise));
    }

    [TestMethod]
    public void AusgabenBasis_SaysWhyAKleinunternehmerCountsGross_AndNothingOtherwise()
    {
        Assert.IsNull(ExportText.AusgabenBasis(Vorsteuerabzug.Ja));
        Assert.AreEqual("Als Kleinunternehmer zählen Ausgaben mit der Umsatzsteuer (brutto), weil keine Vorsteuer abgezogen wird.", ExportText.AusgabenBasis(Vorsteuerabzug.Nein));
        StringAssert.Contains(ExportText.AusgabenBasis(Vorsteuerabzug.Teilweise), "als Kleinunternehmer bezahlt");
    }
}
