using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

/// <summary>The findings of the review of stage 2, as far as the Fachkern decides them. Fictitious values.</summary>
[TestClass]
public sealed class DurchsichtTests
{
    private static readonly Guid Mandant = Guid.Parse("00000000-0000-7000-8000-0000000000a5");
    private static readonly Guid Partner = Guid.Parse("00000000-0000-7000-8000-0000000000b5");
    private static readonly Guid Kategorie = Guid.Parse("00000000-0000-7000-8000-0000000000c5");
    private static readonly Confirmation Person = new(Guid.Parse("00000000-0000-7000-8000-0000000000d5"), new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));

    [TestMethod]
    public void EveryRuleSet_HasInvoiceRules_AndTheKleinunternehmerKey()
    {
        foreach (var jahr in Regelwerke.Jahre)
        {
            var regelwerk = Regelwerke.ForJahr(jahr);

            Assert.IsNotNull(regelwerk.Rechnungen, $"Regelwerk {jahr} without invoice rules would refuse every invoice of its year.");
            Assert.IsTrue(regelwerk.TryGetSteuerschluessel(Rechnungssteuer.Standard(UmsatzsteuerStatus.Kleinunternehmer)!, out var ku), $"Regelwerk {jahr} has no „KU“.");
            Assert.AreEqual(UmsatzsteuerStatus.Kleinunternehmer, ku.NurFuerUmsatzsteuer);
            Assert.IsEmpty(ku.UvaZuordnungen);
            Assert.IsTrue(Rechnungssteuer.Erlaubte(UmsatzsteuerStatus.Regelbesteuerung).All(code => regelwerk.TryGetSteuerschluessel(code, out _)), $"Regelwerk {jahr} lacks an invoice key.");
        }
    }

    [TestMethod]
    public void Ku_IsChosenOnlyForAKleinunternehmer()
    {
        var regelwerk = Regelwerke.ForJahr(2026);
        var ku = regelwerk.GetSteuerschluessel("KU");

        Assert.DoesNotContain(ku, SteuerschluesselWahl.Waehlbar(regelwerk, KategorieKind.Einnahme));
        Assert.DoesNotContain(ku, SteuerschluesselWahl.Waehlbar(regelwerk, KategorieKind.Einnahme, UmsatzsteuerStatus.Regelbesteuerung));
        Assert.Contains(ku, SteuerschluesselWahl.Waehlbar(regelwerk, KategorieKind.Einnahme, UmsatzsteuerStatus.Kleinunternehmer));
        Assert.IsTrue(ku.PasstZu(UmsatzsteuerStatus.Kleinunternehmer));
        Assert.IsFalse(ku.PasstZu(UmsatzsteuerStatus.Regelbesteuerung));
        Assert.IsFalse(ku.PasstZu(null));
        Assert.IsTrue(regelwerk.GetSteuerschluessel("USt20").PasstZu(null));
    }

    [TestMethod]
    [DataRow("40000", "3000", null)]
    [DataRow("40000", "4000", PflichtangabeCode.KleinunternehmerNaehertSich)]
    [DataRow("54000", "1500", PflichtangabeCode.KleinunternehmerGrenzeUeberschritten)]
    [DataRow("54000", "6500", PflichtangabeCode.KleinunternehmerGrenzeUeberschritten)]
    [DataRow("54000", "6500.01", PflichtangabeCode.KleinunternehmerToleranzUeberschritten)]
    public void Kleinunternehmergrenze_ThisInvoiceDecides(string bisher, string brutto, PflichtangabeCode? erwartet)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var stand = KleinunternehmerZaehler.Berechnen(2026, Regelwerke.ForJahr(2026).Rechnungen.Kleinunternehmer!, [new(Guid.NewGuid(), new DateOnly(2026, 5, 1), decimal.Parse(bisher, inv))]);

        var befunde = Pflichtangaben.Kleinunternehmergrenze(stand, decimal.Parse(brutto, inv));

        Assert.AreEqual(erwartet, befunde.SingleOrDefault()?.Code);
        Assert.AreEqual(erwartet == PflichtangabeCode.KleinunternehmerToleranzUeberschritten, befunde.SingleOrDefault()?.Blockiert ?? false, "Only passing the tolerance blocks; it can be confirmed.");
        Assert.IsTrue(Pflichtangaben.IstBestaetigbar(PflichtangabeCode.KleinunternehmerToleranzUeberschritten));
    }

    [TestMethod]
    public void Kleinunternehmergrenze_APreviousYearAboveTheLimit_Blocks()
    {
        var regel = Regelwerke.ForJahr(2026).Rechnungen.Kleinunternehmer!;
        var stand = KleinunternehmerZaehler.Berechnen(2026, regel, [new(Guid.NewGuid(), new DateOnly(2025, 6, 1), 56_000m)]);

        Assert.AreEqual(new Pflichtangabe(PflichtangabeCode.KleinunternehmerVorjahr, "grenzeBestaetigt", true), Pflichtangaben.Kleinunternehmergrenze(stand, 100m).Single());
    }

    [TestMethod]
    public void Vermittlungsfall_ACancelledCreditNote_SettlesNothing()
    {
        var fall = Vermittlungsfall.Create(Guid.CreateVersion7(), Mandant, new VermittlungsfallData("PV-Anlage Probe", null, null, Partner, "AB-1", null, 10_000m, 2m, null, VermittlungsfallStand.AuftragErteilt, null), Person.At);
        fall.GutschriftZuordnen(Guid.CreateVersion7());

        Assert.AreEqual(VermittlungsfallStatus.Bezahlt, fall.Status(bezahlt: true));
        Assert.AreEqual(VermittlungsfallStatus.AuftragErteilt, fall.Status(bezahlt: true, gutschriftStorniert: true));
    }

    [TestMethod]
    public void ZahlungSetzen_KeepsOrLetsGoOfTheYearAssignmentLikeAChange()
    {
        var buchung = Einnahme(new DateOnly(2027, 1, 8), new DateOnly(2026, 12, 31));
        buchung.ZuordnenEaJahr(2026);

        buchung.ZahlungSetzen(new DateOnly(2027, 1, 10), Zahlungsweg.Bank, Person, jahreswechselErlaubt: true);
        Assert.AreEqual(2026, buchung.EaJahr, "Still within 15 days and recurring: it stays.");

        buchung.ZahlungSetzen(new DateOnly(2027, 1, 10), Zahlungsweg.Bank, Person, jahreswechselErlaubt: false);
        Assert.IsNull(buchung.EaJahr, "Not every Kategorie recurring any more: let go, as with a change.");
    }

    [TestMethod]
    public void ZahlungSetzen_OnAReportedBuchung_IsAllowed_StaysReported_AndKeepsItsConfirmationWhereNoFigureDependsOnIt()
    {
        var buchung = Einnahme(null, new DateOnly(2026, 9, 28));
        buchung.MarkGemeldet(Guid.CreateVersion7());
        var bestaetigt = buchung.ConfirmedAt;
        var spaeter = new Confirmation(Person.UserId, Person.At.AddDays(3));

        buchung.ZahlungSetzen(new DateOnly(2026, 10, 15), Zahlungsweg.Bank, Person, true, gemeldetOhneKennzahl: true);
        var ohneKennzahl = (buchung.Status, buchung.Zahlungsdatum, buchung.ConfirmedAt);
        buchung.ZahlungSetzen(new DateOnly(2026, 10, 16), Zahlungsweg.Bank, spaeter, true);

        Assert.AreEqual((BuchungStatus.Gemeldet, (DateOnly?)new DateOnly(2026, 10, 15), bestaetigt), ohneKennzahl, "Under Sollbesteuerung the payment feeds no reported figure: nothing else changes.");
        Assert.AreEqual((BuchungStatus.Gemeldet, (DateOnly?)new DateOnly(2026, 10, 16), (DateTimeOffset?)spaeter.At), (buchung.Status, buchung.Zahlungsdatum, buchung.ConfirmedAt), "Otherwise confirmed anew, still reported – the UVA shows the difference.");
        buchung.Festschreiben();
        Assert.ThrowsExactly<RuleViolationException>(() => buchung.ZahlungSetzen(null, Zahlungsweg.Bank, Person, true, gemeldetOhneKennzahl: true), "Never once festgeschrieben.");
    }

    [TestMethod]
    public void Anlagenzugang_OfAKleinunternehmer_IsComparedGross()
    {
        var anlagenzugang = Guid.Parse("00000000-0000-7000-8000-0000000000c6");
        var buchung = Buchung.Record(
            Guid.CreateVersion7(),
            Mandant,
            new BuchungData(BuchungArt.Ausgabe, Partner, "WR-1", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1), Zahlungsweg.Bank, null, null, [new BuchungPositionData("Wechselrichter", anlagenzugang, "VSt20", 1_500m, 300m, 1_800m, null)]),
            Herkunft.Manuell,
            Person);
        var profile = new[] { Steuerprofil.Create(Guid.NewGuid(), Mandant, new SteuerprofilData(new DateOnly(2026, 1, 1), Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Kleinunternehmer, false, UvaZeitraum.Keiner, null)) };

        var rechnung = EinnahmenAusgabenRechnung.Berechnen(
            Regelwerke.ForJahr(2026),
            new EinnahmenAusgabenGrundlagen(
                [.. EinnahmenAusgabenPosition.From(buchung, profile)],
                [new EinnahmenAusgabenKategorie(anlagenzugang, KategorieKind.Ausgabe, [], false, false)],
                [],
                [new Anschaffung(Guid.NewGuid(), buchung.Id, 1_800m)],
                []));

        Assert.IsEmpty(rechnung.Anlagenzugaenge.Single().Hinweise.Where(hinweis => hinweis == PostenHinweis.AnschaffungskostenWeichenAb), "1.800 € gross are the Anschaffungskosten of a Kleinunternehmer.");
    }

    private static Buchung Einnahme(DateOnly? bezahlt, DateOnly leistung) =>
        Buchung.Record(
            Guid.CreateVersion7(),
            Mandant,
            new BuchungData(BuchungArt.Einnahme, Partner, "R-1", leistung, leistung, bezahlt, Zahlungsweg.Bank, null, null, [new BuchungPositionData("Provision", Kategorie, "USt20", 100m, 20m, 120m, null)]),
            Herkunft.Manuell,
            Person);
}
