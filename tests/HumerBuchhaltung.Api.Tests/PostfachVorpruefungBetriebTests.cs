using System.Net.Http.Json;
using System.Text.Json;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The pre-check „Beleg oder nicht“ as the application wires it: in demo mode the stand-in answers by its registered demo
/// answer, through the metered model, and the tokens count in the cheap tier – apart from the chat.
/// </summary>
[TestClass]
public sealed class PostfachVorpruefungBetriebTests
{
    private static byte[] Pdf(params string[] zeilen) =>
        DemoBelegDocuments.Pdf([.. zeilen.Select((zeile, index) => new DemoBelegDocuments.PdfLine(56, 780 - (index * 16), 11, zeile))], []);

    [TestMethod]
    public async Task DemoMode_ThePreCheckAsksTheStandIn_ThroughTheMeteredModel_InTheCheapTier()
    {
        await using var factory = ApiFactory.Demo();
        await factory.InitializeAsync();
        using var demo = factory.CreateWebClient();
        var mandantId = (await demo.GetFromJsonAsync<JsonElement[]>("/api/mandanten"))!
            .Single(entry => entry.GetProperty("name").GetString() == "Sonnenstrom Muster GesbR").GetProperty("id").GetGuid();
        var assistent = $"/api/mandanten/{mandantId}/assistent";
        var vorher = (await demo.GetFromJsonAsync<JsonElement>(assistent)).GetProperty("verbrauch");

        var andere = new PostfachFirma(Guid.NewGuid(), "Bernd Beispiel Vermittlung", "Einzelunternehmen", ["Bernd Beispiel Vermittlung"]);
        PostfachVorpruefungErgebnis agb, rechnung;
        PostfachBeurteilung zugeordnet;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
            var pruefung = scope.ServiceProvider.GetRequiredService<PostfachVorpruefung>();
            using var agbDatei = new MemoryStream(Pdf("Allgemeine Geschäftsbedingungen der Musterhandel Beispiel GmbH (erfunden)", "1. Geltungsbereich"));
            using var rechnungDatei = new MemoryStream(Pdf("Musterhandel Beispiel GmbH (erfunden)", "Rechnung Nr. 2026-0042", "Summe brutto 120,00 EUR"));
            using var zugeordneteDatei = new MemoryStream(Pdf("Musterhandel Beispiel GmbH (erfunden)", "Rechnung Nr. 2026-0043", "an Sonnenstrom Muster GesbR", "Summe brutto 80,00 EUR"));
            agb = await pruefung.PruefenAsync(new PostfachVorpruefungDatei("Rechnung und AGB", "rechnung@beispiel.example", "agb.pdf", "application/pdf", agbDatei), CancellationToken.None);
            rechnung = await pruefung.PruefenAsync(new PostfachVorpruefungDatei("Rechnung und AGB", "rechnung@beispiel.example", "rechnung.pdf", "application/pdf", rechnungDatei), CancellationToken.None);
            zugeordnet = await pruefung.BeurteilenAsync(
                new PostfachVorpruefungDatei("Rechnung", "rechnung@beispiel.example", "rechnung.pdf", "application/pdf", zugeordneteDatei),
                [new PostfachFirma(mandantId, "Sonnenstrom Muster GesbR", "PV-Anlage", ["Sonnenstrom Muster GesbR"]), andere],
                ohneTextFragen: true,
                CancellationToken.None);
        }

        var nachher = (await demo.GetFromJsonAsync<JsonElement>(assistent)).GetProperty("verbrauch");

        Assert.AreEqual(new PostfachVorpruefungErgebnis(true, PostfachBelegArt.Agb), agb, "The demo answer holds the terms and conditions back.");
        Assert.AreEqual(new PostfachVorpruefungErgebnis(false, PostfachBelegArt.Rechnung), rechnung);
        Assert.AreEqual(new PostfachBeurteilung(true, PostfachBelegUrteil.Ja, PostfachBelegArt.Rechnung, mandantId, true), zugeordnet, "Named by the stand-in, confirmed by the text.");
        Assert.IsGreaterThan(vorher.GetProperty("guenstigTokens").GetInt64(), nachher.GetProperty("guenstigTokens").GetInt64(), "Counted in the cheap tier …");
        Assert.AreEqual(vorher.GetProperty("tokens").GetInt64(), nachher.GetProperty("tokens").GetInt64(), "… not in the chat.");
        Assert.AreEqual(500_000L, nachher.GetProperty("guenstigLimit").GetInt64());

        await using var daten = StandaloneAppDbContext.Create(factory.ConnectionString);
        var zeilen = await daten.Set<AssistentVerbrauch>().IgnoreQueryFilters()
            .Where(zeile => zeile.MandantId == mandantId && zeile.Zweck == PostfachVorpruefungRegeln.SchemaName)
            .ToListAsync();
        Assert.IsGreaterThanOrEqualTo(3, zeilen.Count);
        Assert.IsTrue(zeilen.All(zeile => zeile.Stufe == ModellStufe.Guenstig));
    }
}
