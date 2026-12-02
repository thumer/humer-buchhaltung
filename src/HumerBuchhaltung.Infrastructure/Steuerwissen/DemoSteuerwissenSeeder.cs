using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <summary>
/// Demo mode only: an invented general instruction about an invented „Musterpauschale“ and an invented note of „Sonnenstrom
/// Muster GesbR“ – clearly fictitious, no official or foreign text – prepared at once with the stand-in, so that the
/// Assistent answers a question from them with a citation and says of another that it cannot support it; and a scan
/// without text layer that the stand-in of the text recognition reads. Runs once.
/// </summary>
internal static class DemoSteuerwissenSeeder
{
    private const string MandantName = "Sonnenstrom Muster GesbR";

    private const string Anleitung = """
        # Beispiel-Anleitung zur Musterpauschale (erfunden)

        Dies ist eine erfundene Unterlage für den Demo-Modus. Sie beschreibt keine echte Rechtslage und stammt von keiner Behörde.

        ## Höhe der Musterpauschale

        Die Musterpauschale beträgt im Beispieljahr 2026 12,34 € je angefangener Musterstunde. Sie wird nur angesetzt, wenn die Musterstunden in einem Musterbuch festgehalten sind.

        ## Grenzen

        Höchstens 100 Musterstunden je Jahr werden mit der Musterpauschale angesetzt. Darüber hinaus gilt im Beispiel nichts.
        """;

    private const string Notiz = """
        # Verpflegung der Helfer beim Modultausch (erfundene Notiz)

        Entschieden am 15.03.2026 nach Rücksprache (erfundenes Beispiel): Die Verpflegung der freiwilligen Helfer beim Modultausch wird als Ausgabe unter „Instandhaltung“ angesetzt, weil sie nur an Arbeitstagen an der Anlage anfällt.
        """;

    public static async Task SeedAsync(IServiceScopeFactory scopeFactory, CancellationToken cancellationToken)
    {
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await context.Set<Unterlage>().AnyAsync(cancellationToken))
            {
                return;
            }

            var service = scope.ServiceProvider.GetRequiredService<ISteuerwissenService>();
            var allgemein = await service.TextAsync(
                UnterlagenBereich.Allgemein,
                new UnterlageTextEingabe("Beispiel-Anleitung zur Musterpauschale (erfunden)", UnterlageArt.Anleitung, 2026, 2026, "Demo-Redaktion (erfunden)", null, new DateOnly(2026, 1, 1), Anleitung),
                null,
                cancellationToken);
            await scope.ServiceProvider.GetRequiredService<UnterlagenEinbettung>().VorbereitenAsync(mandant: false, allgemein.Value!.Id, cancellationToken);

            // A scan without text layer: the stand-in of the text recognition reads it, as the service would in operation.
            using var scan = new MemoryStream(LeererScan());
            var gescannt = await service.HochladenAsync(
                UnterlagenBereich.Allgemein,
                new UnterlageEingabe("Gescannte Musteranleitung (erfunden)", UnterlageArt.Anleitung, 2026, 2026, "Demo-Redaktion (erfunden)", null, new DateOnly(2026, 1, 1)),
                new UnterlageUpload(scan, "musteranleitung-scan.pdf"),
                null,
                cancellationToken);
            if (gescannt.Value is { } unterlage)
            {
                await scope.ServiceProvider.GetRequiredService<UnterlagenEinbettung>().VorbereitenAsync(mandant: false, unterlage.Id, cancellationToken);
            }
        }

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mandantId = await context.Mandanten.Where(mandant => mandant.Name == MandantName).Select(mandant => (Guid?)mandant.Id).SingleOrDefaultAsync(cancellationToken);
            if (mandantId is not { } id)
            {
                return;
            }

            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(id);
            var notiz = await scope.ServiceProvider.GetRequiredService<ISteuerwissenService>().TextAsync(
                UnterlagenBereich.Mandant,
                new UnterlageTextEingabe("Verpflegung der Helfer (erfundene Notiz)", UnterlageArt.Notiz, 2026, 2026, "Eigene Notiz", null, new DateOnly(2026, 3, 15), Notiz),
                null,
                cancellationToken);
            await scope.ServiceProvider.GetRequiredService<UnterlagenEinbettung>().VorbereitenAsync(mandant: true, notiz.Value!.Id, cancellationToken);
        }
    }

    /// <summary>Two A4 pages with nothing in their text layer, as a scanner gives them.</summary>
    private static byte[] LeererScan()
    {
        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        return builder.Build();
    }
}
