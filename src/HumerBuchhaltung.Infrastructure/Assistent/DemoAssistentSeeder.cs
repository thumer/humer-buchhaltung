using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Identity;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// Demo mode only: four invented threads of „Sonnenstrom Muster GesbR“, asked by two people, answered by the demo stand-in
/// with the real tools on the demo data – the Vorsteuer of a quarter, the Buchungen without Beleg, a card that proposes
/// another Kategorie and waits to be taken over, and a general question answered from an invented Unterlage with its
/// citation next to one that the Unterlagen do not cover, and advice on saving taxes from the demo data. Runs once per demo database: once the change log names a thread of the
/// Mandant, it is left alone.
/// </summary>
internal static class DemoAssistentSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";

    // The second person of the demo (Anna Muster), so that the threads show that they are shared.
    private static readonly Guid Anna = new("00000000-0000-7000-8000-00000000d3a1");

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten.Where(mandant => mandant.Name == MandantName).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
        if (mandantId is not { } id)
        {
            return;
        }

        // Seeded once: the Mandant is opened first, because without an open Mandant neither threads nor their protocol are found.
        services.GetRequiredService<MandantScope>().Open(id);
        if (await context.Set<AssistentThread>().AnyAsync(cancellationToken)
            || await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(AssistentThread), cancellationToken))
        {
            return;
        }

        var jetzt = time.GetUtcNow();
        var heute = DateOnly.FromDateTime(jetzt.UtcDateTime);
        // The metered model in front of the stand-in, so the demo shows a month's use as well.
        var lauf = new AssistentLauf(services.GetRequiredService<IAssistentModell>(), services.GetServices<IAssistentWerkzeug>(), services.GetRequiredService<IOptions<AssistentOptions>>().Value, NullLogger.Instance);

        async Task<AssistentNachricht> FrageUndAntwort(AssistentThread thread, Guid person, DateTimeOffset am, string frage, List<object> neu)
        {
            neu.Add(AssistentNachricht.Frage(Guid.CreateVersion7(), id, thread.Id, person, am, frage));
            var ergebnis = await lauf.AusfuehrenAsync(thread.Id, [new ModellText(ModellRolle.Person, frage)], false, new AssistentLaufKontext(heute), _ => Task.CompletedTask, cancellationToken);
            var antwort = AssistentNachricht.Antwort(
                Guid.CreateVersion7(), id, thread.Id, ergebnis.Art, am.AddSeconds(4), ergebnis.Text,
                JsonSerializer.Serialize(ergebnis.Verweise, AssistentLauf.Json), JsonSerializer.Serialize(ergebnis.Schritte, AssistentLauf.Json),
                "Demo-Stand-in (ohne Sprachmodell)", ergebnis.Verbrauch.Eingabe, 0, ergebnis.Verbrauch.Ausgabe, ergebnis.Aufrufe);
            neu.Add(antwort);
            neu.AddRange(ergebnis.Karten.Select(karte => AssistentKarte.Create(
                Guid.CreateVersion7(), id, thread.Id, antwort.Id, karte.Art, karte.Titel, JsonSerializer.Serialize(karte.Inhalt, AssistentLauf.Json), karte.BuchungId, karte.BuchungVersion)));
            return antwort;
        }

        var neu = new List<object>();
        var vorsteuer = AssistentThread.Create(Guid.CreateVersion7(), id, "Vorsteuer im 3. Quartal", DemoUser.Id, jetzt.AddDays(-3));
        neu.Add(vorsteuer);
        await FrageUndAntwort(vorsteuer, DemoUser.Id, jetzt.AddDays(-3), "Wie viel Vorsteuer hatten wir im 3. Quartal 2026?", neu);
        await FrageUndAntwort(vorsteuer, Anna, jetzt.AddDays(-3).AddMinutes(12), "Und welche Buchungen 2026 haben keinen Beleg?", neu);

        var kategorie = AssistentThread.Create(Guid.CreateVersion7(), id, "Kategorie der Elektro-Rechnung", Anna, jetzt.AddDays(-1));
        neu.Add(kategorie);
        await FrageUndAntwort(kategorie, Anna, jetzt.AddDays(-1), "Ändere die Kategorie von RE-2026-0262 auf Wartung und Reinigung", neu);

        // A general question, answered from the invented instruction with its citation, and one that the Unterlagen do not cover.
        var wissen = AssistentThread.Create(Guid.CreateVersion7(), id, "Musterpauschale", DemoUser.Id, jetzt.AddHours(-5));
        neu.Add(wissen);
        await FrageUndAntwort(wissen, DemoUser.Id, jetzt.AddHours(-5), "Wie hoch ist die Musterpauschale 2026?", neu);
        await FrageUndAntwort(wissen, DemoUser.Id, jetzt.AddHours(-5).AddMinutes(3), "Und wie hoch ist die Kleinunternehmergrenze 2026?", neu);

        context.ChangeTracker.Clear();
        // Advice: the Steuerprofil, the evaluations of the business and the Unterlagen, asked for in rounds as a model would.
        var beratung = AssistentThread.Create(Guid.CreateVersion7(), id, "Steuern sparen 2026", DemoUser.Id, jetzt.AddHours(-2));
        neu.Add(beratung);
        await FrageUndAntwort(beratung, DemoUser.Id, jetzt.AddHours(-2), "Wo kann ich 2026 noch Steuern sparen?", neu);

        foreach (var eintrag in neu)
        {
            context.Add(eintrag);
        }

        // The run marks: the time of the last message.
        vorsteuer.Beenden(jetzt.AddDays(-3).AddMinutes(12).AddSeconds(4));
        kategorie.Beenden(jetzt.AddDays(-1).AddSeconds(4));
        wissen.Beenden(jetzt.AddHours(-5).AddMinutes(3).AddSeconds(4));
        beratung.Beenden(jetzt.AddHours(-2).AddSeconds(4));
        await context.SaveChangesAsync(cancellationToken);
    }
}
