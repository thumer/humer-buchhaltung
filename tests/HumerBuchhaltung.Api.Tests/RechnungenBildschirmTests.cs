using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UglyToad.PdfPig;
using static HumerBuchhaltung.Api.Tests.RechnungenDurchsichtTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// What the invoice and case screens read beside the figures: the dates kept with a draft, whether a PDF exists, whether a
/// Stornorechnung waits for a refund, the PDF of an invoice among the Belege, cases outside other drafts, the figures above
/// the case list and a rate that does not wrap. A fixed clock (15 December 2026); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class RechnungenBildschirmTests
{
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

    [TestMethod]
    public async Task Entwurf_KeepsItsDates_ShowsItselfForThem_AndIsIssuedWithThem()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        object Eingabe(string? rechnungsdatum, string? faelligAm, int? version = null) => new
        {
            geschaeftspartnerId = books.Kunde,
            leistungBis = "2026-11-30",
            positionen = new[] { new { bezeichnung = "Beratungspauschale", einzelpreis = 300m } },
            rechnungsdatum,
            faelligAm,
            version,
        };

        using var verkehrt = await books.Client.PostAsJsonAsync(books.Rechnungen, Eingabe("2026-12-10", "2026-12-01"));
        var entwurf = await books.PostOkAsync(books.Rechnungen, Eingabe("2026-12-10", "2026-12-31"));
        var gelesen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(entwurf)}");
        var neuesJahr = await books.PutOkAsync($"{books.Rechnungen}/{Id(entwurf)}", Eingabe("2025-12-30", null, Version(entwurf)));
        var zurueck = await books.PutOkAsync($"{books.Rechnungen}/{Id(entwurf)}", Eingabe("2026-12-10", "2026-12-31", Version(neuesJahr)));
        var ausgestellt = await books.IssueAsync(zurueck);

        Assert.AreEqual(HttpStatusCode.BadRequest, verkehrt.StatusCode);
        StringAssert.Contains(await verkehrt.Content.ReadAsStringAsync(), "faelligAm");
        Assert.AreEqual(("2026-12-10", "2026-12-31"), (gelesen.GetProperty("rechnungsdatum").GetString(), gelesen.GetProperty("faelligAm").GetString()));
        Assert.AreEqual(("2025-001", JsonValueKind.Null), (neuesJahr.GetProperty("naechsteNummer").GetString(), neuesJahr.GetProperty("faelligAm").ValueKind), "Shown for its stored day.");
        Assert.AreEqual(("2026-001", "2026-12-10", "2026-12-31"), (ausgestellt.GetProperty("nummer").GetString(), ausgestellt.GetProperty("rechnungsdatum").GetString(), ausgestellt.GetProperty("faelligAm").GetString()));

        // Dates given when issuing win; a correction starts without dates.
        var zweiter = await books.PostOkAsync(books.Rechnungen, Eingabe("2026-12-12", null));
        var anders = await books.PostOkAsync($"{books.Rechnungen}/{Id(zweiter)}/ausstellen", new { rechnungsdatum = "2026-12-14", version = Version(zweiter) });
        var storno = await books.PostOkAsync($"{books.Rechnungen}/{Id(anders)}/storno", new { korrektur = true, version = Version(anders) });
        Assert.AreEqual(("2026-12-14", "2026-12-28"), (anders.GetProperty("rechnungsdatum").GetString(), anders.GetProperty("faelligAm").GetString()));
        Assert.AreEqual(JsonValueKind.Null, storno.GetProperty("korrektur").GetProperty("rechnungsdatum").ValueKind);
    }

    [TestMethod]
    public async Task HatPdf_AndRueckzahlungMoeglich_SayWhatThePageMayOffer()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var ausgestellt = await books.IssueAsync(await books.DraftAsync(200m));
        var entwurf = await books.DraftAsync(150m);
        var uebernommen = await books.PostOkAsync($"{books.Rechnungen}/uebernahme", new { nummer = "2026-002", rechnungsdatum = "2026-12-14", geschaeftspartnerId = books.Kunde, positionen = new[] { new { bezeichnung = "Provision", einzelpreis = 120m } } });

        Assert.IsTrue(ausgestellt.GetProperty("hatPdf").GetBoolean());
        Assert.IsFalse(entwurf.GetProperty("hatPdf").GetBoolean());
        Assert.IsFalse(uebernommen.GetProperty("hatPdf").GetBoolean());

        // The PDF of a taken-over invoice laid to its Buchung later.
        using var content = new MultipartFormDataContent();
        using var file = new ByteArrayContent(TestFiles.Pdf("nachgereicht"));
        content.Add(file, "file", "rechnung.pdf");
        using var upload = await books.Client.PostAsync($"{books.Path}/belege?buchungId={uebernommen.GetProperty("buchungId").GetGuid()}", content);
        Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode, await upload.Content.ReadAsStringAsync());
        Assert.IsTrue((await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{Id(uebernommen)}")).GetProperty("hatPdf").GetBoolean());

        // A Stornorechnung of an unpaid invoice has nothing to refund; of a paid one until the refund is confirmed.
        var stornoOffen = await books.PostOkAsync($"{books.Rechnungen}/{Id(ausgestellt)}/storno", new { version = Version(ausgestellt) });
        var bezahlt = await books.IssueAsync(await books.DraftAsync(90m));
        bezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(bezahlt)}/zahlung", new { bezahltAm = "2026-12-15", version = Version(bezahlt) });
        var stornoBezahlt = (await books.PostOkAsync($"{books.Rechnungen}/{Id(bezahlt)}/storno", new { version = Version(bezahlt) })).GetProperty("stornorechnung");
        var zurueckgezahlt = await books.PutOkAsync($"{books.Rechnungen}/{Id(stornoBezahlt)}/zahlung", new { bezahltAm = "2026-12-15", version = Version(stornoBezahlt) });

        Assert.IsFalse(stornoOffen.GetProperty("stornorechnung").GetProperty("rueckzahlungMoeglich").GetBoolean());
        Assert.IsTrue(stornoBezahlt.GetProperty("rueckzahlungMoeglich").GetBoolean());
        Assert.IsTrue(stornoBezahlt.GetProperty("hatPdf").GetBoolean());
        Assert.IsFalse(zurueckgezahlt.GetProperty("rueckzahlungMoeglich").GetBoolean());
        Assert.IsFalse(bezahlt.GetProperty("rueckzahlungMoeglich").GetBoolean(), "Only a Stornorechnung.");
    }

    [TestMethod]
    public async Task Beleg_OfAnInvoice_NamesIt_ALaterPdfDoesNot()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var rechnung = await books.IssueAsync(await books.DraftAsync(200m));
        var buchungId = rechnung.GetProperty("buchungId").GetGuid();
        using var content = new MultipartFormDataContent();
        using var file = new ByteArrayContent(TestFiles.Pdf("auftragsbestaetigung"));
        content.Add(file, "file", "auftrag.pdf");
        using var upload = await books.Client.PostAsync($"{books.Path}/belege?buchungId={buchungId}", content);
        Assert.AreEqual(HttpStatusCode.OK, upload.StatusCode, await upload.Content.ReadAsStringAsync());

        var eigenes = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/belege/{rechnung.GetProperty("belegId").GetGuid()}");
        var liste = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Path}/belege?buchungId={buchungId}");
        using var loesen = await books.Client.DeleteAsync($"{books.Path}/belege/{rechnung.GetProperty("belegId").GetGuid()}/buchung");

        Assert.AreEqual((Id(rechnung), "2026-001", false), (eigenes.GetProperty("rechnung").GetProperty("id").GetGuid(), eigenes.GetProperty("rechnung").GetProperty("nummer").GetString(), eigenes.GetProperty("rechnung").GetProperty("stornorechnung").GetBoolean()));
        Assert.AreEqual(JsonValueKind.Null, eigenes.GetProperty("jahresuebernahme").ValueKind);
        Assert.HasCount(2, liste!);
        Assert.AreEqual(1, liste!.Count(beleg => beleg.GetProperty("rechnung").ValueKind == JsonValueKind.Object), "The other one may be laid off.");
        Assert.AreEqual(HttpStatusCode.Conflict, loesen.StatusCode, "The same rule refuses it.");
    }

    [TestMethod]
    public async Task Faelle_OutsideOtherDrafts_AndTheFiguresAboveTheList()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var imEntwurf = await books.FallAsync(10_000m, 2m);
        var frei = await books.FallAsync(20_000m, 2.5m);
        var abgerechnet = await books.FallAsync(4_000m, 3m);
        await books.PostOkAsync(books.Faelle, new { bezeichnung = "Carport Probe", auftraggeberId = books.Kunde, stand = "Beraten" });
        await books.DraftAsync(fall: Id(imEntwurf));
        await books.IssueAsync(await books.DraftAsync(fall: Id(abgerechnet)));

        var alle = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Faelle}?status=AuftragErteilt");
        var waehlbar = await books.Client.GetFromJsonAsync<JsonElement[]>($"{books.Faelle}?status=AuftragErteilt&ohneEntwurf=true");
        var summen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/summen");
        using var doppelt = await books.Client.GetAsync($"{books.Faelle}?ohneEntwurf=true&ohneEntwurf=false");

        Assert.HasCount(2, alle!);
        Assert.AreEqual(Id(frei), Id(waehlbar!.Single()));
        Assert.AreEqual((2, 700m), Summe(summen, "auftragErteilt"));
        Assert.AreEqual((1, 120m), Summe(summen, "abgerechnet"));
        Assert.AreEqual((1, 0m), Summe(summen, "beraten"));
        Assert.AreEqual((0, 0m), Summe(summen, "bezahlt"));
        Assert.AreEqual(HttpStatusCode.BadRequest, doppelt.StatusCode);

        using var fremd = await RechnungsBooks.NewAsync(s_factory, Profil.Ku(), "Fremde Vermittlung");
        using var fremdeSummen = await fremd.Client.GetAsync($"{books.Faelle}/summen");
        Assert.AreEqual(HttpStatusCode.NotFound, fremdeSummen.StatusCode);
    }

    [TestMethod]
    public async Task Pdf_RateAndPercentSign_StayOnOneLine()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var fall = await books.FallAsync(10_000m, 2.5m);
        var rechnung = await books.IssueAsync(await books.DraftAsync(fall: Id(fall)));

        var bytes = await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{Id(rechnung)}/pdf");
        using var document = PdfDocument.Open(bytes);
        var buchstaben = document.GetPage(1).Letters.Where(letter => !string.IsNullOrWhiteSpace(letter.Value)).ToList();
        var prozent = buchstaben.FindIndex(letter => letter.Value == "%");

        Assert.AreEqual("2,5 %", Infrastructure.Rechnungen.RechnungPdf.ProzentFest(2.5m), "A non-breaking space: the sign never starts a line.");
        Assert.AreEqual("5", buchstaben[prozent - 1].Value);
        Assert.AreEqual(buchstaben[prozent - 1].StartBaseLine.Y, buchstaben[prozent].StartBaseLine.Y, 0.01);
    }

    [TestMethod]
    public async Task Provision_SetByHand_PrintsNoEquation_ButTheAgreement()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var vonHand = await books.PostOkAsync(books.Faelle, new { bezeichnung = "PV-Dach Probe", endkunde = "Erika Muster", auftraggeberId = books.Kunde, auftragsnummer = "AB-301", auftragssumme = 20_000m, provisionssatzProzent = 3m, provisionBetrag = 450m, stand = "AuftragErteilt" });
        var berechnet = await books.FallAsync(10_000m, 2.5m);

        var rechnung = await books.IssueAsync(await books.PostOkAsync(books.Rechnungen, new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-11-30", positionen = new object[] { new { vermittlungsfallId = Id(vonHand) }, new { vermittlungsfallId = Id(berechnet) } } }));
        var bytes = await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{Id(rechnung)}/pdf");
        using var document = PdfDocument.Open(bytes);
        var text = string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));

        Assert.AreEqual((true, false), (rechnung.GetProperty("positionen")[0].GetProperty("provisionUeberschrieben").GetBoolean(), rechnung.GetProperty("positionen")[1].GetProperty("provisionUeberschrieben").GetBoolean()));
        Assert.AreEqual(450m, rechnung.GetProperty("positionen")[0].GetProperty("netto").GetDecimal());
        StringAssert.Contains(text, "Auftrag AB-301 · Auftragssumme 20.000,00 € · Provision laut Vereinbarung");
        Assert.DoesNotContain("Provision 3", text, "No equation beside an amount set by hand.");
        StringAssert.Contains(text, "Auftragssumme 10.000,00 €");
        Assert.IsTrue(vonHand.GetProperty("abrechenbar").GetBoolean() && berechnet.GetProperty("abrechenbar").GetBoolean());
    }

    [TestMethod]
    public async Task Faelle_Vorhanden_SaysOnlyWhetherThereAreAny()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        var vorher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/vorhanden");
        var beraten = await books.PostOkAsync(books.Faelle, new { bezeichnung = "Carport Probe", stand = "Beraten" });
        var nachher = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/vorhanden");

        Assert.AreEqual((false, true), (vorher.GetProperty("vorhanden").GetBoolean(), nachher.GetProperty("vorhanden").GetBoolean()));
        Assert.HasCount(1, nachher.EnumerateObject().ToList(), "Nothing of a case travels with it.");
        Assert.IsFalse(beraten.GetProperty("abrechenbar").GetBoolean());
    }

    [TestMethod]
    public async Task Entwurf_ProposesItsDueDate_AndTheOpenListCountsTheOverdue()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.Ku());
        await books.PutOkAsync($"{books.Path}/stammdaten/rechnungen", new { zahlungszielTage = 10 });
        var ohneDatum = await books.DraftAsync(100m);
        var mitDatum = await books.PostOkAsync(books.Rechnungen, new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-11-30", positionen = new[] { new { bezeichnung = "Beratung", einzelpreis = 100m } }, rechnungsdatum = "2026-12-01" });
        var mitFaelligkeit = await books.PostOkAsync(books.Rechnungen, new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-11-30", positionen = new[] { new { bezeichnung = "Beratung", einzelpreis = 100m } }, rechnungsdatum = "2026-12-01", faelligAm = "2026-12-05" });
        var vorschau = await books.PostOkAsync($"{books.Rechnungen}/vorschau?datum=2026-12-03", new { geschaeftspartnerId = books.Kunde, leistungBis = "2026-11-30" });

        Assert.AreEqual("2026-12-25", ohneDatum.GetProperty("faelligAmVorschlag").GetString(), "Today plus the payment term.");
        Assert.AreEqual("2026-12-11", mitDatum.GetProperty("faelligAmVorschlag").GetString(), "Its stored day plus the payment term.");
        Assert.AreEqual("2026-12-05", mitFaelligkeit.GetProperty("faelligAmVorschlag").GetString(), "A stored due date stays.");
        Assert.AreEqual("2026-12-13", vorschau.GetProperty("faelligAmVorschlag").GetString());

        await books.IssueAsync(mitFaelligkeit);
        await books.IssueAsync(ohneDatum);
        var offen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/offen");
        Assert.AreEqual((2, 1, 100m), (offen.GetProperty("rechnungen").GetArrayLength(), offen.GetProperty("anzahlUeberfaellig").GetInt32(), offen.GetProperty("summeUeberfaellig").GetDecimal()));
    }

    [TestMethod]
    public async Task Einordnung_SaysWhetherTheVorsteuerIsDeducted_ByTheDayOfPayment()
    {
        using var books = await RechnungsBooks.NewAsync(s_factory, Profil.KuBisNovember());
        async Task<bool> OhneVorsteuerabzug(string belegdatum, string? zahlungsdatum)
        {
            var antwort = await books.PostOkAsync($"{books.Path}/buchungen/einordnung", new { art = "Ausgabe", belegdatum, zahlungsdatum });
            return antwort.GetProperty("ohneVorsteuerabzug").GetBoolean();
        }

        Assert.IsTrue(await OhneVorsteuerabzug("2026-11-20", null), "Unpaid: the Belegdatum, a Kleinunternehmer then.");
        Assert.IsFalse(await OhneVorsteuerabzug("2026-11-20", "2026-12-02"), "Paid after the change to Regelbesteuerung.");
        Assert.IsTrue(await OhneVorsteuerabzug("2026-12-02", "2026-11-28"), "Paid in advance as a Kleinunternehmer.");
    }

    private static (int, decimal) Summe(JsonElement summen, string status) =>
        (summen.GetProperty(status).GetProperty("anzahl").GetInt32(), summen.GetProperty(status).GetProperty("provision").GetDecimal());
}
