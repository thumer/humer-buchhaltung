using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

/// <summary>
/// Which Buchungen the Vorlagen expect and which are missing. A small fictitious PV business: monthly
/// credit notes for two Anlagen from the same buyer, a quarterly insurance premium, a yearly fee.
/// </summary>
[TestClass]
public sealed class VorlagenAbgleichTests
{
    private static readonly Guid Mandant = Guid.NewGuid();
    private static readonly Guid Abnehmer = Guid.NewGuid();
    private static readonly Guid Versicherer = Guid.NewGuid();
    private static readonly Guid Einspeisung = Guid.NewGuid();
    private static readonly Guid Versicherung = Guid.NewGuid();
    private static readonly Guid Wartung = Guid.NewGuid();
    private static readonly Guid Wiese = Guid.NewGuid();
    private static readonly Guid Dach = Guid.NewGuid();

    private static Vorlage Neu(string bezeichnung, Guid partner, Guid kategorie, Rhythmus rhythmus, DateOnly ab, Guid? anlage = null, bool aktiv = true, BuchungArt art = BuchungArt.Einnahme, string schluessel = "RC") =>
        Vorlage.Create(
            Guid.NewGuid(),
            Mandant,
            new VorlageData(bezeichnung, art, partner, kategorie, schluessel, rhythmus, 180.00m, Zahlungsweg.Bank, anlage, null, ab, aktiv, null));

    private static Vorlage GutschriftWiese(DateOnly? ab = null) => Neu("Gutschrift Musterwiese", Abnehmer, Einspeisung, Rhythmus.Monatlich, ab ?? new DateOnly(2026, 1, 1), Wiese);

    private static Vorlage Haftpflicht() =>
        Neu("Betriebshaftpflicht", Versicherer, Versicherung, Rhythmus.Quartal, new DateOnly(2026, 1, 1), art: BuchungArt.Ausgabe, schluessel: "VSt0");

    private static VorhandeneBuchung Gutschrift(DateOnly leistung, Guid? anlage = null) => new(Abnehmer, anlage ?? Wiese, [Einspeisung], leistung);

    private static string[] Zeitraeume(IReadOnlyList<FehlendeBuchung> fehlende) => [.. fehlende.Select(fehlend => fehlend.Zeitraum.Bezeichnung)];

    [TestMethod]
    public void Erwartungszeitraum_OfEachRhythmus_CoversTheYearWithoutGaps()
    {
        var monate = Erwartungszeitraum.OfJahr(Rhythmus.Monatlich, 2028);
        var quartale = Erwartungszeitraum.OfJahr(Rhythmus.Quartal, 2026);
        var jahr = Erwartungszeitraum.OfJahr(Rhythmus.Jaehrlich, 2026).Single();

        Assert.HasCount(12, monate);
        Assert.AreEqual(new DateOnly(2028, 2, 29), monate[1].Bis, "A leap year has a 29 February.");
        Assert.AreEqual("Jänner 2028", monate[0].Bezeichnung);
        CollectionAssert.AreEqual(new[] { "1. Quartal 2026", "2. Quartal 2026", "3. Quartal 2026", "4. Quartal 2026" }, quartale.Select(q => q.Bezeichnung).ToArray());
        Assert.AreEqual(new DateOnly(2026, 9, 30), quartale[2].Bis);
        Assert.AreEqual((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "2026"), (jahr.Von, jahr.Bis, jahr.Bezeichnung));
        foreach (var liste in new[] { monate, quartale })
        {
            for (var index = 1; index < liste.Count; index++)
            {
                Assert.AreEqual(liste[index - 1].Bis.AddDays(1), liste[index].Von);
            }
        }
    }

    [TestMethod]
    public void Fehlende_MonthlyVorlage_ListsEachMonthWithoutACreditNote_OnceTheGracePeriodIsOver()
    {
        var vorlage = GutschriftWiese();
        var buchungen = new[] { Gutschrift(new DateOnly(2026, 1, 31)), Gutschrift(new DateOnly(2026, 2, 28)), Gutschrift(new DateOnly(2026, 4, 30)) };

        var fehlende = VorlagenAbgleich.Fehlende([vorlage], buchungen, 2026, new DateOnly(2026, 6, 15));

        CollectionAssert.AreEqual(new[] { "März 2026" }, Zeitraeume(fehlende), "May ended 15 days ago; within the grace period of 20 days it is not missing yet.");
    }

    [TestMethod]
    public void Fehlende_GracePeriod_EndsTwentyDaysAfterThePeriod()
    {
        var vorlage = GutschriftWiese();

        var amNeunzehnten = VorlagenAbgleich.Fehlende([vorlage], [], 2026, new DateOnly(2026, 2, 19));
        var amZwanzigsten = VorlagenAbgleich.Fehlende([vorlage], [], 2026, new DateOnly(2026, 2, 20));

        Assert.IsEmpty(amNeunzehnten);
        CollectionAssert.AreEqual(new[] { "Jänner 2026" }, Zeitraeume(amZwanzigsten), "31 January plus 20 days.");
    }

    [TestMethod]
    public void Fehlende_BeforeErwartetAb_NothingIsExpected_ButThePeriodContainingItIs()
    {
        var vorlage = GutschriftWiese(ab: new DateOnly(2026, 3, 15));

        var fehlende = VorlagenAbgleich.Fehlende([vorlage], [], 2026, new DateOnly(2026, 6, 30));

        CollectionAssert.AreEqual(new[] { "März 2026", "April 2026", "Mai 2026" }, Zeitraeume(fehlende));
    }

    [TestMethod]
    public void Fehlende_InactiveVorlage_ExpectsNothing()
    {
        var vorlage = Neu("Alte Gutschrift", Abnehmer, Einspeisung, Rhythmus.Monatlich, new DateOnly(2026, 1, 1), Wiese, aktiv: false);

        Assert.IsEmpty(VorlagenAbgleich.Fehlende([vorlage], [], 2026, new DateOnly(2026, 11, 29)));
        Assert.IsEmpty(VorlagenAbgleich.Erwartet(vorlage, 2026));
    }

    [TestMethod]
    public void Fehlende_TwoAnlagenOfTheSameBuyer_EachNeedItsOwnCreditNote()
    {
        var wiese = GutschriftWiese();
        var dach = Neu("Gutschrift Dach", Abnehmer, Einspeisung, Rhythmus.Monatlich, new DateOnly(2026, 1, 1), Dach);

        var fehlende = VorlagenAbgleich.Fehlende([wiese, dach], [Gutschrift(new DateOnly(2026, 1, 31), Wiese)], 2026, new DateOnly(2026, 2, 25));

        Assert.AreSame(dach, fehlende.Single().Vorlage);
    }

    [TestMethod]
    public void Passt_OnlyForThePartnerAndKategorie_AndTheAnlageWhenTheVorlageNamesOne()
    {
        var ohneAnlage = Haftpflicht();
        var tag = new DateOnly(2026, 3, 1);

        Assert.IsTrue(VorlagenAbgleich.Passt(ohneAnlage, new VorhandeneBuchung(Versicherer, Wiese, [Wartung, Versicherung], tag)), "Any Position with the Kategorie counts; the Anlage does not matter.");
        Assert.IsFalse(VorlagenAbgleich.Passt(ohneAnlage, new VorhandeneBuchung(Abnehmer, null, [Versicherung], tag)), "Another partner.");
        Assert.IsFalse(VorlagenAbgleich.Passt(ohneAnlage, new VorhandeneBuchung(Versicherer, null, [Wartung], tag)), "Another Kategorie.");
        Assert.IsFalse(VorlagenAbgleich.Passt(GutschriftWiese(), new VorhandeneBuchung(Abnehmer, null, [Einspeisung], tag)), "The Vorlage names an Anlage, the Buchung none.");
    }

    [TestMethod]
    public void Fehlende_QuarterlyVorlage_IsCoveredByOneBuchungAnywhereInTheQuarter()
    {
        var vorlage = Haftpflicht();
        var praemie = new VorhandeneBuchung(Versicherer, null, [Versicherung], new DateOnly(2026, 5, 2));

        var fehlende = VorlagenAbgleich.Fehlende([vorlage], [praemie], 2026, new DateOnly(2026, 11, 29));

        CollectionAssert.AreEqual(new[] { "1. Quartal 2026", "3. Quartal 2026" }, Zeitraeume(fehlende), "Q4 is still running.");
    }

    [TestMethod]
    public void Fehlende_AtTheTurnOfTheYear_TheServiceDateDecides_NotThePayment()
    {
        // The December credit note is issued and paid in January; its Leistungsdatum keeps it in December.
        var vorlage = GutschriftWiese(ab: new DateOnly(2025, 1, 1));
        var dezember = Gutschrift(VorlagenAbgleich.Stichtag(belegdatum: new DateOnly(2026, 1, 8), leistungsdatum: new DateOnly(2025, 12, 31)));

        var fehlend2025 = VorlagenAbgleich.Fehlende([vorlage], [dezember], 2025, new DateOnly(2026, 2, 1));
        var fehlend2026 = VorlagenAbgleich.Fehlende([vorlage], [dezember], 2026, new DateOnly(2026, 2, 1));

        Assert.IsFalse(Zeitraeume(fehlend2025).Contains("Dezember 2025"));
        Assert.HasCount(11, fehlend2025);
        Assert.IsEmpty(fehlend2026, "January 2026 ended 1 day ago; the December credit note does not count for it.");
    }

    [TestMethod]
    public void Fehlende_YearlyVorlage_IsMissingOnlyTwentyDaysAfterTheYear()
    {
        var vorlage = Neu("Jahresgebühr", Versicherer, Wartung, Rhythmus.Jaehrlich, new DateOnly(2025, 6, 1), art: BuchungArt.Ausgabe, schluessel: "VSt20");

        Assert.IsEmpty(VorlagenAbgleich.Fehlende([vorlage], [], 2025, new DateOnly(2026, 1, 19)));
        CollectionAssert.AreEqual(new[] { "2025" }, Zeitraeume(VorlagenAbgleich.Fehlende([vorlage], [], 2025, new DateOnly(2026, 1, 20))));
    }

    [TestMethod]
    public void Fehlende_AreOrderedByPeriod_ThenByName()
    {
        var wiese = GutschriftWiese();
        var haftpflicht = Haftpflicht();

        var fehlende = VorlagenAbgleich.Fehlende([haftpflicht, wiese], [], 2026, new DateOnly(2026, 4, 25));

        CollectionAssert.AreEqual(
            new[] { "Betriebshaftpflicht 1. Quartal 2026", "Gutschrift Musterwiese Jänner 2026", "Gutschrift Musterwiese Februar 2026", "Gutschrift Musterwiese März 2026" },
            fehlende.Select(fehlend => $"{fehlend.Vorlage.Bezeichnung} {fehlend.Zeitraum.Bezeichnung}").ToArray());
    }

    [TestMethod]
    public void Stichtag_IsTheLeistungsdatum_OrTheBelegdatumWithoutOne()
    {
        Assert.AreEqual(new DateOnly(2026, 10, 31), VorlagenAbgleich.Stichtag(new DateOnly(2026, 11, 5), new DateOnly(2026, 10, 31)));
        Assert.AreEqual(new DateOnly(2026, 11, 5), VorlagenAbgleich.Stichtag(new DateOnly(2026, 11, 5), null));
    }

    [TestMethod]
    public void Stand_OfAQuarter_CountsEveryExpectedPeriodInIt_AlsoTheRunningMonth()
    {
        var wiese = GutschriftWiese();
        var haftpflicht = Haftpflicht();
        var buchungen = new[]
        {
            Gutschrift(new DateOnly(2026, 10, 31)),
            new VorhandeneBuchung(Versicherer, null, [Versicherung], new DateOnly(2026, 10, 1)),
            Gutschrift(new DateOnly(2026, 11, 30), anlage: Dach),
        };

        var stand = VorlagenAbgleich.Stand([wiese, haftpflicht], buchungen, new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31));

        Assert.AreEqual(new VorlagenStand(Erwartet: 4, Da: 2), stand, "October, November, December and the quarter's premium; November came for the other Anlage.");
    }

    [TestMethod]
    public void Stand_OfAMonth_LeavesOutAQuarterlyVorlage_AndAnInactiveOne_AndWhatStartsLater()
    {
        var wiese = GutschriftWiese();
        var spaeter = GutschriftWiese(ab: new DateOnly(2026, 12, 1));
        var inaktiv = Neu("Alte Gutschrift", Abnehmer, Einspeisung, Rhythmus.Monatlich, new DateOnly(2025, 1, 1), Wiese, aktiv: false);

        var stand = VorlagenAbgleich.Stand([wiese, spaeter, inaktiv, Haftpflicht()], [Gutschrift(new DateOnly(2026, 11, 30))], new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        Assert.AreEqual(new VorlagenStand(Erwartet: 1, Da: 1), stand);
    }
}
