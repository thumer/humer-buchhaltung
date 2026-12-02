using HumerBuchhaltung.Domain.Bank;

namespace HumerBuchhaltung.Domain.Tests.Bank;

/// <summary>The reader of the ELBA PDF list, with pages of invented words laid out as the bank prints them.</summary>
[TestClass]
public sealed class ElbaPdfTests
{
    /// <summary>Builds a page row by row; each row starts at a baseline below the one before.</summary>
    private sealed class Seite(int nummer)
    {
        private readonly List<PdfWort> _woerter = [];
        private double _y = 800;

        public Seite Zeile(params (double Links, string Text)[] woerter)
        {
            foreach (var (links, text) in woerter)
            {
                _woerter.Add(new PdfWort(text, links, links + (text.Length * 5), _y));
            }

            _y -= 13;
            return this;
        }

        /// <summary>A word ending at <paramref name="rechts"/>, as the amounts are right-aligned.</summary>
        public Seite Betragszeile(string datum, string text, string valuta, string betrag)
        {
            var textWoerter = text.Split(' ');
            var x = 86d;
            foreach (var wort in textWoerter)
            {
                _woerter.Add(new PdfWort(wort, x, x + (wort.Length * 5), _y));
                x += (wort.Length * 5) + 3;
            }

            _woerter.Add(new PdfWort(datum, 28, 74, _y));
            _woerter.Add(new PdfWort(valuta, 448, 494, _y));
            _woerter.Add(new PdfWort(betrag, 548 - (betrag.Length * 5), 548, _y));
            _woerter.Add(new PdfWort("EUR", 551, 568, _y));
            _y -= 13;
            return this;
        }

        public Seite Text(string text) => Zeile([.. Woerter(text)]);

        public Seite Kopf() =>
            Zeile((24, "02.12.26,"), (60, "08:15"), (300, "Umsätze"))
                .Zeile((28, "IBAN:"), (185, "AT61"), (208, "1904"), (231, "3002"), (254, "3457"), (277, "3201"))
                .Zeile((28, "Buchungstag:"), (198, "01.10.2026"), (246, "-"), (251, "30.11.2026"))
                .Zeile((28, "Datum"), (86, "Buchungstext"), (448, "Valuta"), (540, "Betrag"));

        public PdfSeite Fertig() => new(nummer, _woerter);

        private static IEnumerable<(double, string)> Woerter(string text)
        {
            var x = 86d;
            foreach (var wort in text.Split(' '))
            {
                yield return (x, wort);
                x += (wort.Length * 5) + 3;
            }
        }
    }

    private static PdfSeite ErsteSeite() =>
        new Seite(1).Kopf()
            .Zeile((28, "Oktober"), (59, "2026"))
            .Betragszeile("12.10.2026", "Stromabnehmer Muster AG", "12.10.2026", "158,59")
            .Text("Verwendungszweck: Gutschrift GS-2026-0901 IBAN")
            .Text("Auftraggeber: AT320000000000000815 BIC Auftraggeber: BSPLATW1XXX")
            .Betragszeile("17.10.2026", "Netzbetreiber Beispiel GmbH", "18.10.2026", "-1.212,19")
            .Text("Zahlungsreferenz: NB-2026-109 IBAN Zahlungsempfänger:")
            .Text("DE89370400440532013000 Empfänger-")
            .Text("Kennung: DE98ZZZ09999999999 Mandat: NB-0042")
            .Zeile((28, "30.10.2026"), (86, "Information"), (150, "zum"), (175, "Zinssatz:"))
            .Text("Habenzinsen 0,125 % p.a. ab 01.11.2026")
            .Zeile((24, "https://banking.example.invalid/umsaetze"), (560, "1/2"))
            .Fertig();

    private static PdfSeite LetzteSeite(string gutschriften = "158,59", string lastschriften = "-1.212,19", string ende = "4.946,40") =>
        new Seite(2)
            .Zeile((24, "02.12.26,"), (60, "08:15"), (300, "Umsätze"))
            .Zeile((28, "Datum"), (86, "Buchungstext"), (448, "Valuta"), (540, "Betrag"))
            .Zeile((28, "Kontostand"), (79, "per"), (96, "30.09.2026"), (508, "6.000,00"), (551, "EUR"))
            .Zeile((28, "Gutschriften"), (508, gutschriften), (551, "EUR"))
            .Zeile((28, "Lastschriften"), (505, lastschriften), (551, "EUR"))
            .Zeile((28, "Kontostand"), (79, "per"), (96, "02.12.2026"), (144, "08:15"), (513, ende), (551, "EUR"))
            .Zeile((28, "02.12.2026"), (77, "08:15"), (102, "Erstellt"), (155, "als:"), (171, "Demo"))
            .Fertig();

    [TestMethod]
    public void Lesen_ElbaList_ReadsEveryBookingWithItsText()
    {
        var auszug = ElbaPdf.Lesen([ErsteSeite(), LetzteSeite()]);

        Assert.IsTrue(auszug.Gelesen, string.Join(", ", auszug.Fehler));
        Assert.AreEqual(BankauszugArt.Pdf, auszug.Art);
        Assert.HasCount(2, auszug.Zeilen, "The notice about interest without amount is no booking.");
        Assert.AreEqual("AT611904300234573201", auszug.Iban);
        Assert.AreEqual(new DateOnly(2026, 10, 1), auszug.ZeitraumVon);

        var gutschrift = auszug.Zeilen[0];
        Assert.AreEqual(158.59m, gutschrift.Betrag);
        Assert.IsNull(gutschrift.BankZeitstempel);
        Assert.AreEqual("Stromabnehmer Muster AG", gutschrift.Teile.Gegenpartei, "The PDF prints the name without label.");
        Assert.AreEqual("AT320000000000000815", gutschrift.Teile.GegenIban, "„IBAN“ broken over two rows is a label again.");

        var lastschrift = auszug.Zeilen[1];
        Assert.AreEqual(-1212.19m, lastschrift.Betrag);
        Assert.AreEqual(new DateOnly(2026, 10, 18), lastschrift.Valuta);
        Assert.AreEqual("DE98ZZZ09999999999", lastschrift.Teile.CreditorId, "„Empfänger-“ and „Kennung:“ are joined again.");
        Assert.DoesNotContain("Habenzinsen", lastschrift.Text, "The notice's text does not go to the booking before it.");
        Assert.AreEqual(new BankauszugKontrolle(6000m, 4946.40m, 158.59m, -1212.19m), auszug.Kontrolle);
    }

    [TestMethod]
    public void Lesen_SumsThatDoNotMatch_AreRefused()
    {
        var auszug = ElbaPdf.Lesen([ErsteSeite(), LetzteSeite(gutschriften: "158,60")]);

        Assert.IsFalse(auszug.Gelesen);
        Assert.AreEqual(LesefehlerGrund.PdfSummen, auszug.Fehler.Single().Grund);
    }

    [TestMethod]
    public void Lesen_EndBalanceThatDoesNotMatch_IsRefused() =>
        Assert.AreEqual(LesefehlerGrund.PdfSummen, ElbaPdf.Lesen([ErsteSeite(), LetzteSeite(ende: "4.946,41")]).Fehler.Single().Grund);

    [TestMethod]
    public void Lesen_WithoutTextLayer_SaysSo() =>
        Assert.AreEqual(LesefehlerGrund.KeineTextschicht, ElbaPdf.Lesen([new PdfSeite(1, [])]).Fehler.Single().Grund);

    [TestMethod]
    public void Lesen_BookingsWithoutColumnTitles_AreRefused()
    {
        var ohneKopf = new Seite(1).Betragszeile("12.10.2026", "Stromabnehmer Muster AG", "12.10.2026", "158,59").Fertig();

        Assert.AreEqual(LesefehlerGrund.PdfAufbau, ElbaPdf.Lesen([ohneKopf]).Fehler.Single().Grund);
    }

    [TestMethod]
    public void Lesen_RowInTheAmountColumnThatFitsNoRule_IsRefusedWithPageAndRow()
    {
        var seite = new Seite(1).Kopf()
            .Betragszeile("12.10.2026", "Stromabnehmer Muster AG", "12.10.2026", "158,59")
            .Zeile((86, "Fortsetzung"), (520, "12,00"))
            .Fertig();

        var auszug = ElbaPdf.Lesen([seite]);

        Assert.AreEqual(LesefehlerGrund.PdfZeile, auszug.Fehler.Single().Grund);
        Assert.AreEqual(1, auszug.Fehler[0].Seite);
        Assert.AreEqual(6, auszug.Fehler[0].Zeile);
    }

    [TestMethod]
    public void Lesen_PageWithoutColumnTitles_IsRefusedWhenNoBalancesProveIt()
    {
        var ohneKopf = new Seite(2).Zeile((28, "Anlagen"), (86, "zum"), (110, "Konto"), (140, "siehe"), (170, "Beiblatt")).Fertig();

        var ohneSummen = ElbaPdf.Lesen([ErsteSeite(), ohneKopf]);
        var mitSummen = ElbaPdf.Lesen([ErsteSeite(), ohneKopf, LetzteSeite() with { Nummer = 3 }]);

        Assert.AreEqual(new BankauszugFehler(LesefehlerGrund.PdfAufbau, Seite: 2), ohneSummen.Fehler.Single());
        Assert.IsTrue(mitSummen.Gelesen, "The balances prove that no booking is missing on it.");
    }

    [TestMethod]
    public void Lesen_WithoutBalances_ReadsTheLinesWithoutCheck()
    {
        var auszug = ElbaPdf.Lesen([ErsteSeite()]);

        Assert.IsTrue(auszug.Gelesen);
        Assert.IsNull(auszug.Kontrolle);
    }
}
