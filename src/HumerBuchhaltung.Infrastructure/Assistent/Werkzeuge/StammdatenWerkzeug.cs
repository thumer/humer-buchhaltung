using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>The Geschäftspartner and Kategorien of the Mandant, with the IDs a proposal needs.</summary>
internal sealed class StammdatenWerkzeug(IStammdatenService stammdaten) : IAssistentWerkzeug
{
    private const int Hoechstens = 60;

    public string Name => "partner_und_kategorien";

    public string Beschreibung =>
        "Listet Geschäftspartner und Kategorien des Mandanten mit Kennung, Art (Einnahme/Ausgabe) und der üblichen Kategorie und dem " +
        "üblichen Steuerschlüssel eines Partners. Nötig, bevor eine Buchung oder eine andere Kategorie vorgeschlagen wird.";

    public string ParameterSchema => """
        {
          "type": "object",
          "properties": { "suche": { "type": "string", "description": "Teil eines Namens; ohne: alle" } }
        }
        """;

    public string Schritt => "sieht Partner und Kategorien an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        var suche = Argumente.Text(argumente, "suche");
        var partner = await stammdaten.ListAsync<Geschaeftspartner, GeschaeftspartnerData>(cancellationToken);
        var kategorien = await stammdaten.ListAsync<Kategorie, KategorieData>(cancellationToken);
        var namen = kategorien.ToDictionary(kategorie => kategorie.Id, kategorie => kategorie.Data.Name);
        var gefundenePartner = partner.Where(entry => Argumente.Enthaelt(entry.Data.Name, suche)).ToList();
        var gefundeneKategorien = kategorien.Where(entry => Argumente.Enthaelt(entry.Data.Name, suche)).ToList();
        return new WerkzeugErgebnis(new
        {
            partner = gefundenePartner.Take(Hoechstens).Select(entry => new
            {
                verweis = kontext.Verweis(VerweisArt.Geschaeftspartner, entry.Id.ToString(), entry.Data.Name ?? "Geschäftspartner"),
                id = entry.Id,
                name = entry.Data.Name,
                uid = entry.Data.Uid,
                kunde = entry.Data.IsCustomer,
                lieferant = entry.Data.IsSupplier,
                ueblicheKategorie = entry.Data.DefaultKategorieId is { } id ? namen.GetValueOrDefault(id) : null,
                ueblicheKategorieId = entry.Data.DefaultKategorieId,
                ueblicherSteuerschluessel = entry.Data.DefaultSteuerschluessel,
            }).ToList(),
            weiterePartner = Math.Max(0, gefundenePartner.Count - Hoechstens),
            kategorien = gefundeneKategorien.Take(Hoechstens).Select(entry => new
            {
                id = entry.Id,
                name = entry.Data.Name,
                art = entry.Data.Kind?.ToString(),
                aktiv = entry.Data.IsActive,
                nichtAnsetzbar = entry.Data.NichtAnsetzbar,
            }).ToList(),
            weitereKategorien = Math.Max(0, gefundeneKategorien.Count - Hoechstens),
        });
    }
}
