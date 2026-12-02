using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using static HumerBuchhaltung.Domain.Tests.Pruefung.PruefDaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>The review by the language model: what it is shown, what of its answer counts, and how it becomes Prüfhinweise. Invented values.</summary>
[TestClass]
public sealed class PruefDurchsichtRegelnTests
{
    [TestMethod]
    public void Auswaehlen_MarksTheBuchungenInOrder_AndNamesKnownHintsByMarker()
    {
        var spaet = Ausgabe(Elektro, "RE-2", Tag(6, 1), 100m, kategorie: Instandhaltung);
        var frueh = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m, kategorie: Instandhaltung) with { Begruendung = "Zeile eins\n\tZeile  zwei" };
        var grundlagen = Grundlagen([spaet, frueh]);
        var bekannt = new Pruefhinweis("BelegFehlt", PruefSchwere.BitteAnsehen, "Beleg fehlt.", [PruefVerweis.Of(PruefVerweisArt.Buchung, spaet.Id, "RE-2")]);

        var auswahl = PruefDurchsichtRegeln.Auswaehlen(grundlagen, [bekannt]);

        Assert.AreEqual((2, 2, false), (auswahl.Durchgesehen, auswahl.Gesamt, auswahl.Gekuerzt));
        Assert.AreEqual(frueh.Id, auswahl.Marken["B1"]);
        Assert.AreEqual(spaet.Id, auswahl.Marken["B2"]);
        Assert.AreEqual("Zeile eins Zeile zwei", auswahl.Zeilen[0].Begruendung, "One line, no control characters.");
        Assert.AreEqual("Elektro Probe", auswahl.Zeilen[0].Partner);
        Assert.AreEqual("Instandhaltung", auswahl.Zeilen[0].Positionen[0].Kategorie);
        Assert.HasCount(1, auswahl.Bekannt);
        CollectionAssert.AreEqual(new[] { "B2" }, auswahl.Bekannt[0].Marken.ToArray());
    }

    [TestMethod]
    public void Auswaehlen_ALargeScope_SendsTheFirstPartOnly_AndSaysSo()
    {
        var buchungen = Enumerable.Range(0, PruefDurchsichtRegeln.MaxBuchungen + 5).Select(nr => Ausgabe(Elektro, $"RE-{nr}", Tag(1, 1).AddDays(nr % 300), 10m)).ToList();

        var auswahl = PruefDurchsichtRegeln.Auswaehlen(Grundlagen(buchungen), []);

        Assert.AreEqual((PruefDurchsichtRegeln.MaxBuchungen, PruefDurchsichtRegeln.MaxBuchungen + 5, true), (auswahl.Durchgesehen, auswahl.Gesamt, auswahl.Gekuerzt));
        var gesendet = auswahl.Marken.Values.ToHashSet();
        var letzterGesendet = auswahl.Zeilen[^1].Belegdatum;
        Assert.IsTrue(buchungen.Where(buchung => !gesendet.Contains(buchung.Id)).All(buchung => buchung.Belegdatum >= letzterGesendet), "The earliest by Belegdatum are sent.");
    }

    [TestMethod]
    public void Auswaehlen_IsTheSame_InWhateverOrderTheBuchungenCome()
    {
        var buchungen = Enumerable.Range(0, PruefDurchsichtRegeln.MaxBuchungen + 20).Select(nr => Ausgabe(Elektro, $"RE-{nr % 7}", Tag(1, 1).AddDays(nr % 3), 10m)).ToList();

        var vorwaerts = PruefDurchsichtRegeln.Auswaehlen(Grundlagen(buchungen), []);
        var rueckwaerts = PruefDurchsichtRegeln.Auswaehlen(Grundlagen([.. Enumerable.Reverse(buchungen)]), []);

        CollectionAssert.AreEqual(vorwaerts.Marken.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList(), rueckwaerts.Marken.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList(), "Belegdatum, then Belegnummer, then ID.");
    }

    [TestMethod]
    public void Uebernehmen_DropsInventedMarkers_NeverMakesAnError_AndShortensTheReason()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var auswahl = PruefDurchsichtRegeln.Auswaehlen(Grundlagen([buchung]), []);
        PruefVermutungRoh?[] roh =
        [
            new(["B99"], "vermutlich_privat", "bitte_ansehen", "Erfunden."),
            new(["B1", "B42"], "fehler", "fehler", new string('x', 1000)),
            new(["B1"], "vermutlich_privat", "bitte_ansehen", "Vielleicht privat."),
            new(["B1"], "vermutlich_privat", "hinweis", "Noch einmal dasselbe."),
            null,
        ];

        var uebernahme = PruefDurchsichtRegeln.Uebernehmen(auswahl, roh);

        Assert.HasCount(2, uebernahme.Vermutungen);
        Assert.AreEqual(3, uebernahme.Verworfen);
        var sonstiges = uebernahme.Vermutungen[0];
        Assert.AreEqual((PruefVermutungArt.Sonstiges, PruefSchwere.Hinweis), (sonstiges.Art, sonstiges.Schwere), "An unknown kind is „sonstiges“, an unknown weight a plain hint.");
        Assert.AreEqual(PruefDurchsichtRegeln.BegruendungMaxLength, sonstiges.Begruendung.Length);
        CollectionAssert.AreEqual(new[] { buchung.Id }, sonstiges.Buchungen.ToArray());
        Assert.AreEqual(PruefSchwere.BitteAnsehen, uebernahme.Vermutungen[1].Schwere);
    }

    [TestMethod]
    public void Uebernehmen_KeepsAtMostTheLimit()
    {
        var buchungen = Enumerable.Range(1, 40).Select(nr => Ausgabe(Elektro, $"RE-{nr}", Tag(2, 1), nr)).ToList();
        var auswahl = PruefDurchsichtRegeln.Auswaehlen(Grundlagen(buchungen), []);
        var roh = Enumerable.Range(1, 40).Select(nr => (PruefVermutungRoh?)new PruefVermutungRoh([$"B{nr}"], "ungewoehnlicher_betrag", "hinweis", "Auffällig.")).ToList();

        var uebernahme = PruefDurchsichtRegeln.Uebernehmen(auswahl, roh);

        Assert.HasCount(PruefDurchsichtRegeln.MaxVermutungen, uebernahme.Vermutungen);
        Assert.AreEqual(40 - PruefDurchsichtRegeln.MaxVermutungen, uebernahme.Verworfen);
    }

    [TestMethod]
    public void Hinweise_AreOfTheAssistent_WithAStableKey_AndDropGoneBuchungen()
    {
        var bleibt = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var weg = Guid.NewGuid();
        var grundlagen = Grundlagen([bleibt]);
        PruefVermutung[] vermutungen =
        [
            new(PruefVermutungArt.VermutlichPrivat, PruefSchwere.BitteAnsehen, "Vielleicht privat.", [bleibt.Id, weg]),
            new(PruefVermutungArt.FehlendeGegenbuchung, PruefSchwere.Fehler, "Gegenbuchung fehlt.", [bleibt.Id]),
            new(PruefVermutungArt.Sonstiges, PruefSchwere.Hinweis, "Nur noch fort.", [weg]),
        ];

        var hinweise = PruefDurchsichtRegeln.Hinweise(grundlagen, vermutungen);
        var nochmal = PruefDurchsichtRegeln.Hinweise(grundlagen, vermutungen);

        Assert.HasCount(2, hinweise);
        Assert.IsTrue(hinweise.All(hinweis => hinweis.Quelle == PruefQuelle.Assistent));
        Assert.IsFalse(hinweise.Any(hinweis => hinweis.Schwere == PruefSchwere.Fehler), "Whatever was stored, a conjecture is never an error.");
        Assert.AreEqual("KiVermutlichPrivat", hinweise[0].Regel);
        Assert.AreEqual("Von der KI vermutet: vermutlich privat", Pruefregeln.Titel(hinweise[0].Regel));
        Assert.HasCount(1, hinweise[0].Verweise);
        Assert.AreEqual(hinweise[0].Schluessel, nochmal[0].Schluessel);
        Assert.IsTrue(PruefDurchsichtRegeln.IstVermutung(hinweise[0].Regel));
        Assert.IsFalse(PruefDurchsichtRegeln.IstVermutung("Ki3"));
    }

    [TestMethod]
    public void Zaehlen_CountsConjecturesApart_SoTheyNeverMakeAScopeUnclean()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var grundlagen = Grundlagen([buchung]);
        var vermutung = PruefDurchsichtRegeln.Hinweise(grundlagen, [new PruefVermutung(PruefVermutungArt.VermutlichAnlage, PruefSchwere.BitteAnsehen, "Anlage?", [buchung.Id])]);

        var zahlen = PruefBewertung.Zaehlen(PruefBewertung.Bewerten(vermutung, []));

        Assert.AreEqual((0, 0, 1), (zahlen.BitteAnsehen, zahlen.Offen, zahlen.Vermutungen));
        Assert.IsTrue(zahlen.Sauber);
    }

    [TestMethod]
    public void Hinweise_ABuchungCorrectedSinceTheReview_MakesItsConjectureOutdated()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var andere = Ausgabe(Elektro, "RE-2", Tag(3, 1), 100m);
        var damals = Grundlagen([buchung, andere]);
        var gespeichert = PruefDurchsichtRegeln.MitStand(damals,
        [
            new PruefVermutung(PruefVermutungArt.VermutlichPrivat, PruefSchwere.BitteAnsehen, "Vielleicht privat.", [buchung.Id]),
            new PruefVermutung(PruefVermutungArt.Sonstiges, PruefSchwere.Hinweis, "Auffällig.", [andere.Id]),
        ]);

        var unveraendert = PruefDurchsichtRegeln.Hinweise(Grundlagen([buchung with { Begruendung = "Erklärt." }, andere]), gespeichert);
        var korrigiert = PruefDurchsichtRegeln.Hinweise(Grundlagen([buchung with { Belegnummer = "RE-1a" }, andere]), gespeichert);

        Assert.IsTrue(gespeichert.All(vermutung => vermutung.Stand?.Length == Pruefentscheidung.StandLength));
        Assert.IsFalse(unveraendert.Any(hinweis => hinweis.Ueberholt), "A reason written to it is no correction.");
        Assert.AreEqual((true, false), (korrigiert[0].Ueberholt, korrigiert[1].Ueberholt), "Only the conjecture about the corrected Buchung.");
        Assert.AreEqual(unveraendert[0].Schluessel, korrigiert[0].Schluessel, "The key stays; only its state changes.");
    }

    [TestMethod]
    public void Hinweise_StoredWithoutAStand_StayAsTheyAre()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);

        var hinweise = PruefDurchsichtRegeln.Hinweise(Grundlagen([buchung with { Belegnummer = "RE-1a" }]), [new PruefVermutung(PruefVermutungArt.Sonstiges, PruefSchwere.Hinweis, "Alt gespeichert.", [buchung.Id])]);

        Assert.IsFalse(hinweise.Single().Ueberholt);
    }

    [TestMethod]
    public void Bewerten_AnOutdatedConjecture_CountsNowhere_ButADecisionOnTheNewStandHolds()
    {
        var buchung = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var gespeichert = PruefDurchsichtRegeln.MitStand(Grundlagen([buchung]), [new PruefVermutung(PruefVermutungArt.VermutlichAnlage, PruefSchwere.BitteAnsehen, "Anlage?", [buchung.Id])]);
        var jetzt = Grundlagen([buchung with { Belegnummer = "RE-1a" }]);
        var hinweis = PruefDurchsichtRegeln.Hinweise(jetzt, gespeichert).Single();
        var wer = new Confirmation(Guid.NewGuid(), new DateTimeOffset(2026, 4, 2, 9, 0, 0, TimeSpan.Zero));

        var ohne = PruefBewertung.Bewerten([hinweis], []);
        var entschieden = PruefBewertung.Bewerten([hinweis], [Pruefentscheidung.Create(Guid.NewGuid(), Guid.NewGuid(), hinweis, "Ersatzteil.", wer)]);

        Assert.AreEqual(PruefhinweisZustand.GeaendertSeitDurchsicht, ohne.Single().Zustand);
        Assert.IsFalse(ohne.Single().IstOffen);
        Assert.AreEqual((0, 0, 0), (PruefBewertung.Zaehlen(ohne).Vermutungen, PruefBewertung.Zaehlen(ohne).Entschieden, PruefBewertung.Zaehlen(ohne).Offen));
        Assert.AreEqual(PruefhinweisZustand.Entschieden, entschieden.Single().Zustand, "Decided on the stand as it is now, the decision holds.");
    }

    [TestMethod]
    public void DatenStand_ChangesWithABuchung_NotWithTheOrder()
    {
        var eins = Ausgabe(Elektro, "RE-1", Tag(2, 1), 100m);
        var zwei = Ausgabe(Elektro, "RE-2", Tag(3, 1), 100m);

        var vorher = PruefDurchsichtRegeln.DatenStand(Grundlagen([eins, zwei]));

        Assert.AreEqual(vorher, PruefDurchsichtRegeln.DatenStand(Grundlagen([zwei, eins])));
        Assert.AreNotEqual(vorher, PruefDurchsichtRegeln.DatenStand(Grundlagen([eins, zwei with { Begruendung = "Neu begründet." }])));
        Assert.AreNotEqual(vorher, PruefDurchsichtRegeln.DatenStand(Grundlagen([eins, zwei with { Belegnummer = "RE-3" }])));
        Assert.AreEqual(PruefDurchsicht.DatenStandLength, vorher.Length);
    }

    [TestMethod]
    public void Durchsicht_TakesOverItsFigures_AndNamesThePerson()
    {
        var durchsicht = PruefDurchsicht.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-Q1");
        var wer = new Confirmation(Guid.NewGuid(), new DateTimeOffset(2026, 4, 2, 9, 0, 0, TimeSpan.Zero));

        durchsicht.Erfassen(wer, new string('a', 16), 3, 5, 1, "[]");

        Assert.AreEqual((3, 5, 1, wer.UserId, 1), (durchsicht.Durchgesehen, durchsicht.Gesamt, durchsicht.Anzahl, durchsicht.DurchgesehenVon, durchsicht.Version));
        Assert.ThrowsExactly<ArgumentException>(() => durchsicht.Erfassen(new Confirmation(Guid.Empty, wer.At), new string('a', 16), 1, 1, 0, "[]"));
        Assert.ThrowsExactly<ArgumentException>(() => durchsicht.Erfassen(wer, new string('a', 16), 6, 5, 0, "[]"));
    }
}
