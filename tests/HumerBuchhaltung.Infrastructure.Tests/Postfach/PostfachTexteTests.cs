using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>The sentences of „Aus dem Postfach“: fixed per outcome, with singular and plural right.</summary>
[TestClass]
public sealed class PostfachTexteTests
{
    [TestMethod]
    [DataRow(0, 0, 0, "Nichts Neues.")]
    [DataRow(1, 1, 0, "1 Beleg aus 1 E-Mail übernommen.")]
    [DataRow(3, 2, 0, "2 Belege aus 3 E-Mails übernommen.")]
    [DataRow(1, 0, 1, "1 neue E-Mail, kein Beleg übernommen. 1 Anhang ist unter „Aus dem Postfach“ zu klären.")]
    [DataRow(2, 1, 3, "1 Beleg aus 2 E-Mails übernommen. 3 Anhänge sind unter „Aus dem Postfach“ zu klären.")]
    public void Abgeholt_SaysWhatTheFetchDid(int nachrichten, int belege, int nichtUebernommen, string erwartet) =>
        Assert.AreEqual(erwartet, PostfachTexte.Abgeholt(nachrichten, belege, nichtUebernommen));

    [TestMethod]
    public void KeinBeleg_HasOneFixedSentencePerKind()
    {
        Assert.AreEqual("Kein Beleg: Allgemeine Geschäftsbedingungen.", PostfachTexte.Ergebnis(PostfachAnhangErgebnis.KeinBeleg, PostfachBelegArt.Agb));

        var saetze = Enum.GetValues<PostfachBelegArt>().Select(art => PostfachTexte.KeinBeleg(art)).Append(PostfachTexte.KeinBeleg(null)).ToList();
        Assert.HasCount(saetze.Count, saetze.Distinct(), "Every kind has a sentence of its own.");
    }

    [TestMethod]
    public void EveryOutcomeAndFailure_HasASentence()
    {
        foreach (var ergebnis in Enum.GetValues<PostfachAnhangErgebnis>())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(PostfachTexte.Ergebnis(ergebnis, null)), ergebnis.ToString());
        }

        foreach (var failure in Enum.GetValues<PostfachImportFailure>())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(PostfachTexte.Fehler(failure)), failure.ToString());
        }

        foreach (var grund in Enum.GetValues<BelegFailure>())
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(PostfachTexte.NichtVerschiebbar(grund)), grund.ToString());
        }
    }

    [TestMethod]
    public void Monatslimit_NamesTheLimit()
    {
        StringAssert.Contains(PostfachTexte.Monatslimit(200), "200 abgeholte Belege");
        StringAssert.Contains(PostfachTexte.Monatslimit(1), "1 abgeholten Beleg");
    }

    [TestMethod]
    public void Abgeholt_NamesWhatWaitsInTheSharedFolder()
    {
        Assert.AreEqual("1 Anhang aus dem gemeinsamen Ordner ist einer Firma zuzuordnen.", PostfachTexte.Abgeholt(0, 0, 0, 1));
        Assert.AreEqual("1 Beleg aus 1 E-Mail übernommen. 2 Anhänge aus dem gemeinsamen Ordner sind einer Firma zuzuordnen.", PostfachTexte.Abgeholt(1, 1, 0, 2));
        Assert.AreEqual("Nichts Neues.", PostfachTexte.Abgeholt(0, 0, 0));
    }

    [TestMethod]
    public void Hinweise_AtABeleg_NameTheOtherFirmOnlyWhenGiven()
    {
        Assert.AreEqual("Sieht nach einem Beleg für Vermittlung Beispiel aus.", PostfachTexte.AndereFirma("Vermittlung Beispiel"));
    }

    [TestMethod]
    public void Zuordnung_HasASentenceForEveryKind_AndZuordnenVerborgenCounts()
    {
        foreach (var art in Enum.GetValues<PostfachBelegArt>().Select(art => (PostfachBelegArt?)art).Append(null))
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(PostfachTexte.Zuordnung(art)), art?.ToString() ?? "null");
        }

        StringAssert.StartsWith(PostfachTexte.ZuordnenVerborgen(1), "1 Anhang aus dem gemeinsamen Ordner wartet");
        StringAssert.StartsWith(PostfachTexte.ZuordnenVerborgen(3), "3 Anhänge aus dem gemeinsamen Ordner warten");
    }
}
