using HumerBuchhaltung.Application.Steuerwissen;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;

/// <summary>
/// Demo mode: reads every scan as the same invented two pages, in the Markdown the real service writes (headings, a table
/// as HTML, page header, footer, number and break as comments), after a short wait. Nothing leaves the application.
/// </summary>
internal sealed class DemoTexterkennung(TimeProvider time) : ITexterkennung
{
    /// <summary>Long enough that the page shows „Text wird erkannt“ for a moment.</summary>
    private static readonly TimeSpan Dauer = TimeSpan.FromSeconds(3);

    private static readonly string[] Seiten =
    [
        """
        <!-- PageHeader="Beispielverlag · Musteranleitung" -->

        # Musteranleitung für die Vorführung

        Dieser Text ist erfunden. Er steht für eine eingescannte Unterlage, deren Text automatisch erkannt wurde, und ist am Original zu prüfen.

        ## Arbeitsmittel

        Ein Arbeitsmittel, das überwiegend beruflich verwendet wird, kann als Werbungskosten geltend gemacht werden. Die Beträge der Tabelle sind Beispiele ohne Bedeutung.

        <table>
        <caption>Beispielbeträge (erfunden)</caption>
        <tr><th>Posten</th><th>Betrag</th></tr>
        <tr><td>Fachliteratur</td><td>120,00 €</td></tr>
        <tr><td>Arbeitsmittel</td><td>80,00 €</td></tr>
        </table>

        <!-- PageFooter="Seite 1 von 2" -->
        <!-- PageNumber="1" -->
        """,
        """
        <!-- PageHeader="Beispielverlag · Musteranleitung" -->

        ## Belege aufbewahren

        Belege sind aufzubewahren und auf Verlangen vorzulegen. Im Beispiel wurde angekreuzt:

        ☒ Belege liegen vor
        ☐ Belege fehlen

        ![Stempel des Beispielverlags](figures/2.1)

        <!-- PageFooter="Seite 2 von 2" -->
        <!-- PageNumber="2" -->
        """,
    ];

    public bool IsAvailable => true;

    public async Task<TexterkennungAntwort> ErkennenAsync(TexterkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        await Task.Delay(Dauer, time, cancellationToken);
        var seiten = Seiten.Select((markdown, index) => new ErkannteSeite(index + 1, markdown)).Take(eingabe.MaxSeiten).ToList();
        return TexterkennungAntwort.Ok(seiten, seiten.Count, "Demo-Texterkennung");
    }
}
