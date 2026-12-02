using HumerBuchhaltung.Domain.Bank;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>Recognising lines imported before: the same statement twice, overlaps, equal lines, CSV and PDF of one booking.</summary>
[TestClass]
public sealed class DublettenpruefungTests
{
    private static Bankzeile Zeile(int tag, decimal betrag, string text = "Zahlungsreferenz: Kontoführung", string? zeitstempel = "auto") =>
        new(
            new DateOnly(2026, 10, tag),
            new DateOnly(2026, 10, tag),
            betrag,
            "EUR",
            text,
            zeitstempel == "auto" ? $"{tag:D2}.10.2026 06:00:00:{(int)(betrag * 100) % 1000:D3}" : zeitstempel,
            Buchungstext.Zerlegen(text));

    private static List<GespeicherteBankzeile> Gespeichert(IReadOnlyList<Bankzeile> zeilen)
    {
        var fingerabdruecke = Bankfingerabdruck.Berechnen(zeilen);
        return [.. zeilen.Select((zeile, index) => new GespeicherteBankzeile(Guid.NewGuid(), fingerabdruecke[index], zeile.Buchungsdatum, zeile.Betrag, zeile.Text))];
    }

    [TestMethod]
    public void Pruefen_SameStatementTwice_FindsEveryLine()
    {
        Bankzeile[] auszug = [Zeile(1, -5m), Zeile(2, 100m, "Auftraggeber: Stromabnehmer Muster AG"), Zeile(3, -12.19m)];

        var befunde = Dublettenpruefung.Pruefen(auszug, Gespeichert(auszug));

        Assert.IsTrue(befunde.All(befund => befund.Stand == Dublettenstand.SchonVorhanden));
    }

    [TestMethod]
    public void Pruefen_LaterStatementRepeatingEarlierLines_AddsOnlyTheNewOnes()
    {
        Bankzeile[] frueher = [Zeile(1, -5m), Zeile(2, 100m)];
        Bankzeile[] spaeter = [Zeile(2, 100m), Zeile(3, -12.19m), Zeile(4, 8m)];

        var befunde = Dublettenpruefung.Pruefen(spaeter, Gespeichert(frueher));

        CollectionAssert.AreEqual(new[] { Dublettenstand.SchonVorhanden, Dublettenstand.Neu, Dublettenstand.Neu }, befunde.Select(befund => befund.Stand).ToArray());
    }

    [TestMethod]
    public void Pruefen_TwoTrulyEqualLinesOfOneDay_BothStayAndAreFoundAgain()
    {
        // Without time stamp (as in the PDF) the two lines are equal in everything; the running number tells them apart.
        var gleich = Zeile(5, -2.50m, "Zahlungsreferenz: Spesen", zeitstempel: null);
        Bankzeile[] auszug = [gleich, gleich];

        var fingerabdruecke = Bankfingerabdruck.Berechnen(auszug);
        Assert.AreNotEqual(fingerabdruecke[0], fingerabdruecke[1]);
        Assert.IsTrue(Dublettenpruefung.Pruefen(auszug, []).All(befund => befund.Stand == Dublettenstand.Neu));
        Assert.IsTrue(Dublettenpruefung.Pruefen(auszug, Gespeichert(auszug)).All(befund => befund.Stand == Dublettenstand.SchonVorhanden));

        // A first file had only one of them (exported in the middle of the day): the second is new.
        var befunde = Dublettenpruefung.Pruefen(auszug, Gespeichert([gleich]));
        CollectionAssert.AreEqual(new[] { Dublettenstand.SchonVorhanden, Dublettenstand.Neu }, befunde.Select(befund => befund.Stand).ToArray());
    }

    [TestMethod]
    public void Pruefen_SameBookingFromPdfAfterCsv_IsQuestionableNotNew()
    {
        var ausCsv = Zeile(6, -71.82m, "Zahlungsempfänger: Mobilfunk Muster AG Zahlungsreferenz: MF-7714");
        var ausPdf = ausCsv with { BankZeitstempel = null, Text = "Mobilfunk Muster AG Zahlungsreferenz: MF-7714" };
        var gespeichert = Gespeichert([ausCsv]);

        var befund = Dublettenpruefung.Pruefen([ausPdf], gespeichert).Single();

        Assert.AreEqual(Dublettenstand.Fraglich, befund.Stand);
        Assert.AreEqual(gespeichert[0].Id, befund.VorhandeneId);
    }

    [TestMethod]
    public void Pruefen_TimeStampChangedByTheBank_IsQuestionableNotDoubled()
    {
        var zeile = Zeile(7, -336m);

        var befund = Dublettenpruefung.Pruefen([zeile with { BankZeitstempel = "07.10.2026 09:00:00:000" }], Gespeichert([zeile])).Single();

        Assert.AreEqual(Dublettenstand.Fraglich, befund.Stand);
    }

    [TestMethod]
    public void Pruefen_LineMatchedExactly_DoesNotMakeAnotherOfTheSameDayQuestionable()
    {
        var erste = Zeile(8, -10m, "Zahlungsreferenz: A");
        var zweite = Zeile(8, -10m, "Zahlungsreferenz: B") with { BankZeitstempel = "08.10.2026 07:00:00:000" };

        var befunde = Dublettenpruefung.Pruefen([erste, zweite], Gespeichert([erste]));

        CollectionAssert.AreEqual(new[] { Dublettenstand.SchonVorhanden, Dublettenstand.Neu }, befunde.Select(befund => befund.Stand).ToArray());
    }

    [TestMethod]
    public void Berechnen_SameContent_SameFingerprintInAnyFile()
    {
        var zeile = Zeile(9, 1m);

        Assert.AreEqual(Bankfingerabdruck.Berechnen([zeile])[0], Bankfingerabdruck.Berechnen([Zeile(1, 2m), zeile])[1]);
        Assert.AreEqual(Bankfingerabdruck.Length, Bankfingerabdruck.Berechnen([zeile])[0].Length);
        Assert.AreEqual(
            Bankfingerabdruck.Berechnen([zeile])[0],
            Bankfingerabdruck.Berechnen([zeile with { Text = "Zahlungsreferenz:   Kontoführung" }])[0],
            "Blanks do not matter.");
    }
}
