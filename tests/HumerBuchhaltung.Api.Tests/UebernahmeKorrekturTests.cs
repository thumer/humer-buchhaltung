using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Domain.Uebernahmen;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The takeover when the workbooks are corrected after a first upload, rows move, quarters come in separate files,
/// a quarter is reported in between, or the file is broken or too large. All values invented.
/// </summary>
public sealed partial class UebernahmeTests
{
    [TestMethod]
    public async Task CorrectedFile_NamesRowsNoLongerInTheWorkbook_AndItsTotalsCountWithoutNewRows()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, Gutschrift(7), Reparatur(23), Kabel(24))))).StatusCode);

        // The repair was emptied in the workbook; nothing else is new.
        var korrigiert = Datei(Einfach(1, Gutschrift(7), Kabel(24)));
        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = korrigiert }));
        Assert.AreEqual(0, probe.GetProperty("neu").GetInt32());
        Assert.AreEqual(1, probe.GetProperty("nichtMehrInDerMappe").GetInt32());
        Assert.IsTrue(probe.GetProperty("speichert").GetBoolean(), "Another file: its totals are to count.");
        var fehlt = probe.GetProperty("quartale")[0].GetProperty("nichtMehrInDerMappe")[0];
        Assert.AreEqual("Tabelle1!23", fehlt.GetProperty("quelle").GetString());
        Assert.AreEqual("Vorschlag", fehlt.GetProperty("stand").GetString());
        StringAssert.Contains(fehlt.GetProperty("weg").GetString(), "im Eingang");

        var ergebnis = await OkAsync(await EinreichenAsync(books, korrigiert));
        Assert.AreEqual(0, ergebnis.GetProperty("eingereicht").GetInt32());
        Assert.AreEqual(1, ergebnis.GetProperty("nichtMehrInDerMappe").GetInt32());
        Assert.AreEqual(2, await CountAsync<Uebernahme>(books));

        // The comparison measures against the corrected workbook now: the repair still in the Eingang is what differs.
        await ConfirmAsync(books, belegnummer => belegnummer != "Übernahme 1/2026 Z23");
        var q1 = (await VergleichAsync(books)).GetProperty("quartale")[0];
        Assert.AreEqual(KabelBetrag.Netto, Wert(q1, "AusgabenNetto").GetProperty("mappe").GetDecimal());
        Assert.IsTrue(q1.GetProperty("stimmt").GetBoolean(), q1.ToString());

        // The same file once more: nothing to do, nothing stored.
        var (status, _, _) = await ProblemAsync(await EinreichenAsync(books, korrigiert));
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.AreEqual(2, await CountAsync<Uebernahme>(books));
    }

    [TestMethod]
    public async Task DeletedRowAbove_RowsBelowAreRecognisedAsMoved_NotHandedInTwice()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, Gutschrift(7), Reparatur(23), Kabel(24), Kabel(25, "Stecker", 12.00m))))).StatusCode);

        // Row 23 was deleted: 24 and 25 moved up by one.
        var verschoben = Datei(Einfach(1, Gutschrift(7), Kabel(23), Kabel(24, "Stecker", 12.00m)));
        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = verschoben }));
        var q1 = probe.GetProperty("quartale")[0];
        Assert.AreEqual(2, probe.GetProperty("verschoben").GetInt32());
        Assert.AreEqual(0, probe.GetProperty("neu").GetInt32());
        Assert.AreEqual(0, probe.GetProperty("geaendert").GetInt32());
        Assert.AreEqual("Tabelle1!24", Row(q1, "2026-Q1/Tabelle1/23").GetProperty("vorherQuelle").GetString());
        Assert.AreEqual("Tabelle1!23", q1.GetProperty("nichtMehrInDerMappe")[0].GetProperty("quelle").GetString());

        var ergebnis = await OkAsync(await EinreichenAsync(books, verschoben));
        Assert.AreEqual(2, ergebnis.GetProperty("verschoben").GetInt32());
        Assert.AreEqual(0, ergebnis.GetProperty("eingereicht").GetInt32());
        Assert.HasCount(4, await ListVorschlaegeAsync(books), "No row became a second Vorschlag.");

        // Read again, the moved rows stand where they are now; the deleted row is still named, once.
        var danach = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = verschoben }));
        Assert.AreEqual(3, danach.GetProperty("schonUebernommen").GetInt32());
        Assert.AreEqual(1, danach.GetProperty("nichtMehrInDerMappe").GetInt32());
        Assert.AreEqual(4, await CountAsync<UebernahmeZeile>(books));
    }

    [TestMethod]
    public async Task RemovedRow_IsHandedInAgainOnlyOnRequest()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Einfach(1, Gutschrift(7), Reparatur(23), Kabel(24)));
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, datei)).StatusCode);
        var vorschlag = Vorschlag(await ListVorschlaegeAsync(books), "Übernahme 1/2026 Z23").GetProperty("buchung");
        using (var reject = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/reject", new { vorschlaege = new[] { new { id = vorschlag.GetProperty("id").GetGuid(), version = vorschlag.GetProperty("version").GetInt32() } } }))
        {
            Assert.AreEqual(HttpStatusCode.OK, reject.StatusCode);
        }

        // A confirmed, unreported Buchung deleted in the Buchungen counts as removed too.
        await ConfirmAsync(books, belegnummer => belegnummer == "Übernahme 1/2026 Z24");
        var kabel = (await OkAsync(await books.Client.GetAsync($"{books.Path}/buchungen?jahr=2026"))).GetProperty("buchungen").EnumerateArray().Single(entry => entry.GetProperty("belegnummer").GetString() == "Übernahme 1/2026 Z24");
        using (var delete = await books.Client.DeleteAsync($"{books.Path}/buchungen/{kabel.GetProperty("id").GetGuid()}?version={kabel.GetProperty("version").GetInt32()}"))
        {
            Assert.IsTrue(delete.IsSuccessStatusCode, await delete.Content.ReadAsStringAsync());
        }

        var probe = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei }));
        foreach (var key in new[] { "2026-Q1/Tabelle1/23", "2026-Q1/Tabelle1/24" })
        {
            var row = Row(probe.GetProperty("quartale")[0], key);
            Assert.AreEqual("Entfernt", row.GetProperty("stand").GetString());
            Assert.IsTrue(row.GetProperty("erneut").GetBoolean());
        }

        var vergleich = (await VergleichAsync(books)).GetProperty("quartale")[0];
        Assert.AreEqual(2, vergleich.GetProperty("entfernt").GetInt32());
        Assert.IsFalse(vergleich.GetProperty("erklaerungen").EnumerateArray().Any(entry => entry.GetProperty("text").GetString()!.Contains("im Eingang abgelehnt", StringComparison.Ordinal)));

        // Without the request nothing comes back; with it exactly the row asked for.
        Assert.AreEqual(HttpStatusCode.Conflict, (await EinreichenAsync(books, datei)).StatusCode);
        var erneut = await OkAsync(await EinreichenAsync(books, datei, erneut: ["2026-Q1/Tabelle1/23"]));
        Assert.AreEqual(1, erneut.GetProperty("erneut").GetInt32());
        Assert.AreEqual("Vorschlag", Vorschlag(await ListVorschlaegeAsync(books), "Übernahme 1/2026 Z23").GetProperty("buchung").GetProperty("status").GetString());
        Assert.AreEqual(3, await CountAsync<UebernahmeZeile>(books));
        var nochmal = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei }));
        Assert.AreEqual("Vorschlag", Row(nochmal.GetProperty("quartale")[0], "2026-Q1/Tabelle1/23").GetProperty("stand").GetString());
    }

    [TestMethod]
    public async Task ReportedQuarter_ARepairConfirmedLateCountsInIt_AsADifferenceToTheReport_AndOpenOnesAreExplained()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, Gutschrift(7), Gutschrift(8, 99.99m), Reparatur(23)), Einfach(2, Gutschrift(7, 310.05m, new DateOnly(2026, 4, 28)))))).StatusCode);

        // Only the first credit note of Q1 is confirmed before Q1 is reported.
        await ConfirmAsync(books, belegnummer => belegnummer is "Übernahme 1/2026 Z7" or "Übernahme 2/2026 Z7");
        using (var melden = await books.Client.PostAsJsonAsync($"{books.Path}/uva/2026-Q1/meldung", new { gemeldetAm = "2026-05-12", trotzOffenerVorschlaege = true }))
        {
            Assert.AreEqual(HttpStatusCode.OK, melden.StatusCode, await melden.Content.ReadAsStringAsync());
        }

        // The repair confirmed afterwards counts in Q1 by its dates (docs/AENDERN-STATT-STORNO.md: nothing is caught up).
        await ConfirmAsync(books, belegnummer => belegnummer == "Übernahme 1/2026 Z23");
        var vergleich = await VergleichAsync(books);
        var q1 = vergleich.GetProperty("quartale")[0];
        var q2 = vergleich.GetProperty("quartale")[1];
        var uvaQ1 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q1");
        Assert.AreEqual(0, q1.GetProperty("offenImGemeldeten").GetInt32(), "Nothing is refused because its quarter is reported.");
        var texte = q1.GetProperty("erklaerungen").EnumerateArray().ToDictionary(entry => entry.GetProperty("quelle").GetString()!, entry => entry.GetProperty("text").GetString()!);
        StringAssert.Contains(texte["Tabelle1!8"], "schon gemeldeten Quartal");
        Assert.IsFalse(texte.ContainsKey("Tabelle1!23"), "The repair counts in its own quarter, as the workbook has it.");
        var vorsteuer = Wert(q1, "Vorsteuer");
        Assert.AreEqual((ReparaturBetrag.Ust, true), (vorsteuer.GetProperty("buchungen").GetDecimal(), vorsteuer.GetProperty("stimmt").GetBoolean()));
        Assert.IsTrue(uvaQ1.GetProperty("zeitraum").GetProperty("abweichung").GetBoolean(), "The UVA page shows the difference to the report.");
        Assert.AreEqual(ReparaturBetrag.Ust, uvaQ1.GetProperty("vergleich").GetProperty("kennzahlen").EnumerateArray().Single(kennzahl => kennzahl.GetProperty("nummer").GetString() == "060").GetProperty("differenz").GetDecimal());

        // Q2 has no Vorsteuer of Q1.
        Assert.AreEqual(0m, Wert(q2, "Vorsteuer").GetProperty("buchungen").GetDecimal());
    }

    [TestMethod]
    public async Task QuartersInSeparateFiles_EachComparesWithItsNewestWorkbook()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, Gutschrift(7))))).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(2, Gutschrift(7, 310.05m, new DateOnly(2026, 4, 28)))))).StatusCode);
        await ConfirmAsync(books, _ => true);

        var vergleich = await VergleichAsync(books);
        Assert.IsTrue(vergleich.GetProperty("quartale")[0].GetProperty("stimmt").GetBoolean(), "Q1 keeps the totals of its own file.");
        Assert.IsTrue(vergleich.GetProperty("quartale")[1].GetProperty("stimmt").GetBoolean());

        // A newer Q1 workbook with another total: Q1 measures against it, Q2 does not change.
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, [Gutschrift(7)], einnahmen: 125.40m)))).StatusCode);
        vergleich = await VergleichAsync(books);
        Assert.AreEqual(125.40m, Wert(vergleich.GetProperty("quartale")[0], "EinnahmenNetto").GetProperty("mappe").GetDecimal());
        Assert.IsTrue(vergleich.GetProperty("quartale")[1].GetProperty("stimmt").GetBoolean());
    }

    [TestMethod]
    public async Task ConfirmedWithPrivatanteil_TheLowerVorsteuerIsExplained()
    {
        using var books = await NewBooksAsync();
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(books, Datei(Einfach(1, Gutschrift(7), Reparatur(23))))).StatusCode);
        await ConfirmAsync(books, _ => true, privatanteil: 50m);

        var q1 = (await VergleichAsync(books)).GetProperty("quartale")[0];
        Assert.AreEqual(ReparaturBetrag.Ust / 2, Wert(q1, "Vorsteuer").GetProperty("uva").GetDecimal());
        var privat = q1.GetProperty("erklaerungen").EnumerateArray().Single(entry => entry.GetProperty("text").GetString()!.StartsWith("Privatanteil 50 %", StringComparison.Ordinal));
        Assert.AreEqual(ReparaturBetrag.Ust / 2, privat.GetProperty("umsatzsteuer").GetDecimal());
    }

    [TestMethod]
    public async Task SameFileHandedInTwiceAtOnce_OneWinsTheOtherIsRefused()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Einfach(1, Gutschrift(7), Reparatur(23), Kabel(24)));

        var antworten = await Task.WhenAll(EinreichenAsync(books, datei), EinreichenAsync(books, datei));

        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, antworten.Select(antwort => antwort.StatusCode).ToArray());
        Assert.AreEqual(3, await CountAsync<UebernahmeZeile>(books));
        Assert.HasCount(3, await ListVorschlaegeAsync(books));
        Array.ForEach(antworten, antwort => antwort.Dispose());
    }

    [TestMethod]
    public async Task FileSize_UpToFiveMegabytesIsRead_AboveIsRefusedWithAGermanSentence()
    {
        using var books = await NewBooksAsync();

        var gross = await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(Einfach(1, [Gutschrift(7)], fuellung: 3 * 1024 * 1024)) }));
        Assert.AreEqual(1, gross.GetProperty("neu").GetInt32());

        using var zuGross = await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei = Datei(Einfach(1, [Gutschrift(7)], fuellung: 6 * 1024 * 1024)) });
        Assert.AreEqual(HttpStatusCode.RequestEntityTooLarge, zuGross.StatusCode);
        StringAssert.Contains((await zuGross.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "größer als 5 MB");
    }

    [TestMethod]
    public async Task ValuesInTheWrongForm_AreRefusedWithThePlaceInTheFile()
    {
        using var books = await NewBooksAsync();
        var gut = JsonSerializer.Serialize(new { datei = Datei(Einfach(1, Gutschrift(7))) });

        foreach (var (falsch, stelle) in new[]
        {
            (gut.Replace("\"zahlungsdatum\":\"2026-01-28\"", "\"zahlungsdatum\":\"28.01.2026\"", StringComparison.Ordinal), "zahlungsdatum"),
            (gut.Replace("\"netto\":120.40", "\"netto\":\"120,40\"", StringComparison.Ordinal), "netto"),
        })
        {
            Assert.AreNotEqual(gut, falsch, "The test must change the file.");
            using var response = await books.Client.PostAsync($"{books.Uebernahme}/pruefen", new StringContent(falsch, Encoding.UTF8, "application/json"));
            var (status, _, errors) = await ProblemAsync(response);
            Assert.AreEqual(HttpStatusCode.BadRequest, status);
            StringAssert.Contains(errors["datei"][0], stelle);
            StringAssert.Contains(errors["datei"][0], "mit dem Werkzeug neu schreiben");
        }
    }

    [TestMethod]
    public async Task MonthlyUvaAndNoSteuerprofil_CompareTheBooksWithoutAQuarterlyUva()
    {
        using var monatlich = await NewBooksAsync(uvaZeitraum: "Monat");
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(monatlich, Datei(Einfach(1, Gutschrift(7), Reparatur(23))))).StatusCode);
        await ConfirmAsync(monatlich, _ => true);
        var q1 = (await VergleichAsync(monatlich)).GetProperty("quartale")[0];
        Assert.AreEqual(JsonValueKind.Null, q1.GetProperty("uvaStatus").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, Wert(q1, "EinnahmenNetto").GetProperty("uva").ValueKind);
        Assert.IsTrue(q1.GetProperty("stimmt").GetBoolean(), q1.ToString());

        using var ohneProfil = await NewBooksAsync(uvaZeitraum: null);
        Assert.AreEqual(HttpStatusCode.OK, (await EinreichenAsync(ohneProfil, Datei(Einfach(1, Gutschrift(7))))).StatusCode);
        var ohne = (await VergleichAsync(ohneProfil)).GetProperty("quartale")[0];
        Assert.AreEqual(1, ohne.GetProperty("offen").GetInt32());
        Assert.AreEqual(JsonValueKind.Null, Wert(ohne, "Vorsteuer").GetProperty("uva").ValueKind);
    }

    [TestMethod]
    public async Task NameWithoutExactMatch_OffersSimilarPartnersToChooseFrom()
    {
        using var books = await NewBooksAsync();
        var datei = Datei(Einfach(1, Reparatur(23, partner: "Elektro Probe e.U."), Kabel(24, partner: "Kabelwerk Muster")));

        var partner = (await OkAsync(await books.Client.PostAsJsonAsync($"{books.Uebernahme}/pruefen", new { datei }))).GetProperty("partner").EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("name").GetString()!);

        Assert.AreEqual(JsonValueKind.Null, partner["Elektro Probe e.U."].GetProperty("geschaeftspartnerId").ValueKind);
        Assert.AreEqual(books.Elektro, partner["Elektro Probe e.U."].GetProperty("aehnliche")[0].GetProperty("id").GetGuid());
        Assert.AreEqual(0, partner["Kabelwerk Muster"].GetProperty("aehnliche").GetArrayLength());
    }

    // --- Simple invented quarters for these cases ---

    private sealed record Posten(object Zeile, decimal Netto, decimal Ust, bool Einnahme);

    private static class ReparaturBetrag
    {
        public const decimal Netto = 100.00m;
        public const decimal Ust = 20.00m;
    }

    private static class KabelBetrag
    {
        public const decimal Netto = 30.00m;
    }

    private static Posten Gutschrift(int zeile, decimal netto = 120.40m, DateOnly? datum = null) =>
        new(Zeile($"2026-Q{QuartalVon(datum)}/Tabelle1/{zeile}", zeile, "Einnahmen", "Einnahme", Strom, datum ?? new DateOnly(2026, 1, 28), "Stromerzeugung Dez 25", netto, 0m, "RC", Wiese, new DateOnly(2025, 12, 31)), netto, 0m, true);

    private static Posten Reparatur(int zeile, string partner = Elektro) =>
        new(Zeile($"2026-Q1/Tabelle1/{zeile}", zeile, "Ausgaben", "Ausgabe", partner, new DateOnly(2026, 2, 9), "Reparatur", ReparaturBetrag.Netto, ReparaturBetrag.Ust, "VSt20"), ReparaturBetrag.Netto, ReparaturBetrag.Ust, false);

    private static Posten Kabel(int zeile, string text = "Kabel", decimal netto = KabelBetrag.Netto, string partner = Baumarkt) =>
        new(Zeile($"2026-Q1/Tabelle1/{zeile}", zeile, "Ausgaben", "Ausgabe", partner, new DateOnly(2026, 3, 11), text, netto, netto / 10, "VSt10"), netto, netto / 10, false);

    private static int QuartalVon(DateOnly? datum) => datum is { } tag ? ((tag.Month - 1) / 3) + 1 : 1;

    private static object Einfach(int quartal, params Posten[] posten) => Einfach(quartal, posten, null);

    /// <param name="einnahmen">A total of the income the workbook states other than the sum of its rows.</param>
    /// <param name="fuellung">Characters of filler in a row not mapped, to make the file large.</param>
    private static object Einfach(int quartal, Posten[] posten, decimal? einnahmen = null, int fuellung = 0) =>
        Quartal(
            quartal,
            [.. posten.Select(entry => entry.Zeile)],
            einnahmen ?? posten.Where(entry => entry.Einnahme).Sum(entry => entry.Netto),
            posten.Where(entry => !entry.Einnahme).Sum(entry => entry.Netto),
            posten.Where(entry => !entry.Einnahme).Sum(entry => entry.Ust),
            fuellung == 0 ? null : [new { quelle = new { blatt = "Tabelle1", zeile = 40 }, grund = "UnbekannteZeile", text = "Füllung", zellen = new Dictionary<string, string> { ["A40"] = new string('x', fuellung) } }]);

    /// <summary>Confirms the open Vorschläge whose Belegnummer the filter takes, optionally with a Privatanteil on the expenses.</summary>
    private static async Task ConfirmAsync(Books books, Func<string, bool> filter, decimal? privatanteil = null)
    {
        var offen = (await ListVorschlaegeAsync(books)).Where(entry => filter(entry.GetProperty("buchung").GetProperty("belegnummer").GetString()!)).ToList();
        var vorschlaege = offen.Select(entry =>
        {
            var buchung = entry.GetProperty("buchung");
            var id = buchung.GetProperty("id").GetGuid();
            var version = buchung.GetProperty("version").GetInt32();
            if (privatanteil is null || buchung.GetProperty("art").GetString() != "Ausgabe")
            {
                return (object)new { id, version };
            }

            return new
            {
                id,
                version,
                buchung = new
                {
                    art = "Ausgabe",
                    geschaeftspartnerId = buchung.GetProperty("geschaeftspartnerId").GetGuid(),
                    belegnummer = buchung.GetProperty("belegnummer").GetString(),
                    belegdatum = buchung.GetProperty("belegdatum").GetString(),
                    zahlungsdatum = buchung.GetProperty("zahlungsdatum").GetString(),
                    zahlungsweg = "Bank",
                    positionen = buchung.GetProperty("positionen").EnumerateArray().Select(position => new
                    {
                        bezeichnung = position.GetProperty("bezeichnung").GetString(),
                        kategorieId = position.GetProperty("kategorieId").GetGuid(),
                        steuerschluessel = position.GetProperty("steuerschluessel").GetString(),
                        netto = position.GetProperty("netto").GetDecimal(),
                        umsatzsteuer = position.GetProperty("umsatzsteuer").GetDecimal(),
                        brutto = position.GetProperty("brutto").GetDecimal(),
                        privatanteilProzent = privatanteil,
                    }).ToArray(),
                    version,
                },
            };
        }).ToArray();
        using var confirm = await books.Client.PostAsJsonAsync($"{books.Path}/vorschlaege/confirm", new { vorschlaege });
        Assert.AreEqual(HttpStatusCode.OK, confirm.StatusCode, await confirm.Content.ReadAsStringAsync());
    }
}
