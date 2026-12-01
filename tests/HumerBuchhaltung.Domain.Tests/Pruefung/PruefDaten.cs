using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Pruefung;

/// <summary>Invented books of a small PV business for the rules of the Prüflauf: partners, Kategorien and Buchungen built in one line each.</summary>
internal static class PruefDaten
{
    public static readonly PruefPartner Netzbetreiber = new(new Guid("00000000-0000-7000-8000-0000000000a1"), "Netzbetreiber Beispiel GmbH", "ATU99999901");
    public static readonly PruefPartner Elektro = new(new Guid("00000000-0000-7000-8000-0000000000a2"), "Elektro Probe");
    public static readonly PruefPartner Stromabnehmer = new(new Guid("00000000-0000-7000-8000-0000000000a3"), "Stromabnehmer Muster AG", DefaultSteuerschluessel: "RC");
    public static readonly PruefPartner Solarteile = new(new Guid("00000000-0000-7000-8000-0000000000a4"), "Solarteile Muster GmbH", "DE999999999", "DE");

    public static readonly PruefKategorie Netzkosten = new(new Guid("00000000-0000-7000-8000-0000000000b1"), "Netzkosten", KategorieKind.Ausgabe, "UebrigeAufwendungen");
    public static readonly PruefKategorie Instandhaltung = new(new Guid("00000000-0000-7000-8000-0000000000b2"), "Instandhaltung", KategorieKind.Ausgabe, "Instandhaltung");
    public static readonly PruefKategorie Einspeisung = new(new Guid("00000000-0000-7000-8000-0000000000b3"), "Einspeisung", KategorieKind.Einnahme, "Erloese");
    public static readonly PruefKategorie Kleinmaterial = new(new Guid("00000000-0000-7000-8000-0000000000b4"), "Kleinmaterial", KategorieKind.Ausgabe, "Material");

    public static DateOnly Tag(int monat, int tag, int jahr = 2026) => new(jahr, monat, tag);

    /// <summary>An Ausgabe with one Position, paid on its Belegdatum; Umsatzsteuer as the key calculates it.</summary>
    public static PruefBuchung Ausgabe(PruefPartner partner, string nummer, DateOnly beleg, decimal netto, string schluessel = "VSt20", PruefKategorie? kategorie = null, DateOnly? zahlung = null) =>
        Buchung(BuchungArt.Ausgabe, partner, nummer, beleg, netto, schluessel, kategorie ?? Netzkosten, zahlung ?? beleg);

    public static PruefBuchung Einnahme(PruefPartner partner, string nummer, DateOnly beleg, decimal netto, string schluessel = "RC", PruefKategorie? kategorie = null, DateOnly? zahlung = null) =>
        Buchung(BuchungArt.Einnahme, partner, nummer, beleg, netto, schluessel, kategorie ?? Einspeisung, zahlung ?? beleg);

    public static PruefPosition Position(decimal netto, string schluessel = "VSt20", PruefKategorie? kategorie = null, int nr = 1)
    {
        var steuer = Regelwerke.ForJahr(2026).TryGetSteuerschluessel(schluessel, out var key) ? key.CalculateUmsatzsteuer(netto) : 0m;
        return new PruefPosition(nr, $"Position {nr}", (kategorie ?? Netzkosten).Id, schluessel, netto, steuer, netto + steuer);
    }

    public static PruefGrundlagen Grundlagen(IEnumerable<PruefBuchung> buchungen, IEnumerable<PruefBuchung>? vergleich = null, PruefUmfang? umfang = null, DateOnly? heute = null) =>
        new()
        {
            Umfang = umfang ?? PruefUmfang.FuerJahr(2026),
            Heute = heute ?? Tag(12, 1),
            Regelwerk = Regelwerke.ForJahr(2026),
            Buchungen = [.. buchungen],
            Vergleich = [.. vergleich ?? []],
            Partner = [Netzbetreiber, Elektro, Stromabnehmer, Solarteile],
            Kategorien = [Netzkosten, Instandhaltung, Einspeisung, Kleinmaterial],
        };

    public static IReadOnlyList<Pruefhinweis> Finde(IPruefregel regel, PruefGrundlagen grundlagen) => [.. regel.Pruefe(grundlagen)];

    private static PruefBuchung Buchung(BuchungArt art, PruefPartner partner, string nummer, DateOnly beleg, decimal netto, string schluessel, PruefKategorie kategorie, DateOnly zahlung) =>
        new()
        {
            Id = Guid.NewGuid(),
            Art = art,
            GeschaeftspartnerId = partner.Id,
            Belegnummer = nummer,
            Belegdatum = beleg,
            Zahlungsdatum = zahlung,
            Stichtag = zahlung,
            Zeitraum = Voranmeldungszeitraum.Containing(zahlung, UvaZeitraum.Quartal).Kennung,
            Belege = 1,
            BestaetigtAm = new DateTimeOffset(zahlung.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero),
            Positionen = [Position(netto, schluessel, kategorie)],
        };
}
