using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Stammdaten;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The key, the stand and the decisions of Prüfhinweise (I-05): what makes a decision hold, and what lets it lapse.</summary>
[TestClass]
public sealed class PruefhinweisTests
{
    private static readonly Confirmation Anna = new(new Guid("00000000-0000-7000-8000-00000000c001"), new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero));

    private static Pruefhinweis Hinweis(params PruefVerweis[] verweise) => new("Testregel", PruefSchwere.BitteAnsehen, "Ein Satz.", verweise);

    [TestMethod]
    public void Schluessel_IsBuiltFromRuleAndIds_NotFromTextsOrOrder()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        var erst = new Pruefhinweis("Testregel", PruefSchwere.Fehler, "Erster Satz mit 12,00 €.", [PruefVerweis.Of(PruefVerweisArt.Buchung, a, "RE-1"), PruefVerweis.Of(PruefVerweisArt.Buchung, b, "RE-2")]);
        var spaeter = new Pruefhinweis("Testregel", PruefSchwere.Hinweis, "Anderer Satz mit 13,00 €.", [PruefVerweis.Of(PruefVerweisArt.Buchung, b, "RE-2 neu"), PruefVerweis.Of(PruefVerweisArt.Buchung, a, "RE-1 neu")]);

        Assert.AreEqual(erst.Schluessel, spaeter.Schluessel);
        StringAssert.StartsWith(erst.Schluessel, "Testregel|Buchung:");
    }

    [TestMethod]
    public void Schluessel_DiffersByRuleAndZusatz()
    {
        var verweis = PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "RE-1");

        var p1 = new Pruefhinweis("Testregel", PruefSchwere.Fehler, "Satz.", [verweis], zusatz: "P1");
        var p2 = new Pruefhinweis("Testregel", PruefSchwere.Fehler, "Satz.", [verweis], zusatz: "P2");
        var andereRegel = new Pruefhinweis("Andere", PruefSchwere.Fehler, "Satz.", [verweis], zusatz: "P1");

        Assert.AreEqual(3, new[] { p1.Schluessel, p2.Schluessel, andereRegel.Schluessel }.Distinct().Count());
    }

    [TestMethod]
    public void Schluessel_OfManyRecords_IsShortenedToAHash_AndStaysStable()
    {
        var verweise = Enumerable.Range(1, 20).Select(nummer => PruefVerweis.Of(PruefVerweisArt.Buchung, new Guid($"00000000-0000-7000-8000-{nummer:D12}"), "x")).ToArray();

        var hinweis = Hinweis(verweise);

        Assert.IsLessThanOrEqualTo(Pruefhinweis.SchluesselMaxLength, hinweis.Schluessel.Length);
        Assert.AreEqual(hinweis.Schluessel, Hinweis([.. verweise.Reverse()]).Schluessel);
    }

    [TestMethod]
    public void Stand_ChangesWithTheRecords_NotWithTheirNames()
    {
        var id = Guid.NewGuid();

        var vorher = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "netto 100"));
        var umbenannt = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1 (anders genannt)", stand: "netto 100"));
        var geaendert = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "netto 120"));

        Assert.AreEqual(vorher.Stand, umbenannt.Stand);
        Assert.AreNotEqual(vorher.Stand, geaendert.Stand);
    }

    [TestMethod]
    public void BuchungStand_IgnoresTheStatus_SoReportingKeepsADecision()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(3, 2), 100m);

        Assert.AreEqual(buchung.Stand, (buchung with { Status = BuchungStatus.Gemeldet, Belege = 3 }).Stand);
        Assert.AreNotEqual(buchung.Stand, (buchung with { Positionen = [Position(100.01m)] }).Stand);
        Assert.AreNotEqual(buchung.Stand, (buchung with { Belegnummer = "RE-2" }).Stand);
    }

    [TestMethod]
    public void Entscheidung_OnBelegFehltOrGleicherBetrag_StaysWhenThePaymentIsEntered_AndLapsesWithAnotherAmount()
    {
        // „Beleg liegt auf Papier vor“ and „zwei Rechnungen“ decided while unpaid; then the bank statement brings the payments.
        var offen = Ausgabe(Elektro, "RE-1", Tag(3, 2), 100m) with { Belege = 0, Zahlungsdatum = null };
        var zweite = Ausgabe(Elektro, "RE-2", Tag(3, 4), 100m) with { Zahlungsdatum = null };
        var vorher = Pruefregeln.Pruefe(Grundlagen([offen, zweite])).Where(hinweis => hinweis.Regel is "BelegFehlt" or "DubletteBetrag").ToList();
        var entscheidungen = vorher.Select(hinweis => Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "Bewusst so.", Anna)).ToList();

        var bezahlt = PruefBewertung.Bewerten(
            Pruefregeln.Pruefe(Grundlagen([offen with { Zahlungsdatum = Tag(3, 20) }, zweite with { Zahlungsdatum = Tag(3, 21) }])).Where(hinweis => hinweis.Regel is "BelegFehlt" or "DubletteBetrag"),
            entscheidungen);
        var andererBetrag = PruefBewertung.Bewerten(
            Pruefregeln.Pruefe(Grundlagen([offen with { Positionen = [Position(110m)] }, zweite with { Positionen = [Position(110m)] }])).Where(hinweis => hinweis.Regel is "BelegFehlt" or "DubletteBetrag"),
            entscheidungen);

        Assert.HasCount(2, vorher);
        Assert.IsTrue(bezahlt.All(entry => entry.Zustand == PruefhinweisZustand.Entschieden), "Entering the payment changes nothing these hints are about.");
        Assert.IsTrue(andererBetrag.All(entry => entry.Zustand == PruefhinweisZustand.GeaendertSeitEntscheidung), "Another amount: the decisions no longer hold.");
    }

    [TestMethod]
    public void Entscheidung_OnADuplicateVorschlag_LapsesOnceTheVorschlagIsConfirmed()
    {
        var gebucht = Ausgabe(Elektro, "RE-1", Tag(10, 14), 280m);
        var vorschlag = Ausgabe(Elektro, "RE-1", Tag(10, 14), 280m) with { Status = BuchungStatus.Vorschlag };
        var hinweis = Finde(new DubletteBelegnummerRegel(), Grundlagen([gebucht, vorschlag])).Single();
        var entscheidung = Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "Wird im Eingang abgelehnt.", Anna);

        var bestaetigt = Finde(new DubletteBelegnummerRegel(), Grundlagen([gebucht, vorschlag with { Status = BuchungStatus.Geprueft }])).Single();

        Assert.AreEqual((hinweis.Schluessel, PruefSchwere.Fehler), (bestaetigt.Schluessel, bestaetigt.Schwere));
        Assert.IsFalse(entscheidung.Gilt(bestaetigt), "Booked twice now: the decision on the Vorschlag does not cover it.");
    }

    [TestMethod]
    public void Bewerten_ADecisionOnTheSameStand_Holds_OnAnotherStand_IsOpenAgain()
    {
        var id = Guid.NewGuid();
        var hinweis = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "a"));
        var entscheidung = Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "Bewusst so: Teilzahlung.", Anna);

        var gleich = PruefBewertung.Bewerten([hinweis], [entscheidung]).Single();
        var geaendert = PruefBewertung.Bewerten([Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "b"))], [entscheidung]).Single();
        var fremd = PruefBewertung.Bewerten([Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "RE-2"))], [entscheidung]).Single();

        Assert.AreEqual(PruefhinweisZustand.Entschieden, gleich.Zustand);
        Assert.AreEqual(PruefhinweisZustand.GeaendertSeitEntscheidung, geaendert.Zustand);
        Assert.AreSame(entscheidung, geaendert.Entscheidung);
        Assert.AreEqual(PruefhinweisZustand.Offen, fremd.Zustand);
        Assert.IsNull(fremd.Entscheidung);
    }

    [TestMethod]
    public void Zaehlen_CountsOpenBySeverity_AndDecidedApart()
    {
        var fehler = new Pruefhinweis("A", PruefSchwere.Fehler, "Satz.", [PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "x")]);
        var ansehen = new Pruefhinweis("B", PruefSchwere.BitteAnsehen, "Satz.", [PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "y")]);
        var entschieden = new Pruefhinweis("C", PruefSchwere.BitteAnsehen, "Satz.", [PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "z")]);
        var entscheidung = Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), entschieden, "Geprüft, passt.", Anna);

        var zahlen = PruefBewertung.Zaehlen(PruefBewertung.Bewerten([fehler, ansehen, entschieden], [entscheidung]));

        Assert.AreEqual(new PruefZahlen(1, 1, 0, 1), zahlen);
        Assert.IsFalse(zahlen.Sauber);
        Assert.IsTrue(new PruefZahlen(0, 0, 4, 2).Sauber, "Plain hints may stay.");
    }

    [TestMethod]
    public void Entscheidung_NeedsAReason_AndAPerson()
    {
        var hinweis = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "RE-1"));

        Assert.AreEqual(FieldErrorCode.Required, FieldErrorCodeOf(" "));
        Assert.AreEqual(FieldErrorCode.TooLong, FieldErrorCodeOf(new string('x', Pruefentscheidung.BegruendungMaxLength + 1)));
        Assert.IsEmpty(Pruefentscheidung.Validate("Bewusst so."));
        Assert.ThrowsExactly<ArgumentException>(() => Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "", Anna));
        Assert.ThrowsExactly<ArgumentException>(() => Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "Grund.", new Confirmation(Guid.Empty, Anna.At)));
    }

    [TestMethod]
    public void Entscheidung_Erneuern_TakesTheNewStandAndReason()
    {
        var id = Guid.NewGuid();
        var alt = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "a"));
        var neu = Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, id, "RE-1", stand: "b"));
        var entscheidung = Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), alt, "Erster Grund.", Anna);

        entscheidung.Erneuern(neu, "  Zweiter Grund.  ", Anna);

        Assert.IsTrue(entscheidung.Gilt(neu));
        Assert.IsFalse(entscheidung.Gilt(alt));
        Assert.AreEqual(("Zweiter Grund.", 1), (entscheidung.Begruendung, entscheidung.Version));
        Assert.ThrowsExactly<ArgumentException>(() => entscheidung.Erneuern(Hinweis(PruefVerweis.Of(PruefVerweisArt.Buchung, Guid.NewGuid(), "x")), "Grund.", Anna));
    }

    [TestMethod]
    public void Pruefe_OnCleanBooks_FindsNothing()
    {
        // A year of steady grid bills and feed-in credits, each with its Beleg: nothing to say.
        var buchungen = Enumerable.Range(1, 12)
            .SelectMany(monat => new[]
            {
                Ausgabe(Netzbetreiber, $"NB-{monat}", Tag(monat, 3), 12.40m + monat),
                Einnahme(Stromabnehmer, $"GS-{monat}", Tag(monat, 5), 60m + (monat * 15m)),
            })
            .ToList();

        var hinweise = Pruefregeln.Pruefe(Grundlagen(buchungen));

        Assert.IsEmpty(hinweise, string.Join("\n", hinweise.Select(hinweis => hinweis.Text)));
    }

    [TestMethod]
    public void Pruefe_IsDeterministic_AndOrdersBySeverity()
    {
        var a = Ausgabe(Elektro, "RE-1", Tag(3, 2), 100m);
        var b = Ausgabe(Elektro, "RE-1", Tag(3, 5), 100m) with { Belege = 0 };
        var grundlagen = Grundlagen([a, b]);

        var erst = Pruefregeln.Pruefe(grundlagen);
        var zweit = Pruefregeln.Pruefe(grundlagen);

        CollectionAssert.AreEqual(erst.Select(hinweis => hinweis.Schluessel).ToList(), zweit.Select(hinweis => hinweis.Schluessel).ToList());
        Assert.AreEqual(PruefSchwere.Fehler, erst[0].Schwere);
        CollectionAssert.AreEqual(erst.Select(hinweis => hinweis.Schwere).Order().ToList(), erst.Select(hinweis => hinweis.Schwere).ToList());
        Assert.HasCount(erst.Count, erst.Select(hinweis => hinweis.Schluessel).Distinct());
    }

    [TestMethod]
    public void EveryRule_HasAStableUniqueCode_AndATitle()
    {
        var codes = Pruefregeln.Alle.Select(regel => regel.Code).ToList();

        Assert.HasCount(codes.Count, codes.Distinct());
        Assert.IsTrue(Pruefregeln.Alle.All(regel => regel.Code.Length <= Pruefentscheidung.RegelMaxLength && !string.IsNullOrWhiteSpace(regel.Titel)));
        Assert.AreEqual("Belegnummer doppelt", Pruefregeln.Titel("DubletteBelegnummer"));
        Assert.AreEqual("Unbekannt", Pruefregeln.Titel("Unbekannt"));
    }

    private static FieldErrorCode FieldErrorCodeOf(string begruendung) => Pruefentscheidung.Validate(begruendung).Single().Code;
}
