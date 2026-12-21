using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The findings of the review of stage 2 through the API: payments into reported periods as Nachtrag, Sollbesteuerung,
/// „KU“ only for a Kleinunternehmer, carrying the payment over to a correction, the status of the day of the service, the
/// Kleinunternehmer limit at issuing, gaps in taken-over numbers and withdrawing them, adopting a booked Einnahme, cancelled
/// credit notes, the text in the books, a change of the pattern, and every route against every forbidden access. A fixed
/// clock (15 December 2026); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class RechnungenDurchsichtTests
{
    internal static readonly DateTimeOffset Heute = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new EigenverbrauchTests.FixedTime(Heute));
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    // --- 1. A payment into a reported period ----------------------------------------------------------------------------

    [TestMethod]
    public async Task Zahlung_InAReportedPeriod_CountsThere_AndCanBeTakenBack_UntilTheYearIsClosed()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Regel());
        var rechnung = await books.IssueAsync(await books.DraftAsync(380m, leistungBis: "2026-09-15"), "2026-09-20");
        await books.PostOkAsync($"{books.Path}/uva/2026-Q3/meldung", new { gemeldetAm = "2026-10-05" });

        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung", new { bezahltAm = "2026-09-28", version = Version(rechnung) });
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{bezahlt.GetProperty("buchungId").GetGuid()}");
        var q3 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3");

        Assert.AreEqual("Bezahlt", bezahlt.GetProperty("status").GetString());
        StringAssert.Contains(bezahlt.GetProperty("nachtragIn").GetString(), "3. Quartal 2026");
        Assert.AreEqual(("Geprueft", "2026-09-28"), (buchung.GetProperty("status").GetString(), buchung.GetProperty("zahlungsdatum").GetString()));
        Assert.AreEqual(380m, Kennzahl(q3, "000"), "The money came in the third quarter: it counts there.");
        Assert.IsTrue(q3.GetProperty("abweichungen").GetArrayLength() > 0, "The difference to the report waits for the Berichtigung.");
        Assert.IsTrue(bezahlt.GetProperty("zahlungZuruecknehmbar").GetBoolean());
        Assert.AreEqual("Moeglich", bezahlt.GetProperty("zahlungRuecknahme").GetString());

        // It may be taken back …
        using var zurueck = await books.Client.DeleteAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung?version={Version(bezahlt)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        var offen = await zurueck.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(0m, Kennzahl(await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3"), "000"));

        // … also once a Berichtigung reported it; only the closed year keeps it.
        var wieder = await books.PutOkAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung", new { bezahltAm = "2026-09-28", version = Version(offen) });
        await books.PostOkAsync($"{books.Path}/uva/2026-Q3/berichtigung", new { gemeldetAm = "2026-12-14" });
        var nachBerichtigung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(rechnung)}");
        await JahresabschlussSamples.SchliessenAsync(s_factory.ConnectionString, books.MandantId, 2026);
        var abgeschlossen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(rechnung)}");
        using var gesperrt = await books.Client.DeleteAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung?version={Version(abgeschlossen)}");
        Assert.AreEqual(Version(wieder), Version(nachBerichtigung));
        Assert.AreEqual((true, "Moeglich"), (nachBerichtigung.GetProperty("zahlungZuruecknehmbar").GetBoolean(), nachBerichtigung.GetProperty("zahlungRuecknahme").GetString()));
        Assert.AreEqual(JsonValueKind.Null, offen.GetProperty("zahlungRuecknahme").ValueKind, "Unpaid: nothing to take back.");
        Assert.AreEqual(JsonValueKind.Null, nachBerichtigung.GetProperty("nachtragIn").ValueKind);
        Assert.AreEqual((false, "Festgeschrieben"), (abgeschlossen.GetProperty("zahlungZuruecknehmbar").GetBoolean(), abgeschlossen.GetProperty("zahlungRuecknahme").GetString()));
        Assert.AreEqual(HttpStatusCode.Conflict, gesperrt.StatusCode);
    }

    // --- 4. Sollbesteuerung -----------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Sollbesteuerung_IssuingIntoAReportedQuarter_IsANachtrag_AndTheLaterPaymentIsRecorded()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Regel(soll: true));
        await books.PostOkAsync($"{books.Path}/uva/2026-Q3/meldung", new { gemeldetAm = "2026-10-01" });

        // A: service and invoice in the reported quarter (the invoice back-dated to the end of September): a Nachtrag of it.
        var rechnung = await books.IssueAsync(await books.DraftAsync(380m, leistungBis: "2026-09-28"), "2026-09-30");
        StringAssert.Contains(rechnung.GetProperty("nachtragIn").GetString(), "3. Quartal 2026");

        // An invoice written only in the next month moves the tax by a month (§ 19 Abs. 2 Z 1 lit. a UStG): the open quarter.
        var spaeter = await books.IssueAsync(await books.DraftAsync(100m, leistungBis: "2026-09-28"), "2026-10-05");
        Assert.AreEqual(JsonValueKind.Null, spaeter.GetProperty("nachtragIn").ValueKind);
        await books.PostOkAsync($"{books.Path}/uva/2026-Q3/berichtigung", new { gemeldetAm = "2026-10-10" });
        var gemeldet = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{rechnung.GetProperty("buchungId").GetGuid()}");
        Assert.AreEqual("Gemeldet", gemeldet.GetProperty("status").GetString());

        // B: reported while unpaid; the payment feeds no reported figure under Soll and is recorded.
        var aktuell = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(rechnung)}");
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung", new { bezahltAm = "2026-11-02", version = Version(aktuell) });
        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        var nachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{rechnung.GetProperty("buchungId").GetGuid()}");

        Assert.AreEqual("Bezahlt", bezahlt.GetProperty("status").GetString());
        Assert.AreEqual(("Gemeldet", "2026-11-02"), (nachher.GetProperty("status").GetString(), nachher.GetProperty("zahlungsdatum").GetString()));
        Assert.AreEqual(380m, ea.GetProperty("summeEinnahmen").GetDecimal(), "Counted by its payment; the other invoice is unpaid.");
        Assert.IsTrue(bezahlt.GetProperty("zahlungZuruecknehmbar").GetBoolean());
        Assert.AreEqual(380m, Kennzahl(await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3"), "000"), "The quarter is as reported.");
    }

    // --- 2. „KU“ only for a Kleinunternehmer -----------------------------------------------------------------------------

    [TestMethod]
    public async Task Ku_UnderRegelbesteuerung_IsRefused_AndThePickersKnowIt()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Regel());

        using var response = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer = "V-1",
            belegdatum = "2026-12-01",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 100m, umsatzsteuer = 0m, brutto = 100m } },
        });
        var regelwerke = await books.Client.GetFromJsonAsync<JsonElement[]>("/api/regelwerke");
        var ku = regelwerke!.Single(entry => entry.GetProperty("jahr").GetInt32() == 2026).GetProperty("steuerschluessel").EnumerateArray().Single(key => key.GetProperty("code").GetString() == "KU");

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "positionen.0.steuerschluessel");
        Assert.AreEqual("Kleinunternehmer", ku.GetProperty("nurFuerUmsatzsteuer").GetString());
    }

    // --- 3. Carrying the payment over to a correction ------------------------------------------------------------------

    [TestMethod]
    public async Task Korrektur_OfAPaidInvoice_TakesItsPayment_AndTheMoneyCountsOnceOnItsDay()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Regel());
        var original = await books.IssueAsync(await books.DraftAsync(380m, leistungBis: "2026-09-05"), "2026-09-10");
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(original)}/zahlung", new { bezahltAm = "2026-09-20", version = Version(original) });

        var storno = await books.PostOkAsync($"{books.Rechnungen}/{Id(original)}/storno", new { korrektur = true, version = Version(bezahlt) });
        var korrektur = storno.GetProperty("korrektur");
        Assert.IsTrue(storno.GetProperty("rueckzahlungOffen").GetBoolean());
        Assert.IsTrue(korrektur.GetProperty("zahlungUebertragbar").GetBoolean());

        // Another amount is another Entgelt: then the money really flows; not carried over.
        await books.PutOkAsync($"{books.Rechnungen}/{Id(korrektur)}", new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-09-05", positionen = new[] { new { bezeichnung = "Beratungspauschale", einzelpreis = 390m } }, version = Version(korrektur) });
        var geaendert = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(korrektur)}");
        using var anders = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{Id(korrektur)}/ausstellen", new { zahlungUebertragen = true, version = Version(geaendert) });
        Assert.AreEqual(HttpStatusCode.BadRequest, anders.StatusCode);
        StringAssert.Contains(await anders.Content.ReadAsStringAsync(), "zahlungUebertragen");

        await books.PutOkAsync($"{books.Rechnungen}/{Id(korrektur)}", new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-09-05", positionen = new[] { new { bezeichnung = "Beratungspauschale korrigiert", einzelpreis = 380m } }, version = Version(geaendert) });
        var gleich = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(korrektur)}");
        var neu = await books.PostOkAsync($"{books.Rechnungen}/{Id(korrektur)}/ausstellen", new { zahlungUebertragen = true, version = Version(gleich) });
        var stornorechnung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{storno.GetProperty("stornorechnung").GetProperty("id").GetGuid()}");

        Assert.AreEqual(("Bezahlt", "2026-12-15"), (neu.GetProperty("status").GetString(), neu.GetProperty("bezahltAm").GetString()));
        Assert.AreEqual(("Bezahlt", "2026-12-15"), (stornorechnung.GetProperty("status").GetString(), stornorechnung.GetProperty("bezahltAm").GetString()));
        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        Assert.AreEqual(380m, ea.GetProperty("summeEinnahmen").GetDecimal(), "One income: the original's payment; Storno and correction cancel out.");
        Assert.AreEqual(0, ea.GetProperty("nichtBezahlt").GetArrayLength());
        Assert.AreEqual((380m, 76m), (Kennzahl(await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3"), "000"), Steuer(await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q3"), "022")));
        var q4 = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/uva/2026-Q4");
        Assert.AreEqual((0m, 0m), (Kennzahl(q4, "000"), Steuer(q4, "022")), "In the quarter of the correction −380 and +380.");
    }

    // --- 5. The status of the day of the service ----------------------------------------------------------------------

    [TestMethod]
    public async Task Status_IsThatOfTheDayOfTheService_NotOfTheInvoiceDate()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.KuBisNovember());

        var november = await books.IssueAsync(await books.DraftAsync(300m, leistungBis: "2026-11-30"), "2026-12-10");
        var dezember = await books.IssueAsync(await books.DraftAsync(300m, leistungBis: "2026-12-05"), "2026-12-10");

        Assert.AreEqual(("Kleinunternehmer", 300m), (november.GetProperty("umsatzsteuer").GetString(), november.GetProperty("summeBrutto").GetDecimal()));
        Assert.AreEqual("KU", november.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString());
        Assert.AreEqual(("Regelbesteuerung", 360m), (dezember.GetProperty("umsatzsteuer").GetString(), dezember.GetProperty("summeBrutto").GetDecimal()));
    }

    // --- 6. The Kleinunternehmer limit at issuing ----------------------------------------------------------------------

    [TestMethod]
    public async Task Kleinunternehmergrenze_PassingTheTolerance_NeedsAConfirmation()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        await books.PostOkAsync($"{books.Rechnungen}/uebernahme", new { nummer = "2026-001", rechnungsdatum = "2026-06-30", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provisionen erstes Halbjahr", einzelpreis = 59_000m } } });

        var hinweis = await books.DraftAsync(1_000m);
        var zuviel = await books.DraftAsync(1_600m);
        Assert.AreEqual(("KleinunternehmerGrenzeUeberschritten", false), Befund(hinweis));
        Assert.AreEqual(("KleinunternehmerToleranzUeberschritten", true), Befund(zuviel));

        using var abgelehnt = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{Id(zuviel)}/ausstellen", new { version = Version(zuviel) });
        Assert.AreEqual(HttpStatusCode.BadRequest, abgelehnt.StatusCode);
        StringAssert.Contains(await abgelehnt.Content.ReadAsStringAsync(), "Regelbesteuerung");
        var bestaetigt = await books.PostOkAsync($"{books.Rechnungen}/{Id(zuviel)}/ausstellen", new { grenzeBestaetigt = true, version = Version(zuviel) });
        Assert.AreEqual("Ausgestellt", bestaetigt.GetProperty("status").GetString());
    }

    // --- 7. Gaps in taken-over numbers and withdrawing ---------------------------------------------------------------

    [TestMethod]
    public async Task Uebernahme_AGap_IsAskedFor_AndAMistakeCanBeWithdrawn()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var pdf = await books.UploadPdfAsync("vertippt");
        var eingabe = new { nummer = "2026-071", rechnungsdatum = "2026-12-01", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provision", einzelpreis = 200m } }, belegId = pdf, nummerBestaetigt = false };

        using var gefragt = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/uebernahme", eingabe);
        var problem = await gefragt.Content.ReadFromJsonAsync<JsonElement>();
        Assert.AreEqual(HttpStatusCode.BadRequest, gefragt.StatusCode);
        Assert.AreEqual("2026-001", problem.GetProperty("erwarteteNummer").GetString());

        var uebernommen = await books.PostOkAsync($"{books.Rechnungen}/uebernahme", eingabe with { nummerBestaetigt = true });
        Assert.AreEqual("2026-072", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2026")).GetProperty("nummer").GetString());

        using var zurueck = await books.Client.DeleteAsync($"{books.Rechnungen}/{Id(uebernommen)}/uebernahme?version={Version(uebernommen)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        using var buchung = await books.Client.GetAsync($"{books.Path}/buchungen/{uebernommen.GetProperty("buchungId").GetGuid()}");
        var beleg = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{pdf}");
        Assert.AreEqual(HttpStatusCode.NotFound, buchung.StatusCode, "Its own Buchung went with it.");
        Assert.AreEqual("Offen", beleg.GetProperty("zustand").GetString(), "Its PDF waits in the Belegprüfung again.");
        Assert.AreEqual("2026-001", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2026")).GetProperty("nummer").GetString());

        // Once an invoice was issued after it, it stays.
        var richtig = await books.PostOkAsync($"{books.Rechnungen}/uebernahme", eingabe with { nummer = "2026-001" });
        await books.IssueAsync(await books.DraftAsync(50m));
        using var zuSpaet = await books.Client.DeleteAsync($"{books.Rechnungen}/{Id(richtig)}/uebernahme?version={Version(richtig)}");
        Assert.AreEqual(HttpStatusCode.Conflict, zuSpaet.StatusCode);
    }

    // --- 8. Adopting a booked Einnahme ----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Uebernahme_DoesNotBookTwice_WhenTheEinnahmeIsBookedAlready()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var gebucht = await books.PostOkAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer = "Mappe Q4/7",
            belegdatum = "2026-10-15",
            leistungsdatum = "2026-10-15",
            zahlungsdatum = "2026-10-30",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 450m, umsatzsteuer = 0m, brutto = 450m } },
        });
        var basis = new { nummer = "2026-001", rechnungsdatum = "2026-10-15", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provision Oktober", einzelpreis = 450m } }, buchungId = gebucht.GetProperty("id").GetGuid() };

        using var falscherBetrag = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/uebernahme", basis with { positionen = new[] { new { bezeichnung = "Provision Oktober", einzelpreis = 451m } } });
        var uebernommen = await books.PostOkAsync($"{books.Rechnungen}/uebernahme", basis);
        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        using var aendern = await books.Client.DeleteAsync($"{books.Path}/buchungen/{gebucht.GetProperty("id").GetGuid()}?version={Version(gebucht)}");

        Assert.AreEqual(HttpStatusCode.BadRequest, falscherBetrag.StatusCode);
        Assert.AreEqual((gebucht.GetProperty("id").GetGuid(), "Bezahlt", "2026-10-30"), (uebernommen.GetProperty("buchungId").GetGuid(), uebernommen.GetProperty("status").GetString(), uebernommen.GetProperty("bezahltAm").GetString()));
        Assert.AreEqual(450m, ea.GetProperty("summeEinnahmen").GetDecimal(), "Counted once.");
        Assert.AreEqual(HttpStatusCode.Conflict, aendern.StatusCode, "Now the invoice's Buchung.");

        using var zurueck = await books.Client.DeleteAsync($"{books.Rechnungen}/{Id(uebernommen)}/uebernahme?version={Version(uebernommen)}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual("Mappe Q4/7", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{gebucht.GetProperty("id").GetGuid()}")).GetProperty("belegnummer").GetString(), "An adopted Buchung stays.");
    }

    // --- 9. A cancelled credit note (a Storno pair from the earlier rule, docs/AENDERN-STATT-STORNO.md) ---------------------

    [TestMethod]
    public async Task Gutschrift_Cancelled_SettlesTheCaseNoLonger()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var fall = await books.FallAsync(10_000m, 2m);
        var gutschrift = await books.PostOkAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer = "GS-1",
            belegdatum = "2026-12-01",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 200m, umsatzsteuer = 0m, brutto = 200m } },
        });
        await books.PutOkAsync($"{books.Faelle}/gutschrift", new { buchungId = gutschrift.GetProperty("id").GetGuid(), fallIds = new[] { Id(fall) } });
        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, gutschrift.GetProperty("id").GetGuid(), new DateOnly(2026, 12, 15));

        var jetzt = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{Id(fall)}");
        Assert.AreEqual(("AuftragErteilt", true), (jetzt.GetProperty("status").GetString(), jetzt.GetProperty("gutschrift").GetProperty("storniert").GetBoolean()));

        var rechnung = await books.IssueAsync(await books.DraftAsync(fall: Id(fall)));
        Assert.AreEqual("Abgerechnet", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{Id(fall)}")).GetProperty("status").GetString());
        Assert.AreEqual("Ausgestellt", rechnung.GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Gutschrift_Cancelled_IsOfferedNoMore_AndItsCaseWaitsOnTheStartPage()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var fall = await books.FallAsync(10_000m, 2m);
        var gutschrift = await books.PostOkAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Kunde,
            belegnummer = "GS-2",
            belegdatum = "2026-12-01",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 200m, umsatzsteuer = 0m, brutto = 200m } },
        });
        var gutschriftId = gutschrift.GetProperty("id").GetGuid();
        await books.PutOkAsync($"{books.Faelle}/gutschrift", new { buchungId = gutschriftId, fallIds = new[] { Id(fall) } });
        var vorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");

        await Bestandsdaten.StornoAsync(s_factory, books.MandantId, gutschriftId, new DateOnly(2026, 12, 15));
        var angeboten = (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/gutschriften?auftraggeberId={books.Kunde}")).GetProperty("kandidaten").EnumerateArray().ToArray();
        var nachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/offene-punkte?jahr=2026");

        Assert.AreEqual(0, vorher.GetProperty("abrechnen").GetProperty("anzahl").GetInt32());
        Assert.IsFalse(angeboten!.Any(kandidat => kandidat.GetProperty("buchungId").GetGuid() == gutschriftId), "Neither the cancelled one nor its Storno.");
        Assert.AreEqual((1, 200m), (nachher.GetProperty("abrechnen").GetProperty("anzahl").GetInt32(), nachher.GetProperty("abrechnen").GetProperty("provision").GetDecimal()));
    }

    // --- The preview and the dated draft apply the same rules -------------------------------------------------------------

    [TestMethod]
    public async Task Vorschau_AndTheDatedDraft_ApplyTheStatusOfTheService_TheLimit_AndKu()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.KuBisNovember());
        await books.PostOkAsync($"{books.Rechnungen}/uebernahme", new { nummer = "2026-001", rechnungsdatum = "2026-06-30", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provisionen erstes Halbjahr", einzelpreis = 59_000m } } });
        object Eingabe(string leistungBis, decimal betrag, string? schluessel = null) => new { geschaeftspartnerId = books.Kunde, leistungBis, positionen = new[] { new { bezeichnung = "Beratungspauschale", einzelpreis = betrag, steuerschluessel = schluessel } } };

        var november = await books.PostOkAsync($"{books.Rechnungen}/vorschau?datum=2026-12-10", Eingabe("2026-11-30", 1_600m));
        var dezember = await books.PostOkAsync($"{books.Rechnungen}/vorschau?datum=2026-12-10", Eingabe("2026-12-05", 1_600m));
        var kuImDezember = await books.PostOkAsync($"{books.Rechnungen}/vorschau", Eingabe("2026-12-05", 100m, "KU"));
        var entwurf = await books.DraftAsync(1_600m, leistungBis: "2026-11-30");
        var datiert = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(entwurf)}?datum=2026-12-10");

        Assert.AreEqual(("Kleinunternehmer", "KU"), (november.GetProperty("umsatzsteuer").GetString(), november.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString()));
        Assert.AreEqual(("KleinunternehmerToleranzUeberschritten", true), Befund(november));
        Assert.AreEqual(("KleinunternehmerToleranzUeberschritten", true), Befund(datiert));
        Assert.AreEqual(("Regelbesteuerung", 1_920m), (dezember.GetProperty("umsatzsteuer").GetString(), dezember.GetProperty("summeBrutto").GetDecimal()));
        Assert.IsFalse(dezember.GetProperty("pflichtangaben").EnumerateArray().Any(befund => befund.GetProperty("code").GetString()!.StartsWith("Kleinunternehmer", StringComparison.Ordinal)), "The limit speaks to a Kleinunternehmer only.");
        Assert.IsTrue(kuImDezember.GetProperty("pflichtangaben").EnumerateArray().Any(befund => befund.GetProperty("blockiert").GetBoolean() && befund.GetProperty("field").GetString() == "positionen.0.steuerschluessel"), kuImDezember.ToString());
    }

    // --- 11 and 13. Text in the books, early payment, the pattern changing -----------------------------------------------

    [TestMethod]
    public async Task Provisionszeile_InTheBooks_NamesProjectAndOrder_NeverTheEndCustomer()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var fall = await books.FallAsync(20_000m, 3m);
        var rechnung = await books.IssueAsync(await books.DraftAsync(fall: Id(fall)));

        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{rechnung.GetProperty("buchungId").GetGuid()}");
        var text = buchung.GetProperty("positionen")[0].GetProperty("bezeichnung").GetString()!;

        Assert.AreEqual("Vermittlungsprovision PV-Dach Musterhof, Auftrag AB-118", text);
        StringAssert.Contains(rechnung.GetProperty("positionen")[0].GetProperty("bezeichnung").GetString(), "Erika Muster", "The invoice line names the end customer.");
        var bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(rechnung)}/zahlung", new { bezahltAm = "2026-12-01", version = Version(rechnung) });
        Assert.AreEqual("2026-12-01", bezahlt.GetProperty("bezahltAm").GetString(), "Paid on the order, before the invoice.");
    }

    [TestMethod]
    public async Task Nummernmuster_ChangedInTheYear_TheRunningNumberContinues()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var erste = await books.IssueAsync(await books.DraftAsync(100m));
        await books.PutOkAsync($"{books.Path}/stammdaten/rechnungen", new { nummernmuster = "RE {Jahr}/{Nummer}", mindeststellen = 4 });
        var zweite = await books.IssueAsync(await books.DraftAsync(100m));

        Assert.AreEqual(("2026-001", "RE 2026/0002"), (erste.GetProperty("nummer").GetString(), zweite.GetProperty("nummer").GetString()));
    }

    // --- Forbidden access on every route ---------------------------------------------------------------------------------

    [TestMethod]
    public async Task EveryRoute_RefusesNoSession_PasswordOnly_AnUnassignedAdmin_AndAForeignMandant()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var fall = Id(await books.FallAsync(10_000m, 2m));
        var rechnung = await books.IssueAsync(await books.DraftAsync(fall: fall));
        var id = Id(rechnung);
        var r = books.Rechnungen;
        var f = books.Faelle;
        (HttpMethod Method, string Path)[] routen =
        [
            (HttpMethod.Get, $"{r}?jahr=2026"), (HttpMethod.Get, $"{r}/{id}"), (HttpMethod.Post, r), (HttpMethod.Put, $"{r}/{id}"),
            (HttpMethod.Delete, $"{r}/{id}?version=1"), (HttpMethod.Post, $"{r}/{id}/ausstellen"), (HttpMethod.Put, $"{r}/{id}/zahlung"),
            (HttpMethod.Delete, $"{r}/{id}/zahlung?version=1"), (HttpMethod.Post, $"{r}/{id}/storno"), (HttpMethod.Get, $"{r}/{id}/pdf"),
            (HttpMethod.Post, $"{r}/uebernahme"), (HttpMethod.Delete, $"{r}/{id}/uebernahme?version=1"), (HttpMethod.Get, $"{r}/offen"),
            (HttpMethod.Get, $"{r}/naechste-nummer?jahr=2026"), (HttpMethod.Post, $"{r}/zahlungserinnerung"), (HttpMethod.Get, $"{r}/kleinunternehmer?jahr=2026"),
            (HttpMethod.Get, f), (HttpMethod.Get, $"{f}/{fall}"), (HttpMethod.Post, f), (HttpMethod.Put, $"{f}/{fall}"),
            (HttpMethod.Delete, $"{f}/{fall}?version=1"), (HttpMethod.Post, $"{f}/provision"), (HttpMethod.Put, $"{f}/gutschrift"),
            (HttpMethod.Delete, $"{f}/{fall}/gutschrift?version=1"), (HttpMethod.Get, $"{books.Path}/stammdaten/rechnungen"), (HttpMethod.Put, $"{books.Path}/stammdaten/rechnungen"),
            (HttpMethod.Post, $"{r}/vorschau"), (HttpMethod.Get, $"{f}/gutschriften?auftraggeberId={books.Kunde}"), (HttpMethod.Get, $"{f}/summen"), (HttpMethod.Get, $"{f}/vorhanden"),
        ];
        Assert.HasCount(30, routen, "Every route of invoices, cases and their settings.");

        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var fremd = await RechnungsBooks.NewAsync(s_factory, Profil.Ku(), "Fremde Vermittlung");
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using (await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword))
        {
        }

        using var anonymous = s_factory.CreateWebClient();
        using (admin)
        {
            foreach (var (method, path) in routen)
            {
                Assert.AreEqual(HttpStatusCode.Unauthorized, await StatusAsync(anonymous, method, path), $"no session: {method} {path}");
                Assert.AreEqual(HttpStatusCode.Forbidden, await StatusAsync(passwordOnly, method, path), $"password only: {method} {path}");
                Assert.AreEqual(HttpStatusCode.NotFound, await StatusAsync(admin, method, path), $"admin without assignment: {method} {path}");
                Assert.AreEqual(HttpStatusCode.NotFound, await StatusAsync(fremd.Client, method, path), $"other Mandant: {method} {path}");
            }
        }

        var unveraendert = await books.Client.GetFromJsonAsync<JsonElement>($"{r}/{id}");
        Assert.AreEqual(("Ausgestellt", Version(rechnung)), (unveraendert.GetProperty("status").GetString(), Version(unveraendert)));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method != HttpMethod.Get && method != HttpMethod.Delete)
        {
            request.Content = JsonContent.Create(new { version = 1 });
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    // --- Helpers ---------------------------------------------------------------------------------------------------------

    internal static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    internal static int Version(JsonElement element) => element.GetProperty("version").GetInt32();

    private static (string?, bool) Befund(JsonElement entwurf)
    {
        var befund = entwurf.GetProperty("pflichtangaben").EnumerateArray().Single(entry => entry.GetProperty("code").GetString()!.StartsWith("Kleinunternehmer", StringComparison.Ordinal));
        return (befund.GetProperty("code").GetString(), befund.GetProperty("blockiert").GetBoolean());
    }

    private static decimal Kennzahl(JsonElement uva, string nummer) =>
        uva.GetProperty("kennzahlen").EnumerateArray().Single(wert => wert.GetProperty("nummer").GetString() == nummer).GetProperty("betrag").GetDecimal();

    private static decimal Steuer(JsonElement uva, string nummer) =>
        uva.GetProperty("kennzahlen").EnumerateArray().Single(wert => wert.GetProperty("nummer").GetString() == nummer).GetProperty("steuer").GetDecimal();
}

/// <summary>A Steuerprofil as the API takes it.</summary>
internal sealed record Profil(string ValidFrom, string Gewinnermittlung, string Umsatzsteuer, bool VerzichtAufKleinunternehmerbefreiung, string UvaZeitraum, string Versteuerungsart)
{
    public static Profil[] Ku() => [new("2026-01-01", "EinnahmenAusgabenRechnung", "Kleinunternehmer", false, "Keiner", "Istbesteuerung")];

    public static Profil[] Regel(bool soll = false) => [new("2026-01-01", "EinnahmenAusgabenRechnung", "Regelbesteuerung", true, "Quartal", soll ? "Sollbesteuerung" : "Istbesteuerung")];

    /// <summary>Kleinunternehmer until the end of November, then Regelbesteuerung (monthly UVA, Istbesteuerung).</summary>
    public static Profil[] KuBisNovember() =>
    [
        new("2026-01-01", "EinnahmenAusgabenRechnung", "Kleinunternehmer", false, "Keiner", "Istbesteuerung"),
        new("2026-12-01", "EinnahmenAusgabenRechnung", "Regelbesteuerung", true, "Monat", "Istbesteuerung"),
    ];
}

/// <summary>The books of one fictitious Mandant with what invoices need, through the API.</summary>
internal sealed record RechnungsBooks(HttpClient Client, string Path, Guid Kunde, Guid Provision) : IDisposable
{
    public string Rechnungen => $"{Path}/rechnungen";

    public string Faelle => $"{Path}/vermittlungsfaelle";

    public Guid MandantId => Guid.Parse(Path["/api/mandanten/".Length..]);

    public void Dispose() => Client.Dispose();

    public static async Task<RechnungsBooks> NewAsync(ApiFactory factory, Profil[] profile, string name = "Probe Vermittlung")
    {
        var (admin, _) = await factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        Guid mandantId;
        using (admin)
        {
            (client, var user) = await factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Einzelunternehmen" });
            mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        var books = new RechnungsBooks(client, path, Guid.Empty, Guid.Empty);
        await books.PutOkAsync($"{path}/stammdaten", new { officialName = "Bernd Beispiel", street = "Musterweg 1", postalCode = "4000", city = "Musterdorf", steuernummer = "00 000/0099", uid = "ATU12345678" });
        foreach (var profil in profile)
        {
            await books.PostOkAsync($"{path}/steuerprofile", profil);
        }

        var konto = await books.PostOkAsync($"{path}/bankkonten", new { label = "Privatkonto", iban = "AT61 1904 3002 3457 3201", isActive = true });
        var provision = await books.PostOkAsync($"{path}/kategorien", new { name = "Provision", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" }, new { jahr = 2027, zeile = "Erloese" } } });
        var kunde = await books.PostOkAsync($"{path}/geschaeftspartner", new { name = "Anlagenbau Muster GmbH", uid = "ATU11223344", street = "Industriestraße 3", postalCode = "4600", city = "Wels", country = "AT", isCustomer = true });
        await books.PutOkAsync($"{path}/stammdaten/rechnungen", new { kategorieId = provision.GetProperty("id").GetGuid(), bankkontoId = konto.GetProperty("id").GetGuid() });
        return books with { Kunde = kunde.GetProperty("id").GetGuid(), Provision = provision.GetProperty("id").GetGuid() };
    }

    public Task<JsonElement> FallAsync(decimal summe, decimal satz) =>
        PostOkAsync(Faelle, new
        {
            bezeichnung = "PV-Dach Musterhof",
            endkunde = "Erika Muster",
            endkundeOrt = "Musterhof",
            auftraggeberId = Kunde,
            auftragsnummer = "AB-118",
            auftragssumme = summe,
            provisionssatzProzent = satz,
            stand = "AuftragErteilt",
        });

    public Task<JsonElement> DraftAsync(decimal betrag = 100m, string leistungBis = "2026-11-30", Guid? fall = null) =>
        PostOkAsync(Rechnungen, new
        {
            geschaeftspartnerId = Kunde,
            leistungBis,
            positionen = fall is { } fallId
                ? new object[] { new { vermittlungsfallId = fallId } }
                : [new { bezeichnung = "Beratungspauschale", einzelpreis = betrag }],
        });

    public Task<JsonElement> IssueAsync(JsonElement entwurf, string? datum = null) =>
        PostOkAsync($"{Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { rechnungsdatum = datum, version = entwurf.GetProperty("version").GetInt32() });

    public async Task<Guid> UploadPdfAsync(string marker)
    {
        using var content = new MultipartFormDataContent();
        using var file = new ByteArrayContent(TestFiles.Pdf(marker));
        content.Add(file, "file", "rechnung.pdf");
        using var response = await Client.PostAsync($"{Path}/belege", content);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("beleg").GetProperty("id").GetGuid();
    }

    public async Task<JsonElement> PostOkAsync(string path, object body)
    {
        using var response = await Client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"{path}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<JsonElement> PutOkAsync(string path, object body)
    {
        using var response = await Client.PutAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, $"{path}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
