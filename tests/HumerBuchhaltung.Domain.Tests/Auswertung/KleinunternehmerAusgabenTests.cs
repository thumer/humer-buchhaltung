using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Auswertung;

/// <summary>
/// A Kleinunternehmer deducts no Vorsteuer: its expenses count gross in the Einnahmen-Ausgaben-Rechnung (§ 6 Z 11 EStG) and
/// never in Kennzahl 060. The status of the Steuerprofil on the day of payment decides, also when it changes during the year.
/// </summary>
[TestClass]
public sealed class KleinunternehmerAusgabenTests
{
    private static readonly Guid Mandant = Guid.Parse("00000000-0000-7000-8000-0000000000a2");
    private static readonly Guid Lieferant = Guid.Parse("00000000-0000-7000-8000-0000000000b2");
    private static readonly Guid Buero = Guid.Parse("00000000-0000-7000-8000-0000000000c2");
    private static readonly Guid Provision = Guid.Parse("00000000-0000-7000-8000-0000000000c3");
    private static readonly Confirmation Person = new(Guid.Parse("00000000-0000-7000-8000-0000000000d2"), new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));

    /// <summary>Kleinunternehmer until 30 June 2026, then (exceeded and opted) Regelbesteuerung.</summary>
    private static readonly IReadOnlyList<Steuerprofil> Profile =
    [
        Steuerprofil.Create(Guid.NewGuid(), Mandant, new SteuerprofilData(new DateOnly(2026, 1, 1), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Kleinunternehmer, false, UvaZeitraum.Keiner, null)),
        Steuerprofil.Create(Guid.NewGuid(), Mandant, new SteuerprofilData(new DateOnly(2026, 7, 1), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Regelbesteuerung, true, UvaZeitraum.Quartal, null)),
    ];

    private static readonly EinnahmenAusgabenKategorie[] Kategorien =
    [
        new(Buero, KategorieKind.Ausgabe, [new AuswertungszeileZuordnung(2026, "UebrigeAufwendungen")], false, false),
        new(Provision, KategorieKind.Einnahme, [new AuswertungszeileZuordnung(2026, "Erloese")], false, false),
    ];

    private static Buchung Ausgabe(string nummer, DateOnly bezahlt, decimal netto, decimal ust, decimal? privat = null) =>
        Buchung.Record(
            Guid.CreateVersion7(),
            Mandant,
            new BuchungData(BuchungArt.Ausgabe, Lieferant, nummer, bezahlt, bezahlt, bezahlt, Zahlungsweg.Bank, null, null, [new BuchungPositionData("Druckerpatronen", Buero, "VSt20", netto, ust, netto + ust, privat)]),
            Herkunft.Manuell,
            Person);

    private static Buchung Einnahme(DateOnly bezahlt, decimal betrag) =>
        Buchung.Record(
            Guid.CreateVersion7(),
            Mandant,
            new BuchungData(BuchungArt.Einnahme, Lieferant, "2026-001", bezahlt, bezahlt, bezahlt, Zahlungsweg.Bank, null, null, [new BuchungPositionData("Vermittlungsprovision", Provision, "KU", betrag, 0m, betrag, null)]),
            Herkunft.Manuell,
            Person);

    private static EinnahmenAusgabenRechnung Rechnung(params Buchung[] buchungen) =>
        EinnahmenAusgabenRechnung.Berechnen(
            Regelwerke.ForJahr(2026),
            new EinnahmenAusgabenGrundlagen([.. buchungen.SelectMany(buchung => EinnahmenAusgabenPosition.From(buchung, Profile))], Kategorien, [], [], []));

    [TestMethod]
    public void Ausgabe_PaidAsKleinunternehmer_CountsGross_PaidAfterTheChange_Net()
    {
        var vorher = Ausgabe("R-1", new DateOnly(2026, 3, 12), 100.00m, 20.00m);
        var nachher = Ausgabe("R-2", new DateOnly(2026, 9, 3), 100.00m, 20.00m);

        var rechnung = Rechnung(vorher, nachher, Einnahme(new DateOnly(2026, 4, 2), 600m));
        var posten = rechnung.Zeile("UebrigeAufwendungen").Posten;

        Assert.AreEqual(120.00m, posten.Single(entry => entry.BuchungId == vorher.Id).Betrag, "No Vorsteuer: the Umsatzsteuer is part of the expense.");
        CollectionAssert.AreEqual(new[] { PostenHinweis.OhneVorsteuerabzug }, posten.Single(entry => entry.BuchungId == vorher.Id).Hinweise.ToArray());
        Assert.AreEqual(100.00m, posten.Single(entry => entry.BuchungId == nachher.Id).Betrag, "With Regelbesteuerung the Vorsteuer is deducted.");
        Assert.AreEqual(220.00m, rechnung.SummeAusgaben);
        Assert.AreEqual(600.00m, rechnung.SummeEinnahmen, "A Kleinunternehmer's income has no Umsatzsteuer: the same either way.");
    }

    [TestMethod]
    public void Ausgabe_GrossWithPrivateShare_TakesTheShareOfTheGrossAmount()
    {
        var telefon = Ausgabe("T-1", new DateOnly(2026, 2, 1), 59.85m, 11.97m, privat: 40m);

        var posten = Rechnung(telefon).Zeile("UebrigeAufwendungen").Posten.Single();

        Assert.AreEqual(43.09m, posten.Betrag, "60 % of 71,82 € = 43,092 €, to the cent.");
    }

    [TestMethod]
    public void Uva_AKleinunternehmersAusgabe_FeedsNoVorsteuer()
    {
        var regelwerk = Regelwerke.ForJahr(2026);

        var ohne = regelwerk.CalculateUva([new UvaPosition(Guid.NewGuid(), "VSt20", 100m, 20m, OhneVorsteuerabzug: true)]);
        var mit = regelwerk.CalculateUva([new UvaPosition(Guid.NewGuid(), "VSt20", 100m, 20m)]);

        Assert.AreEqual(0m, ohne.Kennzahlen.Single(wert => wert.Kennzahl.Nummer == "060").Amount);
        Assert.AreEqual(0m, ohne.Ergebnis.SignedAmount);
        Assert.AreEqual(20m, mit.Kennzahlen.Single(wert => wert.Kennzahl.Nummer == "060").Amount);
    }
}
