using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Sozialversicherung;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>
/// How the Mandant is taxed in a year: its kind, the Steuerprofile, the Beteiligte with their shares, the counters of the
/// limits, and the values of the rule set that matter for advice. The first look before any advice.
/// </summary>
/// <remarks>
/// Leaves out what advice does not need and nobody should find in a thread: tax numbers, UID, social security number, date of
/// birth, bank accounts, addresses, e-mail – and the free notes of a Steuerprofil, which may hold any of them.
/// </remarks>
internal sealed class SteuerprofilWerkzeug(IStammdatenService stammdaten, IRechnungService rechnungen, IGsvgAusnahmeService gsvgAusnahme) : IAssistentWerkzeug
{
    public string Name => "steuerprofil_lesen";

    public string Beschreibung =>
        "Liest, wie der Mandant in einem Jahr besteuert wird: Art (Personengemeinschaft, Einzelunternehmen, Privatperson), Steuerprofile (Gewinnermittlung, Umsatzsteuer, " +
        "Verzicht auf die Kleinunternehmerbefreiung, UVA-Zeitraum, Versteuerungsart), Beteiligte mit Anteil, Umsatz gegen die Kleinunternehmergrenze, Ausnahme von der GSVG-Versicherung, " +
        "und die steuerlichen Werte dieses Jahres laut Regelwerk der Anwendung (Grenzen, Pauschalen, Sätze, Fristen; auch was vorläufig ist). Vor jeder steuerlichen Beratung zuerst verwenden.";

    public string ParameterSchema => """{ "type": "object", "properties": { "jahr": { "type": "integer", "description": "Veranlagungsjahr, Vorgabe: dieses Jahr" } } }""";

    public string Schritt => "sieht das Steuerprofil an";

    public async Task<WerkzeugErgebnis> AusfuehrenAsync(JsonElement argumente, AssistentLaufKontext kontext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(kontext);
        if (Argumente.Jahr(argumente, kontext.Heute) is not { } jahr)
        {
            return WerkzeugErgebnis.Fehler("Bitte ein Jahr zwischen 2000 und 2100 angeben.");
        }

        var art = await stammdaten.GetMandantTypeAsync(cancellationToken);
        var stichtag = Stichtag(jahr, kontext.Heute);
        var profile = (await stammdaten.ListAsync<Steuerprofil, SteuerprofilData>(cancellationToken)).Select(entry => entry.Data).ToList();
        var geltend = profile.Where(profil => profil.ValidFrom <= stichtag).MaxBy(profil => profil.ValidFrom);
        var zaehler = await rechnungen.KleinunternehmerAsync(jahr, cancellationToken);
        var gsvg = await gsvgAusnahme.GetAsync(jahr, cancellationToken);
        var werte = RegelwerkAuskunft.BeratungswerteFuer(jahr);
        return new WerkzeugErgebnis(new
        {
            jahr,
            art = art.ToString(),
            stichtag,
            steuerprofile = profile.Select(profil => new
            {
                gueltigAb = profil.ValidFrom,
                gilt = ReferenceEquals(profil, geltend),
                gewinnermittlung = profil.Gewinnermittlung?.ToString(),
                umsatzsteuer = profil.Umsatzsteuer?.ToString(),
                profil.VerzichtAufKleinunternehmerbefreiung,
                uvaZeitraum = profil.UvaZeitraum?.ToString(),
                versteuerungsart = profil.Versteuerungsart?.ToString(),
            }).ToList(),
            hinweis = geltend is null ? $"Für {jahr} ist kein Steuerprofil hinterlegt; frag nach, wie der Mandant besteuert wird, wenn es darauf ankommt." : null,
            beteiligte = await BeteiligteAsync(stichtag, cancellationToken),
            kleinunternehmer = zaehler is null || OhneZaehler(zaehler, art) ? null : new
            {
                zaehler.Umsatz,
                zaehler.UmsatzVorjahr,
                zaehler.Umsatzgrenze,
                zaehler.Toleranzgrenze,
                zaehler.BisZurGrenze,
                stufe = zaehler.Stufe.ToString(),
                folge = zaehler.Folge.ToString(),
                zaehler.VorjahrUeberschritten,
                zaehler.ImEntwurf,
            },
            gsvgAusnahme = gsvg is not { Ausgenommen: true } ? null : new
            {
                von = gsvg.AusgenommenAb,
                bis = gsvg.AusgenommenBis,
                einkuenfte = gsvg.Einkuenfte,
                umsatz = gsvg.Umsatz,
                gsvg.Hinweis,
                gsvg.Umfang,
            },
            regelwerk = werte,
            regelwerkHinweis = werte is null
                ? $"Für {jahr} hat die Anwendung kein Regelwerk (vorhanden: {string.Join(", ", RegelwerkAuskunft.Jahre)}); Werte dieses Jahres nur aus Unterlagen oder gekennzeichnetem allgemeinem Wissen."
                : null,
        });
    }

    /// <summary>Whoever is no Unternehmer, and a Privatperson without any turnover, has no limit to watch.</summary>
    private static bool OhneZaehler(KleinunternehmerView zaehler, MandantType art) =>
        zaehler.Umsatzsteuer == UmsatzsteuerStatus.KeinUnternehmer || (art == MandantType.Privatperson && zaehler.Umsatz == 0m && zaehler.UmsatzVorjahr == 0m);

    /// <summary>The day the profile and the shares are looked up for: today in the current year, else the last day of the year.</summary>
    private static DateOnly Stichtag(int jahr, DateOnly heute) => jahr == heute.Year ? heute : new DateOnly(jahr, 12, 31);

    /// <summary>The names and shares of the distribution key in force; null when the Mandant has none.</summary>
    private async Task<object?> BeteiligteAsync(DateOnly stichtag, CancellationToken cancellationToken)
    {
        var verteilung = (await stammdaten.ListVerteilungenAsync(cancellationToken)).Where(entry => entry.ValidFrom <= stichtag).MaxBy(entry => entry.ValidFrom);
        if (verteilung?.Anteile is not { } anteile)
        {
            return null;
        }

        var personen = (await stammdaten.ListAsync<Person, PersonData>(cancellationToken)).ToDictionary(entry => entry.Id, entry => $"{entry.Data.FirstName} {entry.Data.LastName}".Trim());
        return anteile.Select(anteil => new { name = anteil.PersonId is { } person ? personen.GetValueOrDefault(person) : null, anteilProzent = anteil.SharePercent }).ToList();
    }
}
