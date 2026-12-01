using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Infrastructure.Tests.Buchhaltung;

[TestClass]
public sealed class BuchungStichtagTests
{
    private static readonly DateOnly Beleg = new(2026, 9, 24);
    private static readonly DateOnly Leistung = new(2026, 9, 22);

    [TestMethod]
    public void Istbesteuerung_Einnahme_CountsWhenPaid()
    {
        var stichtag = BuchungStichtag.Of(Versteuerungsart.Istbesteuerung, BuchungArt.Einnahme, Beleg, Leistung, new DateOnly(2026, 10, 2));

        Assert.AreEqual(new BuchungStichtag(new DateOnly(2026, 10, 2), false, "zahlungsdatum"), stichtag);
    }

    [TestMethod]
    public void Istbesteuerung_AusgabePaidBeforeTheInvoice_CountsOnTheBelegdatum()
    {
        var stichtag = BuchungStichtag.Of(Versteuerungsart.Istbesteuerung, BuchungArt.Ausgabe, Beleg, null, new DateOnly(2026, 9, 20));

        Assert.AreEqual(new BuchungStichtag(Beleg, false, "belegdatum"), stichtag);
    }

    [TestMethod]
    public void Istbesteuerung_Unpaid_ShowsTheBelegdatumAsProvisional()
    {
        var stichtag = BuchungStichtag.Of(Versteuerungsart.Istbesteuerung, BuchungArt.Ausgabe, Beleg, Leistung, null);

        Assert.AreEqual(new BuchungStichtag(Beleg, true, "belegdatum"), stichtag);
    }

    [TestMethod]
    public void Sollbesteuerung_Einnahme_CountsOnTheLeistungsdatum()
    {
        var stichtag = BuchungStichtag.Of(Versteuerungsart.Sollbesteuerung, BuchungArt.Einnahme, Beleg, Leistung, null);

        Assert.AreEqual(new BuchungStichtag(Leistung, false, "leistungsdatum"), stichtag);
    }

    [TestMethod]
    public void RegelwerkAuskunft_GivesEveryYearWithItsKeysLinesAndKostenarten()
    {
        var alle = RegelwerkAuskunft.Alle;
        var jahr2025 = alle.Single(regelwerk => regelwerk.Jahr == 2025);
        var jahr2026 = alle.Single(regelwerk => regelwerk.Jahr == 2026);

        CollectionAssert.AreEqual(RegelwerkAuskunft.Jahre.ToArray(), alle.Select(regelwerk => regelwerk.Jahr).ToArray());
        Assert.IsTrue(jahr2025.Steuerschluessel.Any(key => key.Code == "USt0"));
        Assert.IsFalse(jahr2026.Steuerschluessel.Any(key => key.Code == "USt0"));
        Assert.AreEqual(BuchungArt.Ausgabe, jahr2026.Steuerschluessel.Single(key => key.Code == "VSt0").Art);
        Assert.IsFalse(jahr2026.Steuerschluessel.Single(key => key.Code == "VSt0").Vorsteuerabzug);
        Assert.AreEqual(BuchungArt.Einnahme, jahr2026.Auswertungszeilen.Single(zeile => zeile.Code == "Erloese").Art);
        Assert.IsTrue(jahr2026.NichtAnsetzbareKostenarten.All(kostenart => !string.IsNullOrWhiteSpace(kostenart.Hinweis)));
    }
}
