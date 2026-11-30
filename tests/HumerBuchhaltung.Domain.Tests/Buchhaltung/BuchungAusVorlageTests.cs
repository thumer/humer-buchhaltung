using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class BuchungAusVorlageTests
{
    private static readonly Guid Partner = Guid.NewGuid();
    private static readonly Guid Kategorie = Guid.NewGuid();
    private static readonly Guid Anlage = Guid.NewGuid();

    private static Vorlage Mobilfunk(string schluessel = "VSt20", decimal brutto = 71.82m) =>
        Vorlage.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new VorlageData("Mobilfunk und Datentarif", BuchungArt.Ausgabe, Partner, Kategorie, schluessel, Rhythmus.Quartal, brutto, Zahlungsweg.Bank, Anlage, 40m, new DateOnly(2026, 1, 1), true, null));

    [TestMethod]
    public void Erstellen_FillsEverythingButTheBelegnummer_AndSplitsTheGrossAmountByTheRate()
    {
        var vorschlag = BuchungAusVorlage.Erstellen(Mobilfunk(), new DateOnly(2026, 11, 29), new DateOnly(2026, 9, 30));

        var buchung = vorschlag.Buchung;
        var position = buchung.Positionen!.Single();
        Assert.IsTrue(vorschlag.SteuerschluesselBekannt);
        Assert.AreEqual(2026, vorschlag.Jahr);
        Assert.AreEqual((BuchungArt.Ausgabe, Partner, Zahlungsweg.Bank, Anlage), (buchung.Art!.Value, buchung.GeschaeftspartnerId!.Value, buchung.Zahlungsweg!.Value, buchung.TechnischeAnlageId!.Value));
        Assert.IsNull(buchung.Belegnummer);
        Assert.IsNull(buchung.Zahlungsdatum);
        Assert.AreEqual(new DateOnly(2026, 11, 29), buchung.Belegdatum);
        Assert.AreEqual(new DateOnly(2026, 9, 30), buchung.Leistungsdatum);
        Assert.AreEqual(("Mobilfunk und Datentarif", Kategorie, "VSt20", 40m), (position.Bezeichnung, position.KategorieId!.Value, position.Steuerschluessel, position.PrivatanteilProzent!.Value));

        // 71,82 / 1,2 = 59,85; the Umsatzsteuer is the rest.
        Assert.AreEqual((59.85m, 11.97m, 71.82m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value));
    }

    [TestMethod]
    public void Erstellen_WithAnotherAmount_RoundsTheNetAmount_AndTheTaxIsTheRest()
    {
        var vorschlag = BuchungAusVorlage.Erstellen(Mobilfunk(), new DateOnly(2026, 11, 29), null, brutto: 10.01m);

        var position = vorschlag.Buchung.Positionen!.Single();
        Assert.AreEqual((8.34m, 1.67m, 10.01m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value), "10,01 / 1,2 = 8,341…");
        Assert.AreEqual(position.Brutto, position.Netto + position.Umsatzsteuer);
        Assert.IsEmpty(Buchung.Validate(vorschlag.Buchung with { Belegnummer = "MF-2026-4" }), "With a Belegnummer the prepared Buchung can be stored as it is.");
    }

    [TestMethod]
    public void Erstellen_KeyWithoutTax_PutsTheWholeAmountIntoNetto()
    {
        var vorschlag = BuchungAusVorlage.Erstellen(Mobilfunk("VSt0", 89.40m), new DateOnly(2026, 4, 2), new DateOnly(2026, 3, 31));

        var position = vorschlag.Buchung.Positionen!.Single();
        Assert.AreEqual((89.40m, 0m, 89.40m), (position.Netto!.Value, position.Umsatzsteuer!.Value, position.Brutto!.Value));
    }

    [TestMethod]
    public void Erstellen_KeyThatTheYearNoLongerHas_FillsOnlyTheGrossAmount()
    {
        // USt0 existed in 2025 and no longer exists in 2026.
        var vorlage = Vorlage.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new VorlageData("Modulverkauf", BuchungArt.Einnahme, Partner, Kategorie, "USt0", Rhythmus.Jaehrlich, 500m, Zahlungsweg.Bank, null, null, new DateOnly(2025, 1, 1), true, null));

        var in2025 = BuchungAusVorlage.Erstellen(vorlage, new DateOnly(2026, 1, 10), new DateOnly(2025, 12, 31));
        var in2026 = BuchungAusVorlage.Erstellen(vorlage, new DateOnly(2026, 11, 29), null);

        Assert.IsTrue(in2025.SteuerschluesselBekannt, "The year of the Leistungsdatum decides, not the Belegdatum.");
        Assert.AreEqual(2025, in2025.Jahr);
        Assert.IsFalse(in2026.SteuerschluesselBekannt);
        var position = in2026.Buchung.Positionen!.Single();
        Assert.AreEqual((null, null, 500m), (position.Netto, position.Umsatzsteuer, position.Brutto));
    }

    [TestMethod]
    [DataRow("120.00", 20, "100.00", "20.00")]
    [DataRow("110.00", 10, "100.00", "10.00")]
    [DataRow("0.01", 20, "0.01", "0.00")]
    [DataRow("-71.82", 20, "-59.85", "-11.97")]
    public void BetraegeAusBrutto_AddUpToTheGrossAmount(string brutto, int rate, string netto, string ust)
    {
        var gross = decimal.Parse(brutto, CultureInfo.InvariantCulture);

        var (n, u) = BuchungAusVorlage.BetraegeAusBrutto(gross, rate);

        Assert.AreEqual((decimal.Parse(netto, CultureInfo.InvariantCulture), decimal.Parse(ust, CultureInfo.InvariantCulture)), (n, u));
        Assert.AreEqual(gross, n + u);
    }
}
