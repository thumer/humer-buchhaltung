using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The rules of sums and periods of the Prüflauf, each with what it finds and what it must not find. All values invented.</summary>
[TestClass]
public sealed class SummenUndPeriodenRegelnTests
{
    [TestMethod]
    public void SummePosition_FindsAPositionThatDoesNotAddUp()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(3, 2), 100m) with { Positionen = [new PruefPosition(1, "Kabel", Instandhaltung.Id, "VSt20", 100m, 20m, 121m)] };

        var hinweis = Finde(new SummePositionRegel(), Grundlagen([buchung])).Single();

        Assert.AreEqual(PruefSchwere.Fehler, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "121,00 €");
    }

    [TestMethod]
    public void SummePosition_IsQuietWhenEveryPositionAddsUp() =>
        Assert.IsEmpty(Finde(new SummePositionRegel(), Grundlagen([Ausgabe(Elektro, "RE-1", Tag(3, 2), 1234.56m)])));

    [TestMethod]
    public void UmsatzsteuerRechnerisch_FindsTenPercentBookedWithTheKeyOfTwenty()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(3, 2), 200m) with { Positionen = [new PruefPosition(1, "Wartung", Instandhaltung.Id, "VSt20", 200m, 20m, 220m)] };

        var hinweis = Finde(new UmsatzsteuerRechnerischRegel(), Grundlagen([buchung])).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "40,00 €");
    }

    [TestMethod]
    public void UmsatzsteuerRechnerisch_AllowsTheCentsOfRoundingPerInvoice()
    {
        var cent = Ausgabe(Elektro, "RE-1", Tag(3, 2), 10.05m) with { Positionen = [new PruefPosition(1, "Klein", Instandhaltung.Id, "VSt20", 10.05m, 2.00m, 12.05m)] };
        var gross = Ausgabe(Elektro, "RE-2", Tag(3, 2), 10_000m) with { Positionen = [new PruefPosition(1, "Groß", Instandhaltung.Id, "VSt20", 10_000m, 1_999.00m, 11_999.00m)] };
        var ohneSatz = Ausgabe(Elektro, "RE-3", Tag(3, 2), 50m, "VSt0");

        Assert.IsEmpty(Finde(new UmsatzsteuerRechnerischRegel(), Grundlagen([cent, gross, ohneSatz])));
    }

    [TestMethod]
    public void UvaAbweichung_FindsAReportedPeriodThatDiffersToday_WithTheFigures_AsAHintNotAnError()
    {
        var grundlagen = Grundlagen([]) with
        {
            UvaAbweichungen = [new PruefUvaAbweichung("2026-Q2", "2. Quartal 2026", [new PruefKennzahlAbweichung("060", "Vorsteuer", 120m, 140m)])],
        };

        var hinweis = Finde(new UvaAbweichungRegel(), grundlagen).Single();

        Assert.AreEqual((PruefSchwere.Hinweis, "2026-Q2"), (hinweis.Schwere, hinweis.Verweise.Single().Kennung), "Buchungen stay changeable until the year is closed: a difference is no error.");
        StringAssert.Contains(hinweis.Text, "Kennzahl 060: gemeldet 120,00 €, laut Büchern 140,00 €");
    }

    [TestMethod]
    public void UvaAbweichung_IsQuietWithoutDifferences() =>
        Assert.IsEmpty(Finde(new UvaAbweichungRegel(), Grundlagen([]) with { UvaAbweichungen = [new PruefUvaAbweichung("2026-Q2", "2. Quartal 2026", [])] }));

    [TestMethod]
    public void T4a_DatumJahr_FindsABelegdatumThreeYearsBack_ThatOnlyHasTheYearWrong()
    {
        // Typed „2023“ for „2026“: the invoice of 14 March, paid on 20 March 2026.
        var buchung = Ausgabe(Elektro, "RE-2026-0311", Tag(3, 14, 2023), 184m, zahlung: Tag(3, 20)) with { BestaetigtAm = new DateTimeOffset(2026, 3, 21, 8, 0, 0, TimeSpan.Zero) };

        var hinweis = Finde(new DatumJahrRegel(), Grundlagen([buchung])).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "Belegdatum 14.03.2023 und Zahlungsdatum 20.03.2026 liegen 3 Jahre auseinander");
        Assert.IsEmpty(Finde(new DatumAbstandRegel(), Grundlagen([buchung])), "Reported once, as a typo.");
    }

    [TestMethod]
    public void T4a_DatumJahr_NamesTheOddDate_WhenTwoOfThreeAgree()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(6, 18), 184m, zahlung: Tag(6, 30)) with { Leistungsdatum = Tag(6, 12, 2025) };

        var hinweis = Finde(new DatumJahrRegel(), Grundlagen([buchung])).Single();

        StringAssert.Contains(hinweis.Text, "Das Leistungsdatum 12.06.2025 weicht um ein Jahr von den übrigen Daten ab");
    }

    [TestMethod]
    public void DatumJahr_FindsADateFarFromTheDayItWasEntered()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 3, 2024), 184m) with { Zahlungsdatum = null, Stichtag = Tag(2, 3, 2024), BestaetigtAm = new DateTimeOffset(2026, 5, 4, 8, 0, 0, TimeSpan.Zero) };

        StringAssert.Contains(Finde(new DatumJahrRegel(), Grundlagen([buchung])).Single().Text, "mehr als ein Jahr vor dem Tag, an dem die Buchung erfasst wurde");
    }

    [TestMethod]
    public void DatumJahr_IsQuietAtTheTurnOfTheYear_AndForTheTakeover()
    {
        var jahreswechsel = Ausgabe(Elektro, "RE-1", Tag(12, 20, 2025), 184m, zahlung: Tag(1, 10));
        var uebernahme = Ausgabe(Elektro, "RE-2", Tag(2, 3, 2025), 184m) with { Herkunft = Herkunft.Uebernahme, BestaetigtAm = new DateTimeOffset(2026, 11, 4, 8, 0, 0, TimeSpan.Zero) };

        Assert.IsEmpty(Finde(new DatumJahrRegel(), Grundlagen([jahreswechsel, uebernahme])));
    }

    [TestMethod]
    public void DatumJahr_IsQuietForAPaymentMonthsAfterTheDayOfEntry()
    {
        // Entered on 3 March when it arrived, paid on 20 May.
        var buchung = Ausgabe(Elektro, "RE-1", Tag(3, 2), 184m, zahlung: Tag(5, 20)) with { BestaetigtAm = new DateTimeOffset(2026, 3, 3, 9, 0, 0, TimeSpan.Zero) };

        Assert.IsEmpty(Finde(new DatumJahrRegel(), Grundlagen([buchung])));
    }

    [TestMethod]
    public void DatumJahr_IsQuietForAServiceOfLastDecember_EnteredTowardsTheEndOfTheYear()
    {
        // The credit for December, dated in January, entered in late November: the service lies a year back, the document not.
        var buchung = Einnahme(Stromabnehmer, "GS-2025-12", Tag(1, 5), 48.96m, zahlung: Tag(1, 12)) with
        {
            Leistungsdatum = Tag(12, 31, 2025),
            BestaetigtAm = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero),
        };

        Assert.IsEmpty(Finde(new DatumJahrRegel(), Grundlagen([buchung])));
    }

    [TestMethod]
    public void DatumJahr_IsQuietForAnAnnualBillInAdvance_WhichTheRuleOfTheLeistungsdatumMentions()
    {
        // Billed on 10 March for the year up to 9 March of the next year, paid at once.
        var buchung = Ausgabe(Elektro, "VS-2026", Tag(3, 10), 486.20m, "VSt0", zahlung: Tag(3, 15)) with { Leistungsdatum = Tag(3, 9, 2027) };

        Assert.IsEmpty(Finde(new DatumJahrRegel(), Grundlagen([buchung])));
        Assert.AreEqual(PruefSchwere.Hinweis, Finde(new LeistungsdatumRegel(), Grundlagen([buchung])).Single().Schwere);
    }

    [TestMethod]
    public void T4a_DatumJahr_FindsARowOfTheTakeoverDatedThreeYearsBeforeItsQuarter()
    {
        var zeile = Ausgabe(Elektro, "Übernahme 1/2026 Z7", Tag(3, 14, 2023), 184m) with
        {
            Herkunft = Herkunft.Uebernahme,
            ErwarteterZeitraum = new PruefZeitraum("1. Quartal 2026", Tag(1, 1), Tag(3, 31)),
        };

        var hinweis = Finde(new DatumJahrRegel(), Grundlagen([]) with { ImJahrErfasst = [zeile] }).Single();

        StringAssert.Contains(hinweis.Text, "Das Belegdatum 14.03.2023 liegt 3 Jahre vor dem 1. Quartal 2026");
        Assert.IsEmpty(Finde(new ZeitraumFalschRegel(), Grundlagen([zeile])), "Said once, as a typo.");
    }

    [TestMethod]
    public void T4a_DatumJahr_FindsAVorschlagWithTheYearReadWrong_AndOneTypedExactlyAYearBack()
    {
        var erkannt = Ausgabe(Elektro, "RE-5", Tag(10, 8, 2023), 184m) with { Status = BuchungStatus.Vorschlag, Zahlungsdatum = null, BestaetigtAm = null, ErfasstAm = new DateTimeOffset(2026, 10, 9, 8, 0, 0, TimeSpan.Zero) };
        var getippt = Ausgabe(Elektro, "RE-6", Tag(11, 18, 2025), 184m) with { Zahlungsdatum = null, BestaetigtAm = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero) };
        var spaet = Ausgabe(Elektro, "RE-7", Tag(12, 20, 2025), 184m) with { Zahlungsdatum = null, BestaetigtAm = new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero) };

        var hinweise = Finde(new DatumJahrRegel(), Grundlagen([]) with { ImJahrErfasst = [erkannt, getippt, spaet] });

        CollectionAssert.AreEquivalent(new[] { erkannt.Id.ToString(), getippt.Id.ToString() }, hinweise.Select(hinweis => hinweis.Verweise[0].Kennung).ToArray());
        StringAssert.Contains(hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == getippt.Id.ToString()).Text, "fast genau ein Jahr vor dem Tag");
    }

    [TestMethod]
    public void T4b_ZeitraumFalsch_AlsoForAnUnpaidRowDatedOutsideItsQuarter()
    {
        var zeile = Ausgabe(Elektro, "Übernahme 1/2026 Z9", Tag(4, 3), 30m) with
        {
            Herkunft = Herkunft.Uebernahme,
            Zahlungsdatum = null,
            Stichtag = Tag(4, 3),
            StichtagVorlaeufig = true,
            Zeitraum = null,
            ErwarteterZeitraum = new PruefZeitraum("1. Quartal 2026", Tag(1, 1), Tag(3, 31)),
        };

        StringAssert.Contains(Finde(new ZeitraumFalschRegel(), Grundlagen([zeile])).Single().Text, "bezahlt ist sie noch nicht");
    }

    [TestMethod]
    public void DatumAbstand_FindsAPaymentHalfAYearAfterTheBeleg()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(1, 5), 184m, zahlung: Tag(8, 20));

        var hinweis = Finde(new DatumAbstandRegel(), Grundlagen([buchung])).Single();

        Assert.AreEqual(PruefSchwere.Hinweis, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "227 Tage");
    }

    [TestMethod]
    public void DatumAbstand_IsQuietForAPaymentWithinWeeks() =>
        Assert.IsEmpty(Finde(new DatumAbstandRegel(), Grundlagen([Ausgabe(Elektro, "RE-1", Tag(1, 5), 184m, zahlung: Tag(2, 20))])));

    [TestMethod]
    public void Leistungsdatum_FindsAServiceMoreThanAYearFromItsBeleg_AndHintsAtOneLongAfter()
    {
        var unplausibel = Ausgabe(Elektro, "RE-1", Tag(9, 5), 184m) with { Leistungsdatum = Tag(5, 1, 2025), BestaetigtAm = null };
        var vorausrechnung = Ausgabe(Elektro, "RE-2", Tag(1, 15), 184m) with { Leistungsdatum = Tag(12, 31) };

        var hinweise = Finde(new LeistungsdatumRegel(), Grundlagen([unplausibel, vorausrechnung]));

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == unplausibel.Id.ToString()).Schwere);
        Assert.AreEqual(PruefSchwere.Hinweis, hinweise.Single(hinweis => hinweis.Verweise[0].Kennung == vorausrechnung.Id.ToString()).Schwere);
    }

    [TestMethod]
    public void Leistungsdatum_IsQuietForTheLastDayOfTheMonthBeforeTheCreditNote() =>
        Assert.IsEmpty(Finde(new LeistungsdatumRegel(), Grundlagen([Einnahme(Stromabnehmer, "GS-1", Tag(4, 5), 80m) with { Leistungsdatum = Tag(3, 31) }])));

    [TestMethod]
    public void T4b_ZeitraumFalsch_FindsARowOfTheFirstQuarterThatCountsInTheSecond()
    {
        var buchung = Ausgabe(Elektro, "Übernahme 1/2026 Z24", Tag(4, 3), 30m, "VSt10") with
        {
            Herkunft = Herkunft.Uebernahme,
            ErwarteterZeitraum = new PruefZeitraum("1. Quartal 2026", Tag(1, 1), Tag(3, 31)),
        };

        var hinweis = Finde(new ZeitraumFalschRegel(), Grundlagen([buchung])).Single();

        Assert.AreEqual(PruefSchwere.BitteAnsehen, hinweis.Schwere);
        StringAssert.Contains(hinweis.Text, "Aufstellung für 1. Quartal 2026, zählt nach ihrem Datum (03.04.2026) aber in 2. Quartal 2026");
    }

    [TestMethod]
    public void T4b_ZeitraumFalsch_IsQuietWhenTheDateLiesInItsQuarter_OrNoQuarterIsKnown()
    {
        var passend = Ausgabe(Elektro, "Übernahme 1/2026 Z23", Tag(3, 30), 30m) with { ErwarteterZeitraum = new PruefZeitraum("1. Quartal 2026", Tag(1, 1), Tag(3, 31)) };
        var ohne = Ausgabe(Elektro, "RE-1", Tag(4, 3), 30m);

        Assert.IsEmpty(Finde(new ZeitraumFalschRegel(), Grundlagen([passend, ohne])));
    }

    [TestMethod]
    public void ZahlungNachgetragen_HintsAtANachtragAndAtVorsteuerCaughtUp()
    {
        var nachtrag = Einnahme(Stromabnehmer, "GS-1", Tag(8, 5), 80m) with { GemeldetIn = "3. Quartal 2026" };
        var nachgeholt = Ausgabe(Elektro, "RE-1", Tag(8, 14), 250m) with { GemeldetIn = "3. Quartal 2026", NachgeholtIn = "4. Quartal 2026", NachgeholtAus = "3. Quartal 2026" };
        var gemeldet = Ausgabe(Elektro, "RE-2", Tag(8, 15), 50m) with { Status = BuchungStatus.Gemeldet, GemeldetIn = "3. Quartal 2026" };

        var hinweise = Finde(new ZahlungNachgetragenRegel(), Grundlagen([nachtrag, nachgeholt, gemeldet]));

        Assert.HasCount(2, hinweise);
        Assert.IsTrue(hinweise.All(hinweis => hinweis.Schwere == PruefSchwere.Hinweis));
        Assert.IsTrue(hinweise.Any(hinweis => hinweis.Text.Contains("in 4. Quartal 2026 nachgeholt", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ZahlungNachgetragen_IsQuietForAnOpenPeriod() =>
        Assert.IsEmpty(Finde(new ZahlungNachgetragenRegel(), Grundlagen([Ausgabe(Elektro, "RE-1", Tag(11, 5), 80m)])));

    [TestMethod]
    public void Jahreswechsel_FindsAPaymentNotAssignedYet_NotOneAssigned()
    {
        var offen = Einnahme(Stromabnehmer, "GS-2025-12", Tag(1, 5), 48.96m, zahlung: Tag(1, 12)) with { Leistungsdatum = Tag(12, 31, 2025) };
        var zugeordnet = Einnahme(Stromabnehmer, "GS-2025-11", Tag(1, 6), 40m, zahlung: Tag(1, 13)) with { Leistungsdatum = Tag(12, 31, 2025) };
        var grundlagen = Grundlagen([offen, zugeordnet]) with
        {
            Jahreswechsel = [new PruefJahreswechsel(offen.Id, Tag(1, 12), Tag(12, 31, 2025), 2025, false), new PruefJahreswechsel(zugeordnet.Id, Tag(1, 13), Tag(12, 31, 2025), 2025, true)],
        };

        var hinweis = Finde(new JahreswechselRegel(), grundlagen).Single();

        Assert.AreEqual(offen.Id.ToString(), hinweis.Verweise.Single().Kennung);
        StringAssert.Contains(hinweis.Text, "kann aber 2025 zugeordnet werden");
    }
}
