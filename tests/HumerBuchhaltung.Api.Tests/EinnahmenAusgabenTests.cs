using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Meldungen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The Einnahmen-Ausgaben-Rechnung through the API (S1-6). The books are the fictitious worked year of
/// the domain tests (Domain.Tests/Auswertung/Musterjahr.cs), stored as Buchungen, Kategorien,
/// Wirtschaftsgüter and Beteiligungen, so that every amount here is the one the domain asserts, to the cent.
/// </summary>
[TestClass]
public sealed class EinnahmenAusgabenTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static ApiFactory s_factory = null!;

    private sealed record MandantRow(Guid Id, string Name);

    /// <summary>A Mandant with the books of the worked year, and a client of a person who may work in it.</summary>
    private sealed record Books(HttpClient Client, AppUser User, Guid MandantId, string Path, Dictionary<string, Guid> Ids) : IDisposable
    {
        public string Rechnung(int jahr) => $"{Path}/einnahmen-ausgaben?jahr={jahr}";

        public void Dispose() => Client.Dispose();
    }

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory();
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    private static async Task<(HttpClient Client, AppUser User, Guid MandantId)> NewMandantAsync(string name, AppUser? alsoFor = null)
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using (admin)
        {
            var (client, user) = await s_factory.SignInNewUserAsync();
            using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
            var mandant = (await create.Content.ReadFromJsonAsync<MandantRow>())!;
            var userIds = alsoFor is null ? new[] { user.Id } : [user.Id, alsoFor.Id];
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandant.Id}/users", new { userIds });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode);
            return (client, user, mandant.Id);
        }
    }

    /// <summary>The worked year of the domain tests, entered as the application stores it.</summary>
    private static async Task<Books> NewBooksAsync(string name = "Sonnenstrom Muster", AppUser? alsoFor = null)
    {
        var (client, user, mandantId) = await NewMandantAsync(name, alsoFor);
        var ids = new Dictionary<string, Guid>();
        var confirmation = new Confirmation(user.Id, new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero));
        await using var context = StandaloneAppDbContext.Create(s_factory.ConnectionString);

        T Add<T>(string key, T entity, Guid id)
            where T : class
        {
            ids[key] = id;
            context.Add(entity);
            return entity;
        }

        Kategorie Kategorie(string key, KategorieKind kind, bool wiederkehrend, params (int Jahr, string Zeile)[] zeilen)
        {
            var id = Guid.CreateVersion7();
            return Add(key, Domain.Stammdaten.Kategorie.Create(id, mandantId, new KategorieData(key, kind, true, 10, [], null, Auswertungszeilen: [.. zeilen.Select(zeile => new AuswertungszeileZuordnung(zeile.Jahr, zeile.Zeile))], RegelmaessigWiederkehrend: wiederkehrend)), id);
        }

        var wiese = Add("Musterwiese", Standort.Create(Guid.CreateVersion7(), mandantId, new StandortData("Musterwiese", null, null, null, null)), Guid.Empty);
        var haus = Add("Wohnhaus", Standort.Create(Guid.CreateVersion7(), mandantId, new StandortData("Wohnhaus", null, null, null, null)), Guid.Empty);
        var tracker = TechnischeAnlage.Create(Guid.CreateVersion7(), mandantId, new TechnischeAnlageData(wiese.Id, "PV Tracker", AnlageKind.Photovoltaik, 18.4m, null, Einspeisung.Volleinspeisung, new DateOnly(2013, 5, 14), null));
        var dach = TechnischeAnlage.Create(Guid.CreateVersion7(), mandantId, new TechnischeAnlageData(haus.Id, "PV Dach", AnlageKind.Photovoltaik, 6.6m, null, Einspeisung.Ueberschuss, new DateOnly(2024, 9, 16), null));
        Add("Tracker", tracker, tracker.Id);
        Add("Dach", dach, dach.Id);
        var partner = Add("Partner", Geschaeftspartner.Create(Guid.CreateVersion7(), mandantId, new GeschaeftspartnerData("Elektro Probe", null, null, null, "Wels", "AT", true, true, null, [], [], null, null)), Guid.Empty);

        ids["Partner"] = partner.Id;
        var einspeisung = Kategorie("Einspeisung", KategorieKind.Einnahme, true, (2025, "Erloese"), (2026, "Erloese"));
        var verkauf = Kategorie("Verkauf", KategorieKind.Einnahme, false, (2026, "UebrigeErtraege"));
        var netzkosten = Kategorie("Netzkosten", KategorieKind.Ausgabe, false, (2026, "UebrigeAufwendungen"));
        var versicherung = Kategorie("Versicherung", KategorieKind.Ausgabe, false, (2026, "VersicherungenGebuehrenZinsen"));
        var telefon = Kategorie("Telefon", KategorieKind.Ausgabe, false, (2026, "UebrigeAufwendungen"));
        var instandhaltung = Kategorie("Instandhaltung", KategorieKind.Ausgabe, false, (2025, "Instandhaltung"), (2026, "Instandhaltung"));
        var kleinmaterial = Kategorie("Kleinmaterial", KategorieKind.Ausgabe, false, (2026, "Material"));
        var fachliteratur = Kategorie("Fachliteratur", KategorieKind.Ausgabe, false, (2025, "UebrigeAufwendungen"));
        var anlagenzugang = Kategorie("Anlagenzugang", KategorieKind.Ausgabe, false);

        Buchung Record(string key, BuchungArt art, Kategorie kategorie, string steuerschluessel, decimal netto, decimal ust, DateOnly beleg, DateOnly? leistung, DateOnly? zahlung, TechnischeAnlage? anlage = null, decimal? privatanteil = null, bool vorschlag = false)
        {
            var data = new BuchungData(art, partner.Id, key, beleg, leistung, zahlung, Zahlungsweg.Bank, anlage?.Id, null, [new BuchungPositionData(key, kategorie.Id, steuerschluessel, netto, ust, netto + ust, privatanteil)]);
            var id = Guid.CreateVersion7();
            var buchung = vorschlag
                ? Buchung.Propose(id, mandantId, data, Herkunft.Email, "Postfach-Import", confirmation.At)
                : Buchung.Record(id, mandantId, data, Herkunft.Manuell, confirmation);
            return Add(key, buchung, id);
        }

        static DateOnly D(int year, int month, int day) => new(year, month, day);

        Record("GS-WIESE-H1", BuchungArt.Einnahme, einspeisung, "RC", 2_184.37m, 0m, D(2026, 7, 5), D(2026, 6, 30), D(2026, 7, 10), tracker);
        Record("GS-WIESE-H2", BuchungArt.Einnahme, einspeisung, "RC", 1_912.64m, 0m, D(2026, 12, 5), D(2026, 11, 30), D(2026, 12, 10), tracker);
        // Both December credits are assigned to the year they belong to, as a person does on the page (15-day rule).
        Record("GS-WIESE-DEZ26", BuchungArt.Einnahme, einspeisung, "RC", 98.15m, 0m, D(2027, 1, 3), D(2026, 12, 31), D(2027, 1, 5), tracker).ZuordnenEaJahr(2026);
        Record("GS-WIESE-DEZ25", BuchungArt.Einnahme, einspeisung, "RC", 87.40m, 0m, D(2026, 1, 3), D(2025, 12, 31), D(2026, 1, 5), tracker).ZuordnenEaJahr(2025);
        Record("GS-DACH", BuchungArt.Einnahme, einspeisung, "RC", 641.33m, 0m, D(2026, 12, 5), D(2026, 11, 30), D(2026, 12, 12), dach);
        Record("AR-ALTMODULE", BuchungArt.Einnahme, verkauf, "USt20", 150.00m, 30.00m, D(2026, 9, 2), null, D(2026, 9, 9), tracker);
        Record("NB-DEZ25", BuchungArt.Ausgabe, netzkosten, "VSt20", 41.20m, 8.24m, D(2025, 12, 31), D(2025, 12, 31), D(2026, 1, 5), tracker);
        Record("NB-JAN-NOV", BuchungArt.Ausgabe, netzkosten, "VSt20", 312.87m, 62.57m, D(2026, 12, 3), D(2026, 11, 30), D(2026, 12, 15), tracker);
        Record("NB-DEZ26", BuchungArt.Ausgabe, netzkosten, "VSt20", 38.90m, 7.78m, D(2026, 12, 31), D(2026, 12, 31), D(2027, 1, 5), tracker);
        Record("POLIZZE", BuchungArt.Ausgabe, versicherung, "VSt0", 486.20m, 0m, D(2026, 1, 15), null, D(2026, 2, 1));
        Record("KONTO", BuchungArt.Ausgabe, versicherung, "VSt0", 74.40m, 0m, D(2026, 12, 31), null, D(2026, 12, 31));
        Record("HANDY", BuchungArt.Ausgabe, telefon, "VSt20", 179.55m, 35.91m, D(2026, 12, 31), null, D(2026, 12, 31), privatanteil: 40m);
        Record("REPARATUR", BuchungArt.Ausgabe, instandhaltung, "VSt20", 346.50m, 69.30m, D(2026, 6, 18), D(2026, 6, 12), D(2026, 6, 30), tracker);
        var fehlersuche = Record("FEHLERSUCHE", BuchungArt.Ausgabe, instandhaltung, "VSt20", 308.00m, 61.60m, D(2025, 12, 5), D(2025, 12, 3), D(2025, 12, 10), tracker);
        Record("DACHINSPEKTION", BuchungArt.Ausgabe, instandhaltung, "VSt20", 180.00m, 36.00m, D(2026, 12, 18), D(2026, 12, 16), null, dach);
        Record("BUECHER", BuchungArt.Ausgabe, fachliteratur, "VSt10", 45.00m, 4.50m, D(2026, 3, 3), null, D(2026, 3, 3));
        var kauf = Record("WECHSELRICHTER", BuchungArt.Ausgabe, anlagenzugang, "VSt20", 2_890.00m, 578.00m, D(2026, 8, 18), null, D(2026, 8, 28), tracker);
        Record("KABELBINDER", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 24.90m, 4.98m, D(2026, 11, 6), null, D(2026, 11, 6));
        Record("SPEICHER", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 1_450.00m, 290.00m, D(2026, 10, 2), null, D(2026, 10, 9));
        Record("VORSCHLAG", BuchungArt.Ausgabe, kleinmaterial, "VSt20", 99.00m, 19.80m, D(2026, 5, 5), null, D(2026, 5, 5), vorschlag: true);
        await context.SaveChangesAsync();
        var storno = Buchung.Storno(Guid.CreateVersion7(), fehlersuche, D(2026, 1, 14), D(2026, 1, 20), "Doppelt verrechnet", confirmation);
        Add("FEHLERSUCHE-STORNO", storno, storno.Id);

        // The register: two plants taken over with the book value of their plan, the inverter bought in these books.
        WirtschaftsgutData Gut(string bezeichnung, TechnischeAnlage anlage, decimal kosten, DateOnly inbetriebnahme, int jahre, Guid? buchung = null) =>
            new(
                bezeichnung,
                anlage.Id,
                null,
                null,
                inbetriebnahme,
                kosten,
                jahre,
                buchung,
                buchung is null ? UebernahmeData.MitBuchwert(D(2025, 12, 31), Abschreibungsplan.Berechnen(new AbschreibungInput(kosten, inbetriebnahme, jahre)).ZeileIm(2025).BuchwertEnde, kosten) : null,
                null);
        foreach (var (key, data) in new[]
        {
            ("Tracker-Gut", Gut("PV-Tracker Musterwiese", tracker, 64_800.00m, D(2013, 5, 14), 20)),
            ("Dach-Gut", Gut("PV-Anlage Dach", dach, 12_390.00m, D(2024, 9, 16), 20)),
            ("Wechselrichter-Gut", Gut("Wechselrichter 15 kW", tracker, 2_890.00m, D(2026, 8, 18), 10, kauf.Id)),
        })
        {
            var gut = Wirtschaftsgut.Create(Guid.CreateVersion7(), mandantId, data);
            Add(key, gut, gut.Id);
        }

        // Named in the opposite order on purpose: the service names the Beteiligte by share, then by name.
        var bernd = Person.Create(Guid.CreateVersion7(), mandantId, new PersonData("Bernd", "Beispiel", null, null, null, null, null, null, null, null));
        var anna = Person.Create(Guid.CreateVersion7(), mandantId, new PersonData("Anna", "Muster", null, null, null, null, null, null, null, null));
        Add("Bernd", bernd, bernd.Id);
        Add("Anna", anna, anna.Id);
        context.Add(Beteiligung.Create(Guid.CreateVersion7(), mandantId, bernd.Id, D(2012, 4, 1), 50m));
        context.Add(Beteiligung.Create(Guid.CreateVersion7(), mandantId, anna.Id, D(2012, 4, 1), 50m));
        await context.SaveChangesAsync();

        return new Books(client, user, mandantId, $"/api/mandanten/{mandantId}", ids);
    }

    private static async Task<EinnahmenAusgabenView> RechnungAsync(Books books, int jahr = 2026)
    {
        using var response = await books.Client.GetAsync(books.Rechnung(jahr));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<EinnahmenAusgabenView>(Json))!;
    }

    private static EinnahmenAusgabenZeileView Zeile(EinnahmenAusgabenView rechnung, string code) => rechnung.Zeilen.Single(zeile => zeile.Code == code);

    private static string?[] Belegnummern(IEnumerable<EinnahmenAusgabenPostenView> posten) => [.. posten.Select(entry => entry.Belegnummer)];

    [TestMethod]
    public async Task Musterjahr_EveryLineAndTheResult_AreTheDomainsToTheCent()
    {
        using var books = await NewBooksAsync();

        var rechnung = await RechnungAsync(books);

        CollectionAssert.AreEqual(
            new[] { 4_836.49m, 0m, 150.00m, 1_474.90m, 38.50m, 0m, 560.60m, 0m, 4_004.00m, 461.80m },
            rechnung.Zeilen.Select(zeile => zeile.Summe).ToArray());
        CollectionAssert.AreEqual(
            new[] { "Erlöse", "Eigenverbrauch", "Übrige Erträge", "Wareneinsatz und Material", "Instandhaltung", "Reise- und Fahrtspesen", "Versicherungen, Gebühren und Zinsen", "Geringwertige Wirtschaftsgüter", "Abschreibung", "Übrige Aufwendungen" },
            rechnung.Zeilen.Select(zeile => zeile.Bezeichnung).ToArray());
        Assert.AreEqual(4_986.49m, rechnung.SummeEinnahmen);
        Assert.AreEqual(2_535.80m, rechnung.SummeAusgaben);
        Assert.AreEqual(4_004.00m, rechnung.SummeAbschreibung);
        Assert.AreEqual(-1_553.31m, rechnung.Ergebnis);
        Assert.IsFalse(rechnung.Vollstaendig, "The books on Fachliteratur have no line for 2026.");
    }

    [TestMethod]
    public async Task PositionOnAKategorieNotEntered_IsListedApartWithItsKindOfCost_AndDoesNotMakeTheStatementIncomplete()
    {
        using var books = await NewBooksAsync();
        var vorher = await RechnungAsync(books);
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            // Taken over from the records kept before: own work, which these books deliberately do not enter.
            var eigenleistung = Kategorie.Create(Guid.CreateVersion7(), books.MandantId, new KategorieData("Eigenleistung", KategorieKind.Ausgabe, true, 90, [], null, NichtAnsetzbar: true, NichtAnsetzbareKostenart: "EigeneArbeitsleistung"));
            var data = new BuchungData(BuchungArt.Ausgabe, books.Ids["Partner"], "EL-2026-03", new DateOnly(2026, 3, 14), null, new DateOnly(2026, 3, 14), Zahlungsweg.Bank, null, null, [new BuchungPositionData("Trackerwartung in Eigenleistung", eigenleistung.Id, "VSt0", 240.00m, 0m, 240.00m, null)]);
            context.AddRange(eigenleistung, Buchung.Record(Guid.CreateVersion7(), books.MandantId, data, Herkunft.Manuell, new Confirmation(books.User.Id, DateTimeOffset.UtcNow)));
            await context.SaveChangesAsync();
        }

        var rechnung = await RechnungAsync(books);

        var posten = rechnung.NichtAngesetzt.Single();
        Assert.AreEqual(("EL-2026-03", 240.00m, "Eigene Arbeitsleistung der Beteiligten"), (posten.Posten.Belegnummer, posten.Posten.Betrag, posten.Kostenart));
        Assert.HasCount(vorher.NichtZugeordnet.Count, rechnung.NichtZugeordnet, "Not entered on purpose is not missing.");
        Assert.AreEqual(vorher.Vollstaendig, rechnung.Vollstaendig);
        Assert.AreEqual(vorher.Ergebnis, rechnung.Ergebnis, "It counts nowhere.");
    }

    [TestMethod]
    public async Task Musterjahr_ItemsNameTheirBuchungAndWirtschaftsgut_AndAddUpToTheirLine()
    {
        using var books = await NewBooksAsync();

        var rechnung = await RechnungAsync(books);

        foreach (var zeile in rechnung.Zeilen)
        {
            Assert.AreEqual(zeile.Summe, zeile.Posten.Sum(posten => posten.Betrag), zeile.Code);
        }

        CollectionAssert.AreEqual(new[] { "NB-DEZ25", "NB-JAN-NOV", "HANDY" }, Belegnummern(Zeile(rechnung, "UebrigeAufwendungen").Posten));
        var handy = Zeile(rechnung, "UebrigeAufwendungen").Posten[2];
        Assert.AreEqual(books.Ids["HANDY"], handy.BuchungId);
        Assert.AreEqual((179.55m, 40m, 107.73m), (handy.Netto, handy.PrivatanteilProzent!.Value, handy.Betrag));
        Assert.AreEqual("Elektro Probe", handy.Partner);
        Assert.AreEqual("Telefon", handy.Kategorie);

        var storno = Zeile(rechnung, "Instandhaltung").Posten.Single(posten => posten.Storno);
        Assert.AreEqual((books.Ids["FEHLERSUCHE-STORNO"], -308.00m, new DateOnly(2026, 1, 20)), (storno.BuchungId!.Value, storno.Betrag, storno.Datum!.Value));

        var afa = Zeile(rechnung, "Abschreibung").Posten;
        CollectionAssert.AreEquivalent(
            new[] { (books.Ids["Tracker-Gut"], 3_240.00m), (books.Ids["Dach-Gut"], 619.50m), (books.Ids["Wechselrichter-Gut"], 144.50m) },
            afa.Select(posten => (posten.WirtschaftsgutId!.Value, posten.Betrag)).ToArray());
        Assert.IsTrue(afa.All(posten => posten.Quelle == PostenQuelle.Abschreibung && posten.BuchungId is null));

        var dezember = Zeile(rechnung, "Erloese").Posten.Single(posten => posten.Belegnummer == "GS-WIESE-DEZ26");
        CollectionAssert.AreEqual(new[] { PostenHinweis.FuenfzehnTageRegel }, dezember.Hinweise.ToArray());
        Assert.AreEqual("PV Tracker, Musterwiese", dezember.Anlage);
    }

    [TestMethod]
    public async Task Musterjahr_LeftOut_IsNamedWithItsReason()
    {
        using var books = await NewBooksAsync();

        var rechnung = await RechnungAsync(books);

        var buecher = rechnung.NichtZugeordnet.Single();
        Assert.AreEqual(("BUECHER", NichtZugeordnetGrund.KeineZeile, 45.00m), (buecher.Posten.Belegnummer, buecher.Grund, buecher.Posten.Betrag));
        var kauf = rechnung.Anlagenzugaenge.Single();
        Assert.AreEqual((books.Ids["WECHSELRICHTER"], books.Ids["Wechselrichter-Gut"], 2_890.00m), (kauf.BuchungId!.Value, kauf.WirtschaftsgutId!.Value, kauf.Betrag));
        CollectionAssert.AreEqual(new[] { "DACHINSPEKTION", "NB-DEZ26" }, Belegnummern(rechnung.NichtBezahlt));
        CollectionAssert.AreEqual(new[] { "VORSCHLAG" }, Belegnummern(rechnung.Vorschlaege));
    }

    [TestMethod]
    public async Task Musterjahr_ResultPerPlant_AndTheSharesOfTheBeteiligten()
    {
        using var books = await NewBooksAsync();

        var rechnung = await RechnungAsync(books);

        CollectionAssert.AreEqual(
            new[] { new AnlagenErgebnisView(books.Ids["Tracker"], "PV Tracker, Musterwiese", 4_345.16m, 392.57m, 3_384.50m, 568.09m), new AnlagenErgebnisView(books.Ids["Dach"], "PV Dach, Wohnhaus", 641.33m, 0m, 619.50m, 21.83m), new AnlagenErgebnisView(null, null, 0m, 2_143.23m, 0m, -2_143.23m) },
            rechnung.NachAnlage.ToArray());
        CollectionAssert.AreEqual(
            new[] { new GewinnanteilView(books.Ids["Anna"], "Anna Muster", -776.66m, 0m, -776.66m), new GewinnanteilView(books.Ids["Bernd"], "Bernd Beispiel", -776.65m, 0m, -776.65m) },
            rechnung.Verteilung.Anteile.ToArray(),
            "50 : 50 of a loss; by name on the tie, so Anna gets the odd cent.");
        Assert.AreEqual(new GrundfreibetragRegel(15m, 33_000m), rechnung.Verteilung.Grundfreibetrag);
        Assert.AreEqual(new GrundfreibetragView(15m, 33_000m, 0m, 0m), rechnung.Grundfreibetrag, "No Grundfreibetrag for a loss.");
        Assert.AreEqual(rechnung.Ergebnis, rechnung.ErgebnisNachGrundfreibetrag);
        Assert.AreEqual((365, 365, false), (rechnung.Verteilung.TageImJahr, rechnung.Verteilung.TageVerteilt, rechnung.Verteilung.Unterjaehrig));
    }

    [TestMethod]
    public async Task StornoOfTheYearBefore_CountsThere_AndAYearWithoutRuleSetOrWithoutYear_IsAClearError()
    {
        using var books = await NewBooksAsync();

        var rechnung2025 = await RechnungAsync(books, 2025);
        var ohne = HumerBuchhaltung.Domain.Regelwerk.Regelwerke.ErstesJahrOhne;
        using var ohneRegelwerk = await books.Client.GetAsync(books.Rechnung(ohne));
        using var ohneJahr = await books.Client.GetAsync($"{books.Path}/einnahmen-ausgaben");
        using var unsinnig = await books.Client.GetAsync(books.Rechnung(1999));

        Assert.AreEqual(308.00m, Zeile(rechnung2025, "Instandhaltung").Summe);
        Assert.AreEqual(87.40m, Zeile(rechnung2025, "Erloese").Summe);
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, ohneRegelwerk.StatusCode);
        Assert.Contains($"{ohne}", (await ohneRegelwerk.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail!);
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneJahr.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, unsinnig.StatusCode);
    }

    [TestMethod]
    public async Task Rechnung_OfAnotherMandant_IsNotFound_EvenForAUserOfBoth()
    {
        using var first = await NewBooksAsync("Mandant mit Buchungen");
        var (second, _, secondId) = await NewMandantAsync("Mandant ohne Buchungen", alsoFor: first.User);
        using var _ = second;
        var (stranger, _, _) = await NewMandantAsync("Fremder Mandant");
        using var __ = stranger;

        using var foreign = await stranger.GetAsync(first.Rechnung(2026));
        var inSecond = await first.Client.GetFromJsonAsync<EinnahmenAusgabenView>($"/api/mandanten/{secondId}/einnahmen-ausgaben?jahr=2026", Json);

        Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.AreEqual(0m, inSecond!.Ergebnis, "The other Mandant of the same user shows only its own, empty books.");
        Assert.IsTrue(inSecond.Zeilen.All(zeile => zeile.Posten.Count == 0));
        Assert.IsEmpty(inSecond.NichtBezahlt);
        Assert.IsEmpty(inSecond.Verteilung.Anteile);
    }

    [TestMethod]
    public async Task Rechnung_IsClosedToAdministratorsWithoutAccess_ToPasswordOnlySessions_AndWithoutSession()
    {
        using var books = await NewBooksAsync();
        var (adminClient, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var admin = adminClient;
        using var anonymous = s_factory.CreateWebClient();
        var email = ApiFactory.NewEmail();
        await s_factory.CreateUserAsync(email, ApiFactory.GoodPassword);
        using var passwordOnly = s_factory.CreateWebClient();
        using var login = await ApiFactory.LoginAsync(passwordOnly, email, ApiFactory.GoodPassword);

        using var asAdmin = await admin.GetAsync(books.Rechnung(2026));
        using var withoutSecondFactor = await passwordOnly.GetAsync(books.Rechnung(2026));
        using var withoutSession = await anonymous.GetAsync(books.Rechnung(2026));

        Assert.AreEqual(HttpStatusCode.NotFound, asAdmin.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, withoutSecondFactor.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
    }

    private static async Task<int> VersionAsync(Books books, string key) =>
        (await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{books.Ids[key]}")).GetProperty("version").GetInt32();

    private static Task<HttpResponseMessage> SetEaJahrAsync(Books books, string key, int? jahr, int version) =>
        books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{books.Ids[key]}/ea-jahr", new { jahr, version });

    [TestMethod]
    public async Task Jahreswechsel_ARecurringPayment_IsAssignedOnPurpose_AndTakenBack()
    {
        // Arrange: the December credit of 2025, paid on 5 January 2026, starts assigned to 2025.
        using var books = await NewBooksAsync();
        var vorher = await RechnungAsync(books);

        // Act: back to the year of payment, then once more to 2025.
        using var zurueck = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", null, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var nachher2026 = await RechnungAsync(books);
        var nachher2025 = await RechnungAsync(books, 2025);
        using var stale = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", 2025, 1);
        using var wieder = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", 2025, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var wieder2026 = await RechnungAsync(books);

        // Assert
        Assert.AreEqual(HttpStatusCode.OK, zurueck.StatusCode, await zurueck.Content.ReadAsStringAsync());
        var kandidat = vorher.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ25"]);
        Assert.AreEqual((2026, 2025, true, 87.40m), (kandidat.Zahlungsjahr, kandidat.Zieljahr, kandidat.Zugeordnet, kandidat.Betrag));
        Assert.AreEqual(4_836.49m + 87.40m, Zeile(nachher2026, "Erloese").Summe, "Back in the year of payment.");
        Assert.AreEqual(0m, Zeile(nachher2025, "Erloese").Summe);
        Assert.IsFalse(nachher2026.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ25"]).Zugeordnet);
        Assert.AreEqual(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, wieder.StatusCode);
        Assert.AreEqual(4_836.49m, Zeile(wieder2026, "Erloese").Summe);

        var log = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/audit?take=200");
        Assert.IsTrue(
            log.GetProperty("entries").EnumerateArray().Count(entry => entry.GetProperty("entityType").GetString() == nameof(Buchung) && entry.GetProperty("action").GetString() == "Changed") >= 2,
            "Every assignment is in the change log.");
    }

    [TestMethod]
    public async Task Jahreswechsel_NotRecurring_OrOutsideTheWindow_IsRefused()
    {
        using var books = await NewBooksAsync();

        using var netz = await SetEaJahrAsync(books, "NB-DEZ25", 2025, await VersionAsync(books, "NB-DEZ25"));
        using var falschesJahr = await SetEaJahrAsync(books, "GS-WIESE-H1", 2025, await VersionAsync(books, "GS-WIESE-H1"));
        using var ohneVersion = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}/ea-jahr", new { jahr = 2025 });

        Assert.AreEqual(HttpStatusCode.BadRequest, netz.StatusCode, "The grid invoices are not marked regelmäßig wiederkehrend.");
        Assert.Contains("2025", (await netz.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["jahr"][0]);
        Assert.AreEqual(HttpStatusCode.BadRequest, falschesJahr.StatusCode, "Paid in July: no turn of the year near.");
        Assert.AreEqual(HttpStatusCode.BadRequest, ohneVersion.StatusCode);
    }

    [TestMethod]
    public async Task Jahreswechsel_OfAReportedBuchung_IsPossible_OfAFestgeschriebenenNot()
    {
        // Arrange: the credit of December 2025 is part of a reported first quarter.
        using var books = await NewBooksAsync();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var meldung = UvaMeldung.Create(
                Guid.CreateVersion7(), books.MandantId, 2026, MeldezeitraumArt.Quartal, 1, new DateOnly(2026, 5, 12),
                [new("000", 87.40m), new("095", 0m)], 0m, "Regelwerk 2026", new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
            context.Add(meldung);
            var gemeldet = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == books.Ids["GS-WIESE-DEZ25"] && buchung.MandantId == books.MandantId);
            gemeldet.MarkGemeldet(meldung.Id);
            await context.SaveChangesAsync();
        }

        // Act: the reported one; then the one of December 2026 is festgeschrieben with the declaration of 2026, and asked.
        using var reported = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", null, await VersionAsync(books, "GS-WIESE-DEZ25"));
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fest = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == books.Ids["GS-WIESE-DEZ26"] && buchung.MandantId == books.MandantId);
            fest.Festschreiben();
            await context.SaveChangesAsync();
        }

        using var festgeschrieben = await SetEaJahrAsync(books, "GS-WIESE-DEZ26", null, await VersionAsync(books, "GS-WIESE-DEZ26"));
        var rechnung = await RechnungAsync(books);

        // Assert: the E/A is no part of the UVA report; the year closed with the declaration is.
        Assert.AreEqual(HttpStatusCode.OK, reported.StatusCode, await reported.Content.ReadAsStringAsync());
        Assert.AreEqual("Gemeldet", (await reported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.AreEqual(HttpStatusCode.Conflict, festgeschrieben.StatusCode);
        Assert.IsFalse(rechnung.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ26"]).Aenderbar);
    }

    [TestMethod]
    public async Task Jahreswechsel_OfAnotherMandant_IsNotFound()
    {
        using var books = await NewBooksAsync();
        var (stranger, _, _) = await NewMandantAsync("Fremder Mandant");
        using var _ = stranger;

        using var foreign = await stranger.PutAsJsonAsync($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}/ea-jahr", new { jahr = (int?)null, version = 1 });

        Assert.AreEqual(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [TestMethod]
    public async Task Jahreswechsel_StornoOfAnAssignedBuchung_CountsInTheYearOfItsOwnPayment_TheOriginalStaysInItsYear()
    {
        // Arrange: the December credit of 2025 (paid 5.1.2026) is assigned to 2025; it is cancelled in February 2026.
        using var books = await NewBooksAsync();
        using var storno = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}/storno", new { datum = "2026-02-10", begruendung = "Doppelt erhalten" });
        Assert.AreEqual(HttpStatusCode.OK, storno.StatusCode, await storno.Content.ReadAsStringAsync());

        // Act
        var rechnung2025 = await RechnungAsync(books, 2025);
        var rechnung2026 = await RechnungAsync(books);

        // Assert: +87,40 in 2025 by the assignment, −87,40 in 2026 by the Storno's payment.
        Assert.AreEqual(87.40m, Zeile(rechnung2025, "Erloese").Summe);
        Assert.AreEqual(4_836.49m - 87.40m, Zeile(rechnung2026, "Erloese").Summe);
        Assert.IsFalse(rechnung2026.Jahreswechsel.Any(posten => posten.Text.Contains("Storno", StringComparison.Ordinal)), "A Storno is no candidate.");
    }

    [TestMethod]
    public async Task Jahreswechsel_OfAnOriginalWithAStorno_MovesOnlyTheOriginal_BothYearsStayInBalance()
    {
        // Arrange: the December credit of 2025 (paid 5.1.2026, assigned to 2025) is cancelled on 10.2.2026.
        using var books = await NewBooksAsync();
        using var storno = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}/storno", new { datum = "2026-02-10", begruendung = "Doppelt erhalten" });
        Assert.AreEqual(HttpStatusCode.OK, storno.StatusCode, await storno.Content.ReadAsStringAsync());

        // Act: the original goes back to the year of its payment, then to 2025 again.
        using var zurueck = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", null, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var zurueck2025 = await RechnungAsync(books, 2025);
        var zurueck2026 = await RechnungAsync(books);
        using var wieder = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", 2025, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var wieder2025 = await RechnungAsync(books, 2025);
        var wieder2026 = await RechnungAsync(books);

        // Assert: the Storno stays in the year of its own payment; the original counts where it is assigned.
        Assert.AreEqual((HttpStatusCode.OK, HttpStatusCode.OK), (zurueck.StatusCode, wieder.StatusCode));
        Assert.AreEqual(0m, Zeile(zurueck2025, "Erloese").Summe);
        Assert.AreEqual(4_836.49m, Zeile(zurueck2026, "Erloese").Summe, "+87,40 and −87,40 both in 2026.");
        Assert.AreEqual(87.40m, Zeile(wieder2025, "Erloese").Summe);
        Assert.AreEqual(4_836.49m - 87.40m, Zeile(wieder2026, "Erloese").Summe);
        Assert.IsTrue(wieder2026.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ25"]).Zugeordnet);
    }

    [TestMethod]
    public async Task ClosedYear_IsTheYearAFestgeschriebeneBuchungCountsIn_AndAChangeMayNotDropAnAssignmentIntoIt()
    {
        // Arrange: the December credit of 2025 (paid 5.1.2026) is assigned to 2025; 2025 is closed by a Buchung of 2025.
        using var books = await NewBooksAsync();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fest = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == books.Ids["FEHLERSUCHE"] && buchung.MandantId == books.MandantId);
            fest.Festschreiben();
            await context.SaveChangesAsync();
        }

        // Act: paid later than 15 January it could no longer count in 2025 – the change would silently drop the assignment.
        var buchung = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}");
        var spaeter = new Dictionary<string, object?>
        {
            ["art"] = "Einnahme",
            ["geschaeftspartnerId"] = books.Ids["Partner"],
            ["belegnummer"] = "GS-WIESE-DEZ25",
            ["belegdatum"] = "2026-01-03",
            ["leistungsdatum"] = "2025-12-31",
            ["zahlungsdatum"] = "2026-01-25",
            ["zahlungsweg"] = "Bank",
            ["technischeAnlageId"] = books.Ids["Tracker"],
            ["positionen"] = new[] { new { bezeichnung = "GS-WIESE-DEZ25", kategorieId = books.Ids["Einspeisung"], steuerschluessel = "RC", netto = 87.40m, umsatzsteuer = 0m, brutto = 87.40m } },
            ["version"] = buchung.GetProperty("version").GetInt32(),
        };
        using var geaendert = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}", spaeter);
        var danach = await books.Client.GetFromJsonAsync<JsonElement>($"{books.Path}/buchungen/{books.Ids["GS-WIESE-DEZ25"]}");

        // Assert
        Assert.AreEqual(HttpStatusCode.BadRequest, geaendert.StatusCode, await geaendert.Content.ReadAsStringAsync());
        Assert.Contains("Das Jahr 2025 ist abgeschlossen", (await geaendert.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["zahlungsdatum"][0]);
        Assert.AreEqual((2025, "2026-01-05"), (danach.GetProperty("eaJahr").GetInt32(), danach.GetProperty("zahlungsdatum").GetString()), "Nothing changed.");
    }

    [TestMethod]
    public async Task ClosedYear_AJanuaryPaymentAssignedToTheOldYear_ClosesTheOldYear_NotTheNewOne()
    {
        // Arrange: the December credit of 2026, paid 5.1.2027 and assigned to 2026, is festgeschrieben with the declaration of 2026.
        using var books = await NewBooksAsync();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fest = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == books.Ids["GS-WIESE-DEZ26"] && buchung.MandantId == books.MandantId);
            fest.Festschreiben();
            await context.SaveChangesAsync();
        }

        // Act: the December credit of 2025 is paid in 2026; moving it changes 2026.
        using var zurueck = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", null, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var rechnung2025 = await RechnungAsync(books, 2025);

        // Assert
        Assert.AreEqual(HttpStatusCode.BadRequest, zurueck.StatusCode);
        Assert.Contains("Das Jahr 2026 ist abgeschlossen", (await zurueck.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["jahr"][0]);
        Assert.IsFalse(rechnung2025.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ25"]).Aenderbar);
    }

    [TestMethod]
    public async Task Jahreswechsel_IntoAYearWithoutRuleSet_IsRefusedWithASentence()
    {
        // Arrange: a recurring credit for December 2024, paid on 8 January 2025 – 2024 has no rule set.
        using var books = await NewBooksAsync();
        Guid id;
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var data = new BuchungData(BuchungArt.Einnahme, books.Ids["Partner"], "GS-WIESE-DEZ24", new DateOnly(2025, 1, 3), new DateOnly(2024, 12, 31), new DateOnly(2025, 1, 8), Zahlungsweg.Bank, null, null,
                [new BuchungPositionData("Einspeisung Dezember 2024", books.Ids["Einspeisung"], "RC", 77.10m, 0m, 77.10m, null)]);
            var buchung = Buchung.Record(Guid.CreateVersion7(), books.MandantId, data, Herkunft.Manuell, new Confirmation(books.User.Id, DateTimeOffset.UtcNow));
            context.Add(buchung);
            await context.SaveChangesAsync();
            id = buchung.Id;
        }

        using var response = await books.Client.PutAsJsonAsync($"{books.Path}/buchungen/{id}/ea-jahr", new { jahr = 2024, version = 0 });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Für das Jahr 2024 gibt es kein Regelwerk", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["jahr"][0]);
    }

    [TestMethod]
    public async Task Jahreswechsel_IntoOrOutOfAClosedYear_IsRefused()
    {
        // Arrange: 2025 is closed – a Buchung paid in 2025 is festgeschrieben.
        using var books = await NewBooksAsync();
        await using (var context = StandaloneAppDbContext.Create(s_factory.ConnectionString))
        {
            var fest = await context.Set<Buchung>().IgnoreQueryFilters().SingleAsync(buchung => buchung.Id == books.Ids["FEHLERSUCHE"] && buchung.MandantId == books.MandantId);
            fest.Festschreiben();
            await context.SaveChangesAsync();
        }

        // Act: the credit of December 2025 is assigned to 2025; taking it back would change the closed year.
        using var zurueck = await SetEaJahrAsync(books, "GS-WIESE-DEZ25", null, await VersionAsync(books, "GS-WIESE-DEZ25"));
        var rechnung = await RechnungAsync(books);

        // Assert
        Assert.AreEqual(HttpStatusCode.BadRequest, zurueck.StatusCode);
        Assert.Contains("Das Jahr 2025 ist abgeschlossen", (await zurueck.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors["jahr"][0]);
        Assert.IsFalse(rechnung.Jahreswechsel.Single(posten => posten.BuchungId == books.Ids["GS-WIESE-DEZ25"]).Aenderbar);
    }

    [TestMethod]
    public async Task Jahreswechsel_OfAKategorieNoLongerMarked_StaysListedWhileAssigned()
    {
        using var books = await NewBooksAsync();
        using var aendern = await books.Client.PutAsJsonAsync($"{books.Path}/kategorien/{books.Ids["Einspeisung"]}", new { regelmaessigWiederkehrend = false });
        Assert.AreEqual(HttpStatusCode.OK, aendern.StatusCode, await aendern.Content.ReadAsStringAsync());

        var rechnung = await RechnungAsync(books);

        CollectionAssert.AreEquivalent(new[] { books.Ids["GS-WIESE-DEZ25"], books.Ids["GS-WIESE-DEZ26"] }, rechnung.Jahreswechsel.Select(posten => posten.BuchungId).ToArray(), "Both are assigned and can be taken back.");
    }

    [TestMethod]
    public async Task Grundfreibetrag_OfAProfit_IsDeducted_AndDividedByTheShares()
    {
        // Arrange: one more credit of 12.000,01 € turns the worked year into a profit of 10.446,70 €.
        using var books = await NewBooksAsync();
        using var gutschrift = await books.Client.PostAsJsonAsync($"{books.Path}/buchungen", new
        {
            art = "Einnahme",
            geschaeftspartnerId = books.Ids["Partner"],
            belegnummer = "GS-WIESE-NACHZAHLUNG",
            belegdatum = "2026-08-03",
            leistungsdatum = "2026-07-31",
            zahlungsdatum = "2026-08-10",
            zahlungsweg = "Bank",
            positionen = new[] { new { kategorieId = books.Ids["Einspeisung"], steuerschluessel = "RC", netto = 12_000.01m, umsatzsteuer = 0m, brutto = 12_000.01m } },
        });
        Assert.AreEqual(HttpStatusCode.OK, gutschrift.StatusCode, await gutschrift.Content.ReadAsStringAsync());

        // Act
        var rechnung = await RechnungAsync(books);

        // Assert: 15 % of 10.446,70 = 1.567,005, to the cent 1.567,01; Anna gets the odd cent by name on the tie.
        Assert.AreEqual(10_446.70m, rechnung.Ergebnis);
        Assert.AreEqual(new GrundfreibetragView(15m, 33_000m, 10_446.70m, 1_567.01m), rechnung.Grundfreibetrag);
        Assert.AreEqual(8_879.69m, rechnung.ErgebnisNachGrundfreibetrag);
        CollectionAssert.AreEqual(
            new[] { new GewinnanteilView(books.Ids["Anna"], "Anna Muster", 5_223.35m, 783.51m, 4_439.84m), new GewinnanteilView(books.Ids["Bernd"], "Bernd Beispiel", 5_223.35m, 783.50m, 4_439.85m) },
            rechnung.Verteilung.Anteile.ToArray());
    }
    [TestMethod]
    public async Task DemoMode_TheStatement2026OfSonnenstrom_IsCompleteAndMatchesTheAssetRegister()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var own = await demo.GetFromJsonAsync<MandantRow[]>("/api/mandanten");
        var sonnenstrom = own!.Single(mandant => mandant.Name == "Sonnenstrom Muster GesbR");

        var rechnung = (await demo.GetFromJsonAsync<EinnahmenAusgabenView>($"/api/mandanten/{sonnenstrom.Id}/einnahmen-ausgaben?jahr=2026", Json))!;
        var register = await demo.GetFromJsonAsync<JsonElement>($"/api/mandanten/{sonnenstrom.Id}/wirtschaftsgueter?jahr=2026");

        Assert.IsTrue(rechnung.Vollstaendig, string.Join(", ", rechnung.NichtZugeordnet.Select(posten => posten.Posten.Text)));
        Assert.AreEqual(register.GetProperty("summen").GetProperty("abschreibung").GetDecimal(), rechnung.SummeAbschreibung);
        Assert.AreEqual("SM-2026-1088", rechnung.Anlagenzugaenge.Single().Belegnummer, "The new inverter is depreciated, not an expense.");
        Assert.HasCount(2, rechnung.NichtBezahlt, "The last phone bill and the invoice 202601 are still open.");
        Assert.AreEqual(rechnung.SummeEinnahmen - rechnung.SummeAusgaben - rechnung.SummeAbschreibung, rechnung.Ergebnis);
        Assert.AreEqual(rechnung.Ergebnis, rechnung.Verteilung.Anteile.Sum(anteil => anteil.Betrag));
        CollectionAssert.AreEqual(new[] { "Anna Muster", "Bernd Beispiel" }, rechnung.Verteilung.Anteile.Select(anteil => anteil.Name).ToArray());
        Assert.HasCount(4, rechnung.NachAnlage, "Tracker, roof, battery and what names no plant.");
    }
}
