using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Outgoing invoices and Vermittlungsfälle through the API (stage 2): T6 and T16, the number range, immutability, payment,
/// Stornorechnung, invoices taken over, the reminder, the Kleinunternehmer counter and every forbidden access. A fixed clock
/// (15 December 2026); every name and amount is fictitious.
/// </summary>
[TestClass]
public sealed class RechnungenTests
{
    private static readonly DateTimeOffset Heute = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    private sealed record Stored(Guid Id);

    /// <summary>The books of one fictitious Mandant with what invoices need.</summary>
    private sealed record Books(HttpClient Client, Guid MandantId, string Path, Guid Anlagenbau, Guid Provision, Guid Konto, AppUser User) : IDisposable
    {
        public string Rechnungen => $"{Path}/rechnungen";

        public string Faelle => $"{Path}/vermittlungsfaelle";

        public void Dispose() => Client.Dispose();
    }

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

    // --- T16 and T6 -----------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task T16_TwoCasesOnOneInvoice_WithoutUmsatzsteuer_AndACaseIsInvoicedOnce()
    {
        using var books = await NewBooksAsync();
        var musterhof = await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m);
        var carport = await FallAsync(books, "PV-Carport Lindenau", 10_000m, 2.5m);
        Assert.AreEqual(600.00m, musterhof.GetProperty("provision").GetDecimal(), "T16: 20.000 € × 3 % = 600,00 €.");

        var entwurf = await EntwurfAsync(books, musterhof.GetProperty("id").GetGuid(), carport.GetProperty("id").GetGuid());
        Assert.AreEqual("2026-001", entwurf.GetProperty("naechsteNummer").GetString());
        Assert.AreEqual(0, entwurf.GetProperty("pflichtangaben").GetArrayLength(), entwurf.ToString());
        Assert.AreEqual(850.00m, entwurf.GetProperty("summeBrutto").GetDecimal());
        Assert.AreEqual(0m, entwurf.GetProperty("summeUmsatzsteuer").GetDecimal());

        var rechnung = await AusstellenAsync(books, entwurf);
        Assert.AreEqual(("2026-001", "Ausgestellt", "Kleinunternehmer"), (rechnung.GetProperty("nummer").GetString(), rechnung.GetProperty("status").GetString(), rechnung.GetProperty("umsatzsteuer").GetString()));
        Assert.AreEqual(new DateOnly(2026, 12, 29), DateOnly.Parse(rechnung.GetProperty("faelligAm").GetString()!, System.Globalization.CultureInfo.InvariantCulture), "14 days after the invoice date.");

        var text = await PdfTextAsync(books, rechnung.GetProperty("id").GetGuid());
        foreach (var expected in new[]
                 {
                     "Rechnung 2026-001", "Bernd Beispiel", "Anlagenbau Muster GmbH", "z. Hd. Buchhaltung", "Industriestraße 3", "UID: ATU11223344",
                     "Vermittlungsprovision PV-Dach", "(Erika Muster,", "Auftrag AB-118", "Auftragssumme 20.000,00 €", "Provision 3 %", "600,00",
                     "Provision 2,5 %", "250,00", "Gesamtbetrag", "850,00 €", "Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994",
                     "Leistungszeitraum", "01.11.2026 –", "30.11.2026", "Rechnungsdatum", "15.12.2026", "Zahlbar bis", "29.12.2026",
                     "IBAN AT61 1904 3002 3457 3201", "Verwendungszweck", "„2026-001“",
                 })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("Umsatzsteuer 20", text, "A Kleinunternehmer shows no tax.");
        Assert.DoesNotContain("Steuernummer", text, "The footer names the issuer and a UID, not the tax number.");

        // Each case is settled now; a second invoice with the first case is refused.
        var fall = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{musterhof.GetProperty("id").GetGuid()}");
        Assert.AreEqual("Abgerechnet", fall.GetProperty("status").GetString());
        Assert.AreEqual("2026-001", fall.GetProperty("rechnung").GetProperty("nummer").GetString());

        var zweiter = await EntwurfAsync(books, musterhof.GetProperty("id").GetGuid());
        Assert.AreEqual("FallNichtAbrechenbar", zweiter.GetProperty("pflichtangaben").EnumerateArray().Single().GetProperty("code").GetString());
        using var refused = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{zweiter.GetProperty("id").GetGuid()}/ausstellen", new { version = zweiter.GetProperty("version").GetInt32() });
        Assert.AreEqual(HttpStatusCode.BadRequest, refused.StatusCode);
        StringAssert.Contains(await refused.Content.ReadAsStringAsync(), "positionen.0.vermittlungsfallId");
    }

    [TestMethod]
    public async Task T6_ThePaymentSettlesIt_ItCountsOnceInTheEinnahmenAusgabenRechnung_AndNeverInAnotherMandant()
    {
        using var books = await NewBooksAsync();
        using var andere = await NewBooksAsync("Andere Vermittlung");
        var fall = await FallAsync(books, "PV-Anlage Gartenweg", 16_400m, 3m);
        var rechnung = await AusstellenAsync(books, await EntwurfAsync(books, fall.GetProperty("id").GetGuid()));
        var id = rechnung.GetProperty("id").GetGuid();

        var offen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/offen");
        Assert.AreEqual(492.00m, offen.GetProperty("summe").GetDecimal());

        var bezahlt = await PutOkAsync(books.Client, $"{books.Rechnungen}/{id}/zahlung", new { bezahltAm = "2026-12-15", zahlungsweg = "Bank", version = rechnung.GetProperty("version").GetInt32() });
        Assert.AreEqual("Bezahlt", bezahlt.GetProperty("status").GetString());
        Assert.IsTrue(bezahlt.GetProperty("zahlungZuruecknehmbar").GetBoolean());

        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{bezahlt.GetProperty("buchungId").GetGuid()}");
        Assert.AreEqual(("2026-001", "2026-12-15"), (buchung.GetProperty("belegnummer").GetString(), buchung.GetProperty("zahlungsdatum").GetString()));
        Assert.AreEqual("KU", buchung.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString());
        Assert.AreEqual(id, buchung.GetProperty("rechnung").GetProperty("id").GetGuid());

        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        Assert.AreEqual(492.00m, ea.GetProperty("summeEinnahmen").GetDecimal(), "Counted once, by its payment.");
        var fallJetzt = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{fall.GetProperty("id").GetGuid()}");
        Assert.AreEqual("Bezahlt", fallJetzt.GetProperty("status").GetString());
        Assert.AreEqual(0, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/offen")).GetProperty("rechnungen").GetArrayLength());

        // The other Mandant sees nothing of it.
        var fremdEa = await andere.Client.GetFromJsonAsync<JsonElement>($"{andere.Path}/einnahmen-ausgaben?jahr=2026");
        Assert.AreEqual(0m, fremdEa.GetProperty("summeEinnahmen").GetDecimal());
        Assert.AreEqual(0, (await andere.Client.GetFromJsonAsync<JsonElement>($"{andere.Rechnungen}?jahr=2026")).GetArrayLength());

        // Taking the payment back works while nothing is reported.
        using var zurueck = await books.Client.DeleteAsync($"{books.Rechnungen}/{id}/zahlung?version={bezahlt.GetProperty("version").GetInt32()}");
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        Assert.AreEqual(0m, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026")).GetProperty("summeEinnahmen").GetDecimal());
    }

    // --- Immutability and the books --------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Ausgestellt_NeitherInvoiceNorItsBuchungNorItsPdfChange()
    {
        using var books = await NewBooksAsync();
        var rechnung = await AusstellenAsync(books, await EntwurfFreiAsync(books, 300m));
        var id = rechnung.GetProperty("id").GetGuid();
        var version = rechnung.GetProperty("version").GetInt32();
        var buchungId = rechnung.GetProperty("buchungId").GetGuid();
        var belegId = rechnung.GetProperty("belegId").GetGuid();

        using var change = await books.Client.PutAsJsonAsync($"{books.Rechnungen}/{id}", new { geschaeftspartnerId = books.Anlagenbau, leistungBis = "2026-12-01", positionen = Array.Empty<object>(), version });
        using var delete = await books.Client.DeleteAsync($"{books.Rechnungen}/{id}?version={version}");
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{buchungId}");
        using var buchungAendern = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{buchungId}", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Anlagenbau,
            belegnummer = "2026-001",
            belegdatum = "2026-12-15",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 3000m, umsatzsteuer = 0m, brutto = 3000m } },
            version = buchung.GetProperty("version").GetInt32(),
        });
        using var buchungLoeschen = await books.Client.DeleteAsync($"{books.Path}/buchungen/{buchungId}?version={buchung.GetProperty("version").GetInt32()}");
        using var buchungStorno = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{buchungId}/storno", new { });
        using var belegLoesen = await books.Client.DeleteAsync($"{books.Path}/belege/{belegId}/buchung");

        Assert.AreEqual(HttpStatusCode.Conflict, change.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, buchungAendern.StatusCode);
        StringAssert.Contains(await buchungAendern.Content.ReadAsStringAsync(), "Rechnung 2026-001");
        Assert.AreEqual(HttpStatusCode.Conflict, buchungLoeschen.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, buchungStorno.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, belegLoesen.StatusCode);
        Assert.AreEqual(300m, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{id}")).GetProperty("summeBrutto").GetDecimal());
    }

    [TestMethod]
    public async Task Ausgestellt_StaysAsItIs_EvenForCodeThatGoesAroundIt()
    {
        using var books = await NewBooksAsync();
        var id = (await AusstellenAsync(books, await EntwurfFreiAsync(books, 300m))).GetProperty("id").GetGuid();

        async Task<InvalidOperationException> RefusedAsync(Action<Domain.Rechnungen.Rechnung, StandaloneContext> change)
        {
            // The context of the application, with its change log and guards, as every service uses it.
            await using var scope = s_factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Application.Mandanten.MandantScope>().Open(books.MandantId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rechnung = await context.Set<Domain.Rechnungen.Rechnung>().SingleAsync(entry => entry.Id == id);
            change(rechnung, new StandaloneContext(context));
            return await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        }

        var summe = await RefusedAsync((rechnung, context) => context.Set(rechnung, nameof(Domain.Rechnungen.Rechnung.SummeBrutto), 1m));
        var nummer = await RefusedAsync((rechnung, context) => context.Set(rechnung, nameof(Domain.Rechnungen.Rechnung.Nummer), "2026-999"));
        var position = await RefusedAsync((rechnung, context) => context.Set(rechnung.Positionen[0], nameof(Domain.Rechnungen.RechnungPosition.Netto), 1m));
        var geloescht = await RefusedAsync((rechnung, context) => context.Context.Remove(rechnung));
        var auftragsangaben = await RefusedAsync((rechnung, context) => context.Set(rechnung, nameof(Domain.Rechnungen.Rechnung.AuftragsangabenDrucken), false));

        StringAssert.Contains(auftragsangaben.Message, "Stornorechnung", "The choice of the order details is fixed with issuing like every field.");
        StringAssert.Contains(summe.Message, "Stornorechnung");
        StringAssert.Contains(nummer.Message, "Stornorechnung");
        StringAssert.Contains(position.Message, "Stornorechnung");
        StringAssert.Contains(geloescht.Message, "Stornorechnung");
        Assert.AreEqual(("2026-001", 300m), await InvoiceAsync());

        async Task<(string?, decimal?)> InvoiceAsync()
        {
            await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
            var rechnung = await context.Set<Domain.Rechnungen.Rechnung>().AsNoTracking().SingleAsync(entry => entry.Id == id);
            return (rechnung.Nummer, rechnung.SummeBrutto);
        }
    }

    /// <summary>Sets a stored value past the entity, as code that goes around it would.</summary>
    private sealed record StandaloneContext(AppDbContext Context)
    {
        public void Set(object entity, string property, object? value) => Context.Entry(entity).Property(property).CurrentValue = value;
    }

    [TestMethod]
    public async Task EinnahmenAusgaben_OfAKleinunternehmer_CountsExpensesGross()
    {
        using var books = await NewBooksAsync();
        var buero = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Büro", kind = "Ausgabe", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "UebrigeAufwendungen" } } });
        await PostOkAsync(books.Client, $"{books.Path}/buchungen", new
        {
            art = "Ausgabe",
            geschaeftspartnerId = books.Anlagenbau,
            belegnummer = "B-12",
            belegdatum = "2026-12-02",
            leistungsdatum = "2026-12-02",
            zahlungsdatum = "2026-12-02",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = buero.Id, steuerschluessel = "VSt20", netto = 100m, umsatzsteuer = 20m, brutto = 120m } },
        });

        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");

        Assert.AreEqual(120m, ea.GetProperty("summeAusgaben").GetDecimal(), "No Vorsteuer for a Kleinunternehmer: the Umsatzsteuer is part of the expense.");
    }

    [TestMethod]
    public async Task Ausstellen_TwoAtTheSameMoment_GetConsecutiveNumbers_WithoutGapOrTwin()
    {
        using var books = await NewBooksAsync();
        var entwuerfe = new List<JsonElement>();
        for (var index = 0; index < 4; index++)
        {
            entwuerfe.Add(await EntwurfFreiAsync(books, 100m + index));
        }

        var antworten = await Task.WhenAll(entwuerfe.Select(async entwurf =>
        {
            using var response = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { version = entwurf.GetProperty("version").GetInt32() });
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("nummer").GetString();
        }));

        CollectionAssert.AreEquivalent(new[] { "2026-001", "2026-002", "2026-003", "2026-004" }, antworten);
        var naechste = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2026");
        Assert.AreEqual("2026-005", naechste.GetProperty("nummer").GetString());
    }

    [TestMethod]
    public async Task Ausstellen_TwoDraftsWithTheSameCase_AtTheSameMoment_OnlyOneIsIssued()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Anlage Feldblick", 18_600m, 2.5m)).GetProperty("id").GetGuid();
        var erster = await EntwurfAsync(books, fall);
        var zweiter = await EntwurfAsync(books, fall);

        var status = await Task.WhenAll(new[] { erster, zweiter }.Select(async entwurf =>
        {
            using var response = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { version = entwurf.GetProperty("version").GetInt32() });
            return response.StatusCode;
        }));

        Assert.AreEqual(1, status.Count(code => code == HttpStatusCode.OK), string.Join(", ", status));
        var liste = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}?jahr=2026");
        Assert.AreEqual(1, liste.EnumerateArray().Count(rechnung => rechnung.GetProperty("status").GetString() == "Ausgestellt"));
        Assert.AreEqual("2026-001", liste.EnumerateArray().Single(rechnung => rechnung.GetProperty("status").GetString() == "Ausgestellt").GetProperty("nummer").GetString(), "The refused one took no number.");
    }

    // --- Storno, correction, taking over ----------------------------------------------------------------------------------

    [TestMethod]
    public async Task Storno_OwnNumber_NegatedAmounts_FreesTheCase_AndPreparesTheCorrection()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Anlage Feldblick", 18_600m, 2.5m)).GetProperty("id").GetGuid();
        var original = await AusstellenAsync(books, await EntwurfAsync(books, fall));

        var ergebnis = await PostOkAsync(books.Client, $"{books.Rechnungen}/{original.GetProperty("id").GetGuid()}/storno", new { korrektur = true, version = original.GetProperty("version").GetInt32() });
        var storno = ergebnis.GetProperty("stornorechnung");
        var korrektur = ergebnis.GetProperty("korrektur");

        Assert.AreEqual(("2026-002", "Stornorechnung", -465.00m), (storno.GetProperty("nummer").GetString(), storno.GetProperty("art").GetString(), storno.GetProperty("summeBrutto").GetDecimal()));
        Assert.AreEqual("2026-001", storno.GetProperty("stornoVon").GetProperty("nummer").GetString());
        Assert.AreEqual("Storniert", ergebnis.GetProperty("original").GetProperty("status").GetString());
        Assert.AreEqual(("Entwurf", fall), (korrektur.GetProperty("status").GetString(), korrektur.GetProperty("positionen")[0].GetProperty("vermittlungsfallId").GetGuid()));
        Assert.AreEqual(0, korrektur.GetProperty("pflichtangaben").GetArrayLength(), "The case is free again: the correction can be issued.");

        var stornoBuchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{storno.GetProperty("buchungId").GetGuid()}");
        Assert.AreEqual(original.GetProperty("buchungId").GetGuid(), stornoBuchung.GetProperty("stornoVonId").GetGuid());
        Assert.AreEqual("2026-002", stornoBuchung.GetProperty("belegnummer").GetString());
        Assert.AreEqual(-465.00m, stornoBuchung.GetProperty("positionen")[0].GetProperty("brutto").GetDecimal());
        var text = await PdfTextAsync(books, storno.GetProperty("id").GetGuid());
        Assert.Contains("Stornorechnung 2026-002", text);
        Assert.Contains("zur Rechnung 2026-001 vom 15.12.2026", text);

        var korrigiert = await AusstellenAsync(books, korrektur);
        Assert.AreEqual("2026-003", korrigiert.GetProperty("nummer").GetString());
        var ea = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026");
        Assert.AreEqual(1, ea.GetProperty("nichtBezahlt").GetArrayLength(), "Original and Storno, both unpaid, are nothing open; the corrected one is.");

        // A paid original: the refund is confirmed on the Stornorechnung, an unpaid one has nothing to refund.
        using var erstattung = await books.Client.PutAsJsonAsync($"{books.Rechnungen}/{storno.GetProperty("id").GetGuid()}/zahlung", new { bezahltAm = "2026-12-15", version = storno.GetProperty("version").GetInt32() });
        Assert.AreEqual(HttpStatusCode.Conflict, erstattung.StatusCode);
    }

    [TestMethod]
    public async Task Uebernahme_KeepsItsNumber_ContinuesTheRange_AndTakesItsPdf()
    {
        using var books = await NewBooksAsync();
        var belegId = await UploadPdfAsync(books);

        var uebernommen = await PostOkAsync(books.Client, $"{books.Rechnungen}/uebernahme", new
        {
            nummer = "2026-007",
            rechnungsdatum = "2026-12-01",
            geschaeftspartnerId = books.Anlagenbau,
            leistungVon = "2026-11-01",
            leistungBis = "2026-11-30",
            positionen = new[] { new { bezeichnung = "Vermittlungsprovision November 2026", einzelpreis = 380m } },
            bezahltAm = "2026-12-10",
            belegId,
            nummerBestaetigt = true,
        });
        var fremdeForm = await PostOkAsync(books.Client, $"{books.Rechnungen}/uebernahme", new
        {
            nummer = "R-17/2026",
            rechnungsdatum = "2026-12-02",
            geschaeftspartnerId = books.Anlagenbau,
            positionen = new[] { new { bezeichnung = "Beratungspauschale", einzelpreis = 120m } },
        });
        using var doppelt = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/uebernahme", new
        {
            nummer = "2026-007",
            rechnungsdatum = "2026-12-01",
            geschaeftspartnerId = books.Anlagenbau,
            positionen = new[] { new { bezeichnung = "Noch einmal", einzelpreis = 1m } },
        });

        Assert.AreEqual(("Bezahlt", true, belegId), (uebernommen.GetProperty("status").GetString(), uebernommen.GetProperty("uebernommen").GetBoolean(), uebernommen.GetProperty("belegId").GetGuid()));
        Assert.AreEqual(("Ausgestellt", "2026-12-02"), (fremdeForm.GetProperty("status").GetString(), fremdeForm.GetProperty("leistungBis").GetString()));
        Assert.AreEqual(HttpStatusCode.BadRequest, doppelt.StatusCode);
        StringAssert.Contains(await doppelt.Content.ReadAsStringAsync(), "gibt es in diesem Mandanten schon");
        Assert.AreEqual("2026-008", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/naechste-nummer?jahr=2026")).GetProperty("nummer").GetString(), "R-17/2026 moves no counter.");
        var pdf = await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{uebernommen.GetProperty("id").GetGuid()}/pdf");
        CollectionAssert.AreEqual(TestFiles.Pdf(), pdf, "Its own PDF, never a generated one.");
        Assert.AreEqual(380m, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/einnahmen-ausgaben?jahr=2026")).GetProperty("summeEinnahmen").GetDecimal(), "The paid one counts, the unpaid one not yet.");
    }

    [TestMethod]
    public async Task DeleteBeleg_ThePdfOfAnInvoice_IsRefusedWithTheSentenceOfTheInvoice_AndStays()
    {
        using var books = await NewBooksAsync();
        var uebernommenesPdf = await UploadPdfAsync(books);
        var uebernommen = await PostOkAsync(books.Client, $"{books.Rechnungen}/uebernahme", new
        {
            nummer = "2026-007",
            rechnungsdatum = "2026-12-01",
            geschaeftspartnerId = books.Anlagenbau,
            positionen = new[] { new { bezeichnung = "Vermittlungsprovision November 2026", einzelpreis = 380m } },
            belegId = uebernommenesPdf,
            nummerBestaetigt = true,
        });
        var ausgestellt = await AusstellenAsync(books, await EntwurfFreiAsync(books, 300m));

        using var uploaded = await books.Client.DeleteAsync($"{books.Path}/belege/{uebernommenesPdf}?mitVorschlag=true");
        using var generated = await books.Client.DeleteAsync($"{books.Path}/belege/{ausgestellt.GetProperty("belegId").GetGuid()}");

        // The invoice is named, not the Buchung: laying the PDF off its Buchung would not help here.
        foreach (var refused in new[] { uploaded, generated })
        {
            Assert.AreEqual(HttpStatusCode.Conflict, refused.StatusCode);
            var text = await refused.Content.ReadAsStringAsync();
            StringAssert.Contains(text, "PDF einer ausgestellten Rechnung");
            Assert.DoesNotContain("von der Buchung lösen", text);
        }

        var pdf = await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{uebernommen.GetProperty("id").GetGuid()}/pdf");
        CollectionAssert.AreEqual(TestFiles.Pdf(), pdf, "The PDF is still there.");
    }

    // --- Regelbesteuerung -------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Regelbesteuerung_ShowsTwentyPercent_YearAndNumberWithoutSeparator_AndNeedsItsUid()
    {
        using var books = await NewBooksAsync("Sonnenstrom Probe", regelbesteuerung: true);
        await PutOkAsync(books.Client, $"{books.Path}/stammdaten/rechnungen", new { nummernmuster = "{Jahr}{Nummer}", mindeststellen = 2 });
        var entwurf = await EntwurfFreiAsync(books, 380m);

        Assert.AreEqual("AusstellerUid", entwurf.GetProperty("pflichtangaben").EnumerateArray().Single().GetProperty("code").GetString());
        using var ohneUid = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { version = entwurf.GetProperty("version").GetInt32() });
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneUid.StatusCode);
        StringAssert.Contains(await ohneUid.Content.ReadAsStringAsync(), "UID-Nummer");

        await PutOkAsync(books.Client, $"{books.Path}/stammdaten", Aussteller with { Uid = "ATU12345678" });
        var rechnung = await AusstellenAsync(books, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}")));

        Assert.AreEqual(("202601", 456.00m, 76.00m), (rechnung.GetProperty("nummer").GetString(), rechnung.GetProperty("summeBrutto").GetDecimal(), rechnung.GetProperty("summeUmsatzsteuer").GetDecimal()));
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{rechnung.GetProperty("buchungId").GetGuid()}");
        Assert.AreEqual(("USt20", 76.00m), (buchung.GetProperty("positionen")[0].GetProperty("steuerschluessel").GetString(), buchung.GetProperty("positionen")[0].GetProperty("umsatzsteuer").GetDecimal()));
        var text = await PdfTextAsync(books, rechnung.GetProperty("id").GetGuid());
        foreach (var expected in new[] { "Rechnung 202601", "Summe netto 20 %", "380,00 €", "Umsatzsteuer 20 %", "76,00 €", "Gesamtbetrag brutto", "456,00 €", "UID ATU12345678" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("Kleinunternehmer", text);
    }

    // --- Reminder, counter, settings, credit note -------------------------------------------------------------------------

    [TestMethod]
    public async Task Zahlungserinnerung_ListsTheOpenInvoices_AndNotesTheDay()
    {
        using var books = await NewBooksAsync();
        var alt = await AusstellenAsync(books, await EntwurfFreiAsync(books, 210m), "2026-11-20");
        var neu = await AusstellenAsync(books, await EntwurfFreiAsync(books, 90m));
        var offen = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/offen");
        Assert.AreEqual((300m, 210m), (offen.GetProperty("summe").GetDecimal(), offen.GetProperty("summeUeberfaellig").GetDecimal()));
        Assert.AreEqual(11, offen.GetProperty("rechnungen")[0].GetProperty("ueberfaelligTage").GetInt32(), "Dated 20 November, due 4 December, today is the 15th.");

        using var response = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/zahlungserinnerung", new { geschaeftspartnerId = books.Anlagenbau });
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        using var document = PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
        var text = string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
        foreach (var expected in new[] { "Zahlungserinnerung", "2026-001", "210,00 €", "als gegenstandslos" })
        {
            Assert.Contains(expected, text);
        }

        Assert.DoesNotContain("2026-002", text, "Without a choice only what is overdue.");
        Assert.AreEqual("2026-12-15", (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{alt.GetProperty("id").GetGuid()}")).GetProperty("letzteErinnerungAm").GetString());
        Assert.AreEqual(JsonValueKind.Null, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{neu.GetProperty("id").GetGuid()}")).GetProperty("letzteErinnerungAm").ValueKind);

        // Named explicitly, an invoice not yet due is reminded of too.
        using var gewaehlt = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/zahlungserinnerung", new { geschaeftspartnerId = books.Anlagenbau, rechnungIds = new[] { neu.GetProperty("id").GetGuid() } });
        Assert.AreEqual(HttpStatusCode.OK, gewaehlt.StatusCode, await gewaehlt.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task Kleinunternehmer_CounterOfTheYear_CountsIssuedInvoicesByTheirServicePeriod()
    {
        using var books = await NewBooksAsync();
        await AusstellenAsync(books, await EntwurfFreiAsync(books, 1_234.56m));
        await EntwurfFreiAsync(books, 100m);

        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/kleinunternehmer?jahr=2026");

        Assert.AreEqual((55_000m, 60_500m, 1_234.56m, 100m), (stand.GetProperty("umsatzgrenze").GetDecimal(), stand.GetProperty("toleranzgrenze").GetDecimal(), stand.GetProperty("umsatz").GetDecimal(), stand.GetProperty("imEntwurf").GetDecimal()));
        Assert.AreEqual(("ImRahmen", "Kleinunternehmer"), (stand.GetProperty("stufe").GetString(), stand.GetProperty("umsatzsteuer").GetString()));
        using var ohneRegelwerk = await books.Client.GetAsync($"{books.Rechnungen}/kleinunternehmer?jahr={Regelwerke.ErstesJahrOhne}");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, ohneRegelwerk.StatusCode);
    }

    [TestMethod]
    public async Task Einstellungen_AreCheckedPerField_AndAChangeKeepsWhatItDoesNotName()
    {
        using var books = await NewBooksAsync();

        using var muster = await books.Client.PutAsJsonAsync($"{books.Path}/stammdaten/rechnungen", new { nummernmuster = "{Jahr}0{Nummer}" });
        var ausgabe = await CreateAsync(books.Client, $"{books.Path}/kategorien", new { name = "Büro", kind = "Ausgabe", isActive = true });
        using var kategorie = await books.Client.PutAsJsonAsync($"{books.Path}/stammdaten/rechnungen", new { kategorieId = ausgabe.Id });
        await PutOkAsync(books.Client, $"{books.Path}/stammdaten/rechnungen", new { zahlungszielTage = 30 });
        var stand = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/stammdaten/rechnungen");

        Assert.AreEqual(HttpStatusCode.BadRequest, muster.StatusCode);
        StringAssert.Contains(await muster.Content.ReadAsStringAsync(), "keine Ziffern");
        Assert.AreEqual(HttpStatusCode.BadRequest, kategorie.StatusCode);
        Assert.AreEqual((30, books.Provision, books.Konto), (stand.GetProperty("zahlungszielTage").GetInt32(), stand.GetProperty("kategorieId").GetGuid(), stand.GetProperty("bankkontoId").GetGuid()));
    }

    [TestMethod]
    public async Task Gutschrift_OfTheInstaller_SettlesCasesInsteadOfAnInvoice()
    {
        using var books = await NewBooksAsync();
        var eins = (await FallAsync(books, "PV-Anlage Probe", 10_000m, 2m)).GetProperty("id").GetGuid();
        var zwei = (await FallAsync(books, "PV-Anlage Beispiel", 5_000m, 2m)).GetProperty("id").GetGuid();
        var gutschrift = await PostOkAsync(books.Client, $"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Anlagenbau,
            belegnummer = "GS-4711",
            belegdatum = "2026-12-05",
            leistungsdatum = "2026-11-30",
            zahlungsdatum = "2026-12-09",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Provision, steuerschluessel = "KU", netto = 300m, umsatzsteuer = 0m, brutto = 300m } },
        });

        var faelle = await PutOkAsync(books.Client, $"{books.Faelle}/gutschrift", new { buchungId = gutschrift.GetProperty("id").GetGuid(), fallIds = new[] { eins, zwei } });
        Assert.IsTrue(faelle.EnumerateArray().All(fall => fall.GetProperty("status").GetString() == "Bezahlt"), faelle.ToString());
        Assert.AreEqual("GS-4711", faelle[0].GetProperty("gutschrift").GetProperty("belegnummer").GetString());

        var entwurf = await EntwurfAsync(books, eins);
        Assert.AreEqual("FallNichtAbrechenbar", entwurf.GetProperty("pflichtangaben").EnumerateArray().Single().GetProperty("code").GetString(), "Settled by the credit note.");

        using var loesen = await books.Client.DeleteAsync($"{books.Faelle}/{zwei}/gutschrift?version={faelle.EnumerateArray().Single(fall => fall.GetProperty("id").GetGuid() == zwei).GetProperty("version").GetInt32()}");
        Assert.AreEqual(HttpStatusCode.OK, loesen.StatusCode, await loesen.Content.ReadAsStringAsync());
        Assert.AreEqual("AuftragErteilt", (await loesen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [TestMethod]
    public async Task Provision_Calculator_AndAnAmountSetByHand()
    {
        using var books = await NewBooksAsync();

        var berechnet = await PostOkAsync(books.Client, $"{books.Faelle}/provision", new { auftragssumme = 20_000m, provisionssatzProzent = 3m });
        var gesetzt = await PostOkAsync(books.Client, $"{books.Faelle}/provision", new { auftragssumme = 20_000m, provisionssatzProzent = 3m, provisionBetrag = 550m });
        using var falsch = await books.Client.PostAsJsonAsync($"{books.Faelle}/provision", new { auftragssumme = 20_000m, provisionssatzProzent = 3.125m });

        Assert.AreEqual((600m, false), (berechnet.GetProperty("betrag").GetDecimal(), berechnet.GetProperty("ueberschrieben").GetBoolean()));
        Assert.AreEqual((550m, 600m, true), (gesetzt.GetProperty("betrag").GetDecimal(), gesetzt.GetProperty("berechnet").GetDecimal(), gesetzt.GetProperty("ueberschrieben").GetBoolean()));
        Assert.AreEqual(HttpStatusCode.BadRequest, falsch.StatusCode);
    }

    [TestMethod]
    public async Task Vorschau_ShowsTheDraftAsItWouldBe_AndStoresNothing()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m)).GetProperty("id").GetGuid();

        var vorschau = await PostOkAsync(books.Client, $"{books.Rechnungen}/vorschau", new
        {
            geschaeftspartnerId = books.Anlagenbau,
            positionen = new object[] { new { vermittlungsfallId = fall }, new { bezeichnung = "Beratungspauschale", menge = 2m, einzelpreis = 75.5m } },
        });

        var zeilen = vorschau.GetProperty("positionen");
        Assert.AreEqual(("Entwurf", "2026-001"), (vorschau.GetProperty("status").GetString(), vorschau.GetProperty("naechsteNummer").GetString()));
        Assert.AreEqual((600.00m, "AB-118", 151.00m), (zeilen[0].GetProperty("netto").GetDecimal(), zeilen[0].GetProperty("auftragsnummer").GetString(), zeilen[1].GetProperty("netto").GetDecimal()));
        Assert.AreEqual(751.00m, vorschau.GetProperty("summeBrutto").GetDecimal());
        Assert.AreEqual("Umsatzsteuerbefreit – Kleinunternehmer gemäß § 6 Abs. 1 Z 27 UStG 1994", vorschau.GetProperty("befreiungshinweis").GetString(), "The note as it will print.");
        Assert.AreEqual("Leistungszeitraum", vorschau.GetProperty("pflichtangaben").EnumerateArray().Single().GetProperty("code").GetString(), "Only the service period is missing.");

        // Nothing was stored: no draft in the list, the case named by no draft.
        Assert.AreEqual(0, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}?jahr=2026")).GetArrayLength());
        Assert.AreEqual(0, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{fall}")).GetProperty("entwuerfe").GetArrayLength());

        // Input errors per field, as when saving.
        using var falsch = await books.Client.PostAsJsonAsync($"{books.Rechnungen}/vorschau", new { leistungVon = "2026-11-30", leistungBis = "2026-11-01" });
        Assert.AreEqual(HttpStatusCode.BadRequest, falsch.StatusCode);
        StringAssert.Contains(await falsch.Content.ReadAsStringAsync(), "leistungBis");
    }

    [TestMethod]
    public async Task Entwurf_ShownForAnotherInvoiceDate_HasTheNumberAndFindingsOfThatDay()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Vermittlung");
        var entwurf = await EntwurfFreiAsync(books, 300m);
        var pfad = $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}";

        // Dated back into the year before: its own number range. The tax status follows the service (November 2026), not the date.
        var vorjahr = await books.Client.GetFromJsonAsync<JsonElement>($"{pfad}?datum=2025-12-30");
        Assert.AreEqual("2025-001", vorjahr.GetProperty("naechsteNummer").GetString());
        Assert.DoesNotContain("KeinSteuerprofil", vorjahr.GetProperty("pflichtangaben").EnumerateArray().Select(befund => befund.GetProperty("code").GetString()).ToList());

        // Without a date as of today; the preview takes the same date, and a service in 2025 finds no Steuerprofil that day.
        Assert.AreEqual("2026-001", (await books.Client.GetFromJsonAsync<JsonElement>(pfad)).GetProperty("naechsteNummer").GetString());
        var vorschau = await PostOkAsync(books.Client, $"{books.Rechnungen}/vorschau?datum=2025-12-30", new { geschaeftspartnerId = books.Anlagenbau, leistungBis = "2025-12-30" });
        Assert.AreEqual("2025-001", vorschau.GetProperty("naechsteNummer").GetString());
        Assert.Contains("KeinSteuerprofil", vorschau.GetProperty("pflichtangaben").EnumerateArray().Select(befund => befund.GetProperty("code").GetString()).ToList());

        // A date that is no date is refused; the other Mandant does not see the draft at any date.
        using var falsch = await books.Client.GetAsync($"{pfad}?datum=30.12.2025");
        Assert.AreEqual(HttpStatusCode.BadRequest, falsch.StatusCode);
        using var fremderBlick = await fremd.Client.GetAsync($"{fremd.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}?datum=2025-12-30");
        Assert.AreEqual(HttpStatusCode.NotFound, fremderBlick.StatusCode);
    }

    [TestMethod]
    public async Task NaechsteNummer_WithAPatternBeingTyped_ShowsItWithoutStoringIt()
    {
        using var books = await NewBooksAsync();
        await AusstellenAsync(books, await EntwurfFreiAsync(books, 120m));
        var pfad = $"{books.Rechnungen}/naechste-nummer?jahr=2026";

        var probe = await books.Client.GetFromJsonAsync<JsonElement>($"{pfad}&muster={Uri.EscapeDataString("{Jahr}{Nummer}")}&mindeststellen=2");
        Assert.AreEqual(("202602", "{Jahr}{Nummer}"), (probe.GetProperty("nummer").GetString(), probe.GetProperty("muster").GetString()), "The running number continues.");
        Assert.AreEqual("2026-002", (await books.Client.GetFromJsonAsync<JsonElement>(pfad)).GetProperty("nummer").GetString(), "Nothing was stored.");

        using var falsch = await books.Client.GetAsync($"{pfad}&muster={Uri.EscapeDataString("RE-{Nummer}")}");
        Assert.AreEqual(HttpStatusCode.BadRequest, falsch.StatusCode);
        StringAssert.Contains(await falsch.Content.ReadAsStringAsync(), "genau einmal {Jahr}");

        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            using var fremd = await admin.GetAsync($"{pfad}&muster={Uri.EscapeDataString("{Jahr}{Nummer}")}");
            Assert.AreEqual(HttpStatusCode.NotFound, fremd.StatusCode);
        }
    }

    [TestMethod]
    public async Task Vorschau_OfAnotherMandant_ReachesNeitherItsCustomersNorItsCases()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Vermittlung");
        var fall = (await FallAsync(books, "PV-Anlage Geheim", 10_000m, 2m)).GetProperty("id").GetGuid();

        // A case and a customer of another Mandant are unknown here, as if they did not exist.
        using var fremderFall = await fremd.Client.PostAsJsonAsync($"{fremd.Rechnungen}/vorschau", new { geschaeftspartnerId = fremd.Anlagenbau, positionen = new[] { new { vermittlungsfallId = fall } } });
        using var fremderKunde = await fremd.Client.PostAsJsonAsync($"{fremd.Rechnungen}/vorschau", new { geschaeftspartnerId = books.Anlagenbau });
        Assert.AreEqual(HttpStatusCode.BadRequest, fremderFall.StatusCode);
        var antwort = await fremderFall.Content.ReadAsStringAsync();
        StringAssert.Contains(antwort, "positionen.0.vermittlungsfallId");
        Assert.DoesNotContain("PV-Anlage Geheim", antwort);
        Assert.AreEqual(HttpStatusCode.BadRequest, fremderKunde.StatusCode);
        Assert.DoesNotContain("Anlagenbau Muster", await fremderKunde.Content.ReadAsStringAsync());

        // Through the own address of a Mandant one is not assigned to: 404, also for an administrator; without a session 401.
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            using var response = await admin.PostAsJsonAsync($"{books.Rechnungen}/vorschau", new { geschaeftspartnerId = books.Anlagenbau });
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var abgemeldet = s_factory.CreateWebClient();
        using var ohneSitzung = await abgemeldet.PostAsJsonAsync($"{books.Rechnungen}/vorschau", new { });
        Assert.AreEqual(HttpStatusCode.Unauthorized, ohneSitzung.StatusCode);
    }

    // --- Order details and the preview of the PDF ----------------------------------------------------------------------------

    [TestMethod]
    public async Task AuftragsangabenDrucken_False_PrintsNoOrderLine_OnTheInvoiceNorItsStornorechnung_AndTheCorrectionKeepsTheChoice()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m)).GetProperty("id").GetGuid();
        var entwurf = await PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungVon = "2026-11-01",
            leistungBis = "2026-11-30",
            positionen = new[] { new { vermittlungsfallId = fall } },
            auftragsangabenDrucken = false,
        });
        Assert.IsFalse(entwurf.GetProperty("auftragsangabenDrucken").GetBoolean());

        var rechnung = await AusstellenAsync(books, entwurf);
        var text = await PdfTextAsync(books, rechnung.GetProperty("id").GetGuid());

        Assert.IsFalse(rechnung.GetProperty("auftragsangabenDrucken").GetBoolean());
        Assert.Contains("Vermittlungsprovision PV-Dach", text);
        Assert.Contains("600,00", text);
        foreach (var unexpected in new[] { "Auftrag AB-118", "AB-118", "Auftragssumme", "Provision 3" })
        {
            Assert.DoesNotContain(unexpected, text);
        }

        // The order details stay stored on the line and in the books; only the PDF leaves them out.
        Assert.AreEqual(("AB-118", 20_000m), (rechnung.GetProperty("positionen")[0].GetProperty("auftragsnummer").GetString(), rechnung.GetProperty("positionen")[0].GetProperty("auftragssumme").GetDecimal()));
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{rechnung.GetProperty("buchungId").GetGuid()}");
        StringAssert.Contains(buchung.GetProperty("positionen")[0].GetProperty("bezeichnung").GetString(), "Auftrag AB-118");

        var storno = await PostOkAsync(books.Client, $"{books.Rechnungen}/{rechnung.GetProperty("id").GetGuid()}/storno", new { korrektur = true, version = rechnung.GetProperty("version").GetInt32() });
        var stornoText = await PdfTextAsync(books, storno.GetProperty("stornorechnung").GetProperty("id").GetGuid());
        Assert.IsFalse(storno.GetProperty("stornorechnung").GetProperty("auftragsangabenDrucken").GetBoolean());
        Assert.IsFalse(storno.GetProperty("korrektur").GetProperty("auftragsangabenDrucken").GetBoolean());
        Assert.Contains("Stornorechnung 2026-002", stornoText);
        Assert.DoesNotContain("Auftragssumme", stornoText);
    }

    [TestMethod]
    public async Task AuftragsangabenDrucken_WithoutIt_IsTrue_AndTheLineIsPrinted()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m)).GetProperty("id").GetGuid();
        var entwurf = await EntwurfAsync(books, fall);
        Assert.IsTrue(entwurf.GetProperty("auftragsangabenDrucken").GetBoolean());

        // Changed back and forth on the draft like every field.
        var aus = await PutOkAsync(books.Client, $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}", new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungBis = "2026-11-30",
            positionen = new[] { new { vermittlungsfallId = fall } },
            auftragsangabenDrucken = false,
            version = entwurf.GetProperty("version").GetInt32(),
        });
        Assert.IsFalse(aus.GetProperty("auftragsangabenDrucken").GetBoolean());
        var wieder = await PutOkAsync(books.Client, $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}", new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungBis = "2026-11-30",
            positionen = new[] { new { vermittlungsfallId = fall } },
            version = aus.GetProperty("version").GetInt32(),
        });
        Assert.IsTrue(wieder.GetProperty("auftragsangabenDrucken").GetBoolean(), "Without the field the line is printed.");

        var text = await PdfTextAsync(books, (await AusstellenAsync(books, wieder)).GetProperty("id").GetGuid());
        Assert.Contains("Auftrag AB-118", text);
        Assert.Contains("Auftragssumme 20.000,00 €", text);
    }

    [TestMethod]
    public async Task Pdf_PaymentNoteComesLast_AfterTheSchlusstext_AndTheIssuerIsNotRepeatedAboveTheRecipient()
    {
        using var books = await NewBooksAsync();
        await PutOkAsync(books.Client, $"{books.Path}/stammdaten/rechnungen", new { schlusstext = "Vielen Dank für die gute Zusammenarbeit." });
        var entwurf = await PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungBis = "2026-11-30",
            text = "Leistung laut Vereinbarung.",
            positionen = new[] { new { bezeichnung = "Beratungspauschale", menge = 1m, einzelpreis = 300m } },
        });

        var text = await PdfTextAsync(books, (await AusstellenAsync(books, entwurf)).GetProperty("id").GetGuid());

        var schluss = text.IndexOf("Vielen Dank für die gute Zusammenarbeit.", StringComparison.Ordinal);
        var zahlung = text.IndexOf("Bitte überweisen Sie", StringComparison.Ordinal);
        Assert.IsTrue(text.IndexOf("Leistung laut Vereinbarung.", StringComparison.Ordinal) is > 0 and var eigener && eigener < schluss, text);
        Assert.IsTrue(schluss > 0 && zahlung > schluss, "The payment note is the last thing to read.");
        Assert.DoesNotContain("Bernd Beispiel, Musterweg 1", text, "The letterhead says who writes; no sender line above the recipient.");
        Assert.DoesNotContain("Musterweg 1 · 4000", text, "Street and „PLZ Ort“ stand on lines of their own.");
    }

    [TestMethod]
    public async Task VorschauPdf_ShowsTheDraftAsIssuingWouldPrintIt_AndStoresNothing()
    {
        using var books = await NewBooksAsync();
        var fall = (await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m)).GetProperty("id").GetGuid();
        var entwurf = await EntwurfAsync(books, fall);
        var id = entwurf.GetProperty("id").GetGuid();
        var vorher = await StandAsync(books);

        using var response = await books.Client.GetAsync($"{books.Rechnungen}/{id}/vorschau-pdf");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        Assert.AreEqual("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual("inline", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.AreEqual("Vorschau Rechnung 2026-001.pdf", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.IsTrue(response.Headers.CacheControl?.NoStore, "A preview is never cached.");
        Assert.AreEqual("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single(), "Shown in a frame of the application like the PDF of an invoice.");
        var vorschau = PdfWords(await response.Content.ReadAsByteArrayAsync());
        Assert.IsTrue(vorschau.Marken.All(marke => marke == "Vorschau"), "Every page is marked as a preview.");

        // Nothing stored: no Beleg, no Buchung, no entry in the change log, the draft unchanged and the number still free.
        Assert.AreEqual(vorher, await StandAsync(books));
        var danach = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{id}");
        Assert.AreEqual((entwurf.GetProperty("version").GetInt32(), "Entwurf", "2026-001"), (danach.GetProperty("version").GetInt32(), danach.GetProperty("status").GetString(), danach.GetProperty("naechsteNummer").GetString()));

        // Issuing prints exactly what the preview showed, without the mark.
        var rechnung = await AusstellenAsync(books, danach);
        var ausgestellt = PdfWords(await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{rechnung.GetProperty("id").GetGuid()}/pdf"));
        Assert.IsTrue(ausgestellt.Marken.All(string.IsNullOrEmpty), "The issued invoice carries no mark.");
        CollectionAssert.AreEqual(ausgestellt.Woerter, vorschau.Woerter);
    }

    [TestMethod]
    public async Task VorschauPdf_OnlyForADraftWithEverythingIssuingNeeds_ButNotHeldUpByTheKleinunternehmerLimit()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Vermittlung");
        var ausgestellt = await AusstellenAsync(books, await EntwurfFreiAsync(books, 300m));
        var ohneZeitraum = await PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            positionen = new[] { new { bezeichnung = "Beratungspauschale", menge = 1m, einzelpreis = 300m } },
        });
        var ueberDerGrenze = await EntwurfFreiAsync(books, 70_000m);
        Assert.IsTrue(ueberDerGrenze.GetProperty("pflichtangaben").EnumerateArray().Any(befund => befund.GetProperty("code").GetString() == "KleinunternehmerToleranzUeberschritten" && befund.GetProperty("blockiert").GetBoolean()));

        using var issued = await books.Client.GetAsync($"{books.Rechnungen}/{ausgestellt.GetProperty("id").GetGuid()}/vorschau-pdf");
        using var unknown = await books.Client.GetAsync($"{books.Rechnungen}/{Guid.NewGuid()}/vorschau-pdf");
        using var foreign = await fremd.Client.GetAsync($"{fremd.Rechnungen}/{ohneZeitraum.GetProperty("id").GetGuid()}/vorschau-pdf");
        using var incomplete = await books.Client.GetAsync($"{books.Rechnungen}/{ohneZeitraum.GetProperty("id").GetGuid()}/vorschau-pdf");
        using var limit = await books.Client.GetAsync($"{books.Rechnungen}/{ueberDerGrenze.GetProperty("id").GetGuid()}/vorschau-pdf");
        using var future = await books.Client.GetAsync($"{books.Rechnungen}/{ueberDerGrenze.GetProperty("id").GetGuid()}/vorschau-pdf?datum=2026-12-31");
        using var abgemeldet = s_factory.CreateWebClient();
        using var ohneSitzung = await abgemeldet.GetAsync($"{books.Rechnungen}/{ueberDerGrenze.GetProperty("id").GetGuid()}/vorschau-pdf");

        Assert.AreEqual(HttpStatusCode.NotFound, issued.StatusCode, "An issued invoice has its own PDF.");
        Assert.AreEqual(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode, "Another Mandant's draft is as if it did not exist.");
        Assert.AreEqual(HttpStatusCode.BadRequest, incomplete.StatusCode);
        var problem = await incomplete.Content.ReadFromJsonAsync<JsonElement>();
        Assert.IsTrue(problem.GetProperty("pflichtangaben").EnumerateArray().Any(befund => befund.GetProperty("code").GetString() == "Leistungszeitraum"), problem.ToString());
        Assert.IsTrue(problem.GetProperty("errors").TryGetProperty("leistungBis", out _), problem.ToString());
        Assert.AreEqual(HttpStatusCode.OK, limit.StatusCode, "The limit is for the person to confirm when issuing, not a reason to hide the preview.");
        Assert.AreEqual(HttpStatusCode.BadRequest, future.StatusCode, "Issuing would refuse a day in the future too.");
        Assert.AreEqual(HttpStatusCode.Unauthorized, ohneSitzung.StatusCode);
    }

    /// <summary>What a preview must not change: Belege, Buchungen and entries of the change log of the Mandant.</summary>
    private static async Task<(int Belege, int Buchungen, int Protokoll)> StandAsync(Books books)
    {
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        return (
            await context.Set<Domain.Buchhaltung.Beleg>().CountAsync(beleg => beleg.MandantId == books.MandantId),
            await context.Set<Domain.Buchhaltung.Buchung>().CountAsync(buchung => buchung.MandantId == books.MandantId),
            await context.AuditEntries.CountAsync(entry => entry.MandantId == books.MandantId));
    }

    /// <summary>The words of a PDF, and apart from them the letters of the large preview mark on each page.</summary>
    private static (List<string> Woerter, List<string> Marken) PdfWords(byte[] pdf)
    {
        static bool Marke(UglyToad.PdfPig.Content.Letter letter) => letter.PointSize > 40;
        using var document = PdfDocument.Open(pdf);
        var seiten = document.GetPages().ToList();
        return (
            [.. seiten.SelectMany(page => page.GetWords().Where(word => !word.Letters.Any(Marke)).Select(word => word.Text))],
            [.. seiten.Select(page => string.Concat(page.Letters.Where(Marke).Select(letter => letter.Value)))]);
    }

    // --- The one-time correction of the first invoice (migration RemoveMistakenlyIssuedRechnung) ------------------------------

    [TestMethod]
    [DataRow(true, DisplayName = "inside the transaction of a migration")]
    [DataRow(false, DisplayName = "on its own")]
    public async Task MistakenlyIssuedRechnung_IsRemovedAsAWhole_AndItsNumberIsGivenAgain(bool inTransaction)
    {
        using var books = await NewBooksAsync();
        var fall = await FallAsync(books, "PV-Dach Musterhof", 20_000m, 3m);
        var fallId = fall.GetProperty("id").GetGuid();
        var rechnung = await AusstellenAsync(books, await EntwurfAsync(books, fallId));
        var id = rechnung.GetProperty("id").GetGuid();
        Assert.AreEqual("2026-001", rechnung.GetProperty("nummer").GetString());
        var vorher = await StandAsync(books);
        Assert.AreEqual((1, 1), (vorher.Belege, vorher.Buchungen));

        await RemoveAsync(books.MandantId, id, "2026-001", inTransaction);

        // Gone as a whole: invoice, Buchung and the entry of its PDF; the change log keeps what it had.
        using var weg = await books.Client.GetAsync($"{books.Rechnungen}/{id}");
        Assert.AreEqual(HttpStatusCode.NotFound, weg.StatusCode);
        Assert.AreEqual(0, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}?jahr=2026")).GetArrayLength());
        Assert.AreEqual((0, 0, vorher.Protokoll), await StandAsync(books));
        Assert.AreEqual(0m, (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/offen")).GetProperty("summe").GetDecimal());

        // The case is open again and the next invoice gets the number that was free again.
        var fallJetzt = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Faelle}/{fallId}");
        Assert.AreEqual(("AuftragErteilt", true), (fallJetzt.GetProperty("status").GetString(), fallJetzt.GetProperty("abrechenbar").GetBoolean()));
        var entwurf = await EntwurfAsync(books, fallId);
        Assert.AreEqual(0, entwurf.GetProperty("pflichtangaben").GetArrayLength(), entwurf.ToString());
        var neu = await AusstellenAsync(books, entwurf);
        Assert.AreEqual(("2026-001", "Ausgestellt"), (neu.GetProperty("nummer").GetString(), neu.GetProperty("status").GetString()));
        Assert.AreNotEqual(id, neu.GetProperty("id").GetGuid());
        Assert.Contains("Rechnung 2026-001", await PdfTextAsync(books, neu.GetProperty("id").GetGuid()));
    }

    [TestMethod]
    public async Task MistakenlyIssuedRechnung_StaysWhenAnythingIsNotAsExpected()
    {
        // Paid: the money is in the books.
        using var bezahlt = await NewBooksAsync();
        var paid = await AusstellenAsync(bezahlt, await EntwurfFreiAsync(bezahlt, 300m));
        await PutOkAsync(bezahlt.Client, $"{bezahlt.Rechnungen}/{paid.GetProperty("id").GetGuid()}/zahlung", new { bezahltAm = "2026-12-15", zahlungsweg = "Bank", version = paid.GetProperty("version").GetInt32() });
        await RemoveAsync(bezahlt.MandantId, paid.GetProperty("id").GetGuid(), "2026-001", inTransaction: true);

        // Not the last number of its year: removing it would leave a gap.
        using var zwei = await NewBooksAsync("Zweite Vermittlung");
        var erste = await AusstellenAsync(zwei, await EntwurfFreiAsync(zwei, 300m));
        await AusstellenAsync(zwei, await EntwurfFreiAsync(zwei, 200m));
        await RemoveAsync(zwei.MandantId, erste.GetProperty("id").GetGuid(), "2026-001", inTransaction: true);

        // Another number than expected, and the invoice of another Mandant.
        using var eine = await NewBooksAsync("Dritte Vermittlung");
        var einzige = await AusstellenAsync(eine, await EntwurfFreiAsync(eine, 300m));
        await RemoveAsync(eine.MandantId, einzige.GetProperty("id").GetGuid(), "2026-002", inTransaction: false);
        await RemoveAsync(zwei.MandantId, einzige.GetProperty("id").GetGuid(), "2026-001", inTransaction: false);

        foreach (var (books, rechnung, status) in new[] { (bezahlt, paid, "Bezahlt"), (zwei, erste, "Ausgestellt"), (eine, einzige, "Ausgestellt") })
        {
            var jetzt = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Rechnungen}/{rechnung.GetProperty("id").GetGuid()}");
            Assert.AreEqual(("2026-001", status), (jetzt.GetProperty("nummer").GetString(), jetzt.GetProperty("status").GetString()));
            Assert.IsTrue(jetzt.GetProperty("hatPdf").GetBoolean());
            using var buchung = await books.Client.GetAsync($"{books.Path}/buchungen/{jetzt.GetProperty("buchungId").GetGuid()}");
            Assert.AreEqual(HttpStatusCode.OK, buchung.StatusCode);
        }
    }

    /// <summary>Runs the statement of the migration against one invoice, as the migrator does (in a transaction) or on its own.</summary>
    private static async Task RemoveAsync(Guid mandantId, Guid rechnungId, string nummer, bool inTransaction)
    {
        var sql = Infrastructure.Persistence.Migrations.MistakenlyIssuedRechnung.RemoveSql(mandantId, rechnungId, nummer);
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);
        if (!inTransaction)
        {
            await context.Database.ExecuteSqlRawAsync(sql);
            return;
        }

        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync(sql);
        await transaction.CommitAsync();
    }

    // --- Mandantentrennung --------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task OtherMandant_ReachesNoInvoiceNoCaseAndNoSettings()
    {
        using var books = await NewBooksAsync();
        using var fremd = await NewBooksAsync("Fremde Vermittlung");
        var fall = (await FallAsync(books, "PV-Anlage Geheim", 10_000m, 2m)).GetProperty("id").GetGuid();
        var rechnung = await AusstellenAsync(books, await EntwurfAsync(books, fall));
        var id = rechnung.GetProperty("id").GetGuid();

        // Through the other Mandant's addresses: as if it did not exist.
        foreach (var path in new[] { $"{fremd.Rechnungen}/{id}", $"{fremd.Rechnungen}/{id}/pdf", $"{fremd.Faelle}/{fall}" })
        {
            using var response = await fremd.Client.GetAsync(path);
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, path);
        }

        using var zahlung = await fremd.Client.PutAsJsonAsync($"{fremd.Rechnungen}/{id}/zahlung", new { bezahltAm = "2026-12-15", version = 1 });
        using var storno = await fremd.Client.PostAsJsonAsync($"{fremd.Rechnungen}/{id}/storno", new { version = 1 });
        using var fremderFall = await fremd.Client.PostAsJsonAsync(fremd.Rechnungen, new { geschaeftspartnerId = fremd.Anlagenbau, positionen = new[] { new { vermittlungsfallId = fall } } });
        using var fremderKunde = await fremd.Client.PostAsJsonAsync(fremd.Rechnungen, new { geschaeftspartnerId = books.Anlagenbau });
        using var fremdeGutschrift = await fremd.Client.PutAsJsonAsync($"{fremd.Faelle}/gutschrift", new { buchungId = rechnung.GetProperty("buchungId").GetGuid(), fallIds = new[] { fall } });
        Assert.AreEqual(HttpStatusCode.NotFound, zahlung.StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, storno.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, fremderFall.StatusCode);
        StringAssert.Contains(await fremderFall.Content.ReadAsStringAsync(), "positionen.0.vermittlungsfallId");
        Assert.AreEqual(HttpStatusCode.BadRequest, fremderKunde.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, fremdeGutschrift.StatusCode);
        Assert.AreEqual(0, (await fremd.Client.GetFromJsonAsync<JsonElement>(fremd.Faelle)).GetArrayLength());

        // Through the own addresses of a Mandant one is not assigned to: 404, also for an administrator.
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            foreach (var path in new[] { $"{books.Rechnungen}?jahr=2026", $"{books.Rechnungen}/{id}", $"{books.Faelle}", $"{books.Path}/stammdaten/rechnungen", $"{books.Rechnungen}/offen" })
            {
                using var response = await admin.GetAsync(path);
                Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, path);
            }
        }

        using var abgemeldet = s_factory.CreateWebClient();
        using var ohneSitzung = await abgemeldet.GetAsync($"{books.Rechnungen}/{id}");
        Assert.AreEqual(HttpStatusCode.Unauthorized, ohneSitzung.StatusCode);
    }

    // --- The books ----------------------------------------------------------------------------------------------------------

    private static readonly AusstellerDaten Aussteller = new("Bernd Beispiel", "Einzelunternehmen", "Musterweg 1", "4000", "Musterdorf", "00 000/0099", null);

    private sealed record AusstellerDaten(string OfficialName, string LegalForm, string Street, string PostalCode, string City, string Steuernummer, string? Uid);

    private static async Task<Books> NewBooksAsync(string name = "Beispiel Vermittlung", bool regelbesteuerung = false)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        HttpClient client;
        AppUser user;
        Guid mandantId;
        using (admin)
        {
            (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Einzelunternehmen" });
            mandantId = (await create.Content.ReadFromJsonAsync<MandantRow>())!.Id;
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds = new[] { user.Id } });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
        }

        var path = $"/api/mandanten/{mandantId}";
        await PutOkAsync(client, $"{path}/stammdaten", Aussteller);
        await CreateAsync(client, $"{path}/steuerprofile", regelbesteuerung
            ? new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Regelbesteuerung", verzichtAufKleinunternehmerbefreiung = true, uvaZeitraum = "Quartal" }
            : new { validFrom = "2026-01-01", gewinnermittlung = "EinnahmenAusgabenRechnung", umsatzsteuer = "Kleinunternehmer", verzichtAufKleinunternehmerbefreiung = false, uvaZeitraum = "Keiner" });
        var konto = await CreateAsync(client, $"{path}/bankkonten", new { label = "Privatkonto", iban = "AT61 1904 3002 3457 3201", accountHolder = "Bernd Beispiel", isActive = true });
        var provision = await CreateAsync(client, $"{path}/kategorien", new { name = "Provision", kind = "Einnahme", isActive = true, auswertungszeilen = new[] { new { jahr = 2026, zeile = "Erloese" } } });
        var anlagenbau = await CreateAsync(client, $"{path}/geschaeftspartner", new
        {
            name = "Anlagenbau Muster GmbH",
            uid = "ATU11223344",
            addressAddition = "z. Hd. Buchhaltung",
            street = "Industriestraße 3",
            postalCode = "4600",
            city = "Wels",
            country = "AT",
            isCustomer = true,
            defaultKategorieId = provision.Id,
        });
        await PutOkAsync(client, $"{path}/stammdaten/rechnungen", new { kategorieId = provision.Id, bankkontoId = konto.Id });
        return new Books(client, mandantId, path, anlagenbau.Id, provision.Id, konto.Id, user);
    }

    private static async Task<JsonElement> FallAsync(Books books, string bezeichnung, decimal summe, decimal satz)
    {
        var nummer = $"AB-{(int)(summe / 100):D3}";
        var endkunde = bezeichnung == "PV-Dach Musterhof" ? "Erika Muster" : "Paula Probe";
        var ort = bezeichnung == "PV-Dach Musterhof" ? "Musterhof" : "Musterau";
        return await PostOkAsync(books.Client, books.Faelle, new
        {
            bezeichnung,
            endkunde,
            endkundeOrt = ort,
            auftraggeberId = books.Anlagenbau,
            auftragsnummer = bezeichnung == "PV-Dach Musterhof" ? "AB-118" : nummer,
            auftragsdatum = "2026-11-10",
            auftragssumme = summe,
            provisionssatzProzent = satz,
            stand = "AuftragErteilt",
        });
    }

    private static Task<JsonElement> EntwurfAsync(Books books, params Guid[] faelle) =>
        PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungVon = "2026-11-01",
            leistungBis = "2026-11-30",
            betreff = "Vermittlungsprovision November 2026",
            positionen = faelle.Select(fall => new { vermittlungsfallId = fall }).ToArray(),
        });

    private static Task<JsonElement> EntwurfFreiAsync(Books books, decimal betrag) =>
        PostOkAsync(books.Client, books.Rechnungen, new
        {
            geschaeftspartnerId = books.Anlagenbau,
            leistungBis = "2026-11-30",
            positionen = new[] { new { bezeichnung = "Beratungspauschale", menge = 1m, einzelpreis = betrag } },
        });

    private static Task<JsonElement> AusstellenAsync(Books books, JsonElement entwurf, string? datum = null) =>
        PostOkAsync(books.Client, $"{books.Rechnungen}/{entwurf.GetProperty("id").GetGuid()}/ausstellen", new { rechnungsdatum = datum, version = entwurf.GetProperty("version").GetInt32() });

    private static async Task<Guid> UploadPdfAsync(Books books)
    {
        using var content = new MultipartFormDataContent();
        using var file = new ByteArrayContent(TestFiles.Pdf());
        content.Add(file, "file", "rechnung-2026-007.pdf");
        using var response = await books.Client.PostAsync($"{books.Path}/belege", content);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("beleg").GetProperty("id").GetGuid();
    }

    private static async Task<string> PdfTextAsync(Books books, Guid rechnungId)
    {
        var bytes = await books.Client.GetByteArrayAsync($"{books.Rechnungen}/{rechnungId}/pdf");
        using var document = PdfDocument.Open(bytes);
        return string.Join(' ', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }

    private static async Task<Stored> CreateAsync(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Stored>())!;
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PutOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PutAsJsonAsync(path, body);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
