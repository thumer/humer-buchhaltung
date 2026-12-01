using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Fahrten;

/// <summary>
/// Demo mode only: the fictitious Fahrtenliste 2026 of „Sonnenstrom Muster GesbR“ so far – two saved
/// routes from the house, trips to the meadow with the trackers and to the electrician, one trip
/// without a saved route, some with a passenger. Not yet taken over into the books: that is the
/// step at the end of the year the demo shows. Runs once per demo database: once the change log
/// names a route of the Mandant, it is left alone, also after everything was deleted.
/// </summary>
internal static class DemoFahrtenSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";
    private const string Wiese = "Wohnhaus – Musterwiese";
    private const string Elektriker = "Wohnhaus – Elektro Probe";

    private static readonly StreckeData[] Strecken =
    [
        new(Wiese, "Musterweg 1, 4000 Musterdorf", "Feldweg, 4001 Beispielort", 8.4m, true, "Zu den beiden Trackern."),
        new(Elektriker, "Musterweg 1, 4000 Musterdorf", "Elektro Probe, Wels", 21.7m, true, null),
    ];

    private sealed record Eintrag(int Monat, int Tag, string? Strecke, string Zweck, string Fahrer, int Mitfahrer = 0);

    private static readonly Eintrag[] Eintraege =
    [
        new(1, 9, Wiese, "Kontrolle nach Schneefall, Module abgekehrt", "Bernd", 1),
        new(1, 27, Wiese, "Zählerstand abgelesen", "Anna"),
        new(2, 14, Wiese, "Sichtkontrolle der Tracker nach Sturm", "Bernd"),
        new(3, 6, Wiese, "Trackersteuerung neu gestartet", "Bernd"),
        new(3, 28, Wiese, "Frühjahrskontrolle der Verkabelung", "Bernd", 1),
        new(4, 17, Wiese, "Zählerstand abgelesen, Wiese unter den Trackern gemäht", "Anna"),
        new(5, 20, Wiese, "Modulreinigung begleitet", "Bernd"),
        new(6, 9, Elektriker, "Überspannungsableiter besprochen und abgeholt", "Bernd"),
        new(6, 12, Wiese, "Überspannungsableiter mit dem Elektriker eingebaut", "Bernd", 1),
        new(6, 30, Wiese, "Zählerstand abgelesen", "Anna"),
        new(7, 15, Wiese, "Sichtkontrolle nach Hagel", "Bernd"),
        new(8, 4, Wiese, "Fehlermeldung des Wechselrichters geprüft", "Bernd"),
        new(8, 11, Elektriker, "Ersatzwechselrichter ausgesucht", "Bernd", 1),
        new(8, 18, Wiese, "Einbau des neuen Wechselrichters begleitet", "Bernd"),
        new(9, 2, Elektriker, "Altgerät Wechselrichter zum Händler gebracht", "Anna"),
        new(9, 22, Wiese, "Stringausfall mit dem Elektriker gesucht", "Bernd", 1),
        new(9, 30, Wiese, "Zählerstand abgelesen", "Anna"),
        new(10, 14, Wiese, "Steckverbinder getauscht, Kontrolle", "Bernd"),
        new(11, 6, null, "Kabelbinder und Schrauben im Baumarkt gekauft", "Bernd"),
        new(11, 6, Wiese, "Kabel an den Trackern neu befestigt", "Bernd"),
        new(11, 20, Wiese, "Wintercheck der Tracker", "Bernd", 1),
    ];

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mandantId = await context.Mandanten
            .Where(mandant => mandant.Name == MandantName)
            .Select(mandant => (Guid?)mandant.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (mandantId is not { } id)
        {
            return;
        }

        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(id);

        // A year a demo user took over before the Fahrtenliste became the Beleg of its Buchung gets it now.
        await ActivatorUtilities.CreateInstance<FahrtenService>(scope.ServiceProvider).AnhaengeNachtragenAsync(cancellationToken);

        if (await context.AuditEntries.AnyAsync(entry => entry.MandantId == id && entry.EntityType == nameof(Strecke), cancellationToken))
        {
            return;
        }

        var personen = await context.Set<Person>().AsNoTracking().ToListAsync(cancellationToken);
        var strecken = Strecken.Select(data => Strecke.Create(Guid.CreateVersion7(), id, data)).ToList();
        context.AddRange(strecken);
        foreach (var eintrag in Eintraege)
        {
            var datum = new DateOnly(2026, eintrag.Monat, eintrag.Tag);
            var fahrer = personen.First(person => person.FirstName == eintrag.Fahrer);
            var mitfahrer = eintrag.Mitfahrer > 0 ? personen.First(person => person.FirstName != eintrag.Fahrer).DisplayLabel : null;
            var data = new FahrtData(datum, null, "Musterweg 1, 4000 Musterdorf", "Gewerbepark 7, 4050 Musterhausen", 6.3m, true, eintrag.Zweck, fahrer.Id, eintrag.Mitfahrer, mitfahrer, null);
            if (eintrag.Strecke is { } name)
            {
                data = Fahrt.MitStrecke(data with { Von = null, Nach = null, KmEinfach = null }, strecken.First(strecke => strecke.Name == name), hinUndZurueckGiven: false);
            }

            // Entered in the evening of the day, as the family does it.
            context.Add(Fahrt.Create(Guid.CreateVersion7(), id, data, new DateTimeOffset(datum.ToDateTime(new TimeOnly(18, 30)), TimeSpan.FromHours(1))));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
