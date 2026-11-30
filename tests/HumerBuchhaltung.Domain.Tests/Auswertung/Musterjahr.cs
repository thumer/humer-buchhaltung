using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Auswertung;

/// <summary>
/// A fictitious, fully worked year 2026 of a small PV partnership with two sites: a tracker on a
/// meadow and a roof plant on the house. Every name and amount is invented. The figures below are
/// worked out by hand in the comments; the tests assert them to the cent.
/// </summary>
/// <remarks>
/// <code>
/// Erlöse              2.184,37 + 1.912,64 + 98,15 (Dez., bezahlt 05.01.2027, 2026 zugeordnet) + 641,33 = 4.836,49
/// Übrige Erträge      150,00                                                                     =   150,00
/// Einnahmen                                                                                        4.986,49
/// Material            24,90 + 1.450,00 (über der GWG-Grenze: Hinweis)                            = 1.474,90
/// Instandhaltung      346,50 − 308,00 (Storno 2026 einer Rechnung von 2025)                       =    38,50
/// Versicherungen …    486,20 + 74,40                                                             =   560,60
/// Übrige Aufwendungen 41,20 (Dez. 2025, bezahlt 05.01.2026, nicht wiederkehrend) + 312,87
///                     + 107,73 (179,55 mit 40 % Privatanteil)                                    =   461,80
/// Ausgaben                                                                                         2.535,80
/// Abschreibung        3.240,00 + 619,50 + 144,50 (halbes Jahr)                                   = 4.004,00
/// Ergebnis            4.986,49 − 2.535,80 − 4.004,00                                             = −1.553,31
/// je Hälfte           −776,655: Anna −776,66, Bernd −776,65
/// </code>
/// Left out: Einspeisung Dez. 2025 (bezahlt 05.01.2026, dem Jahr 2025 zugeordnet), Netzkosten Dez. 2026
/// (bezahlt 05.01.2027, nicht wiederkehrend: noch nicht bezahlt), eine offene Rechnung, ein Vorschlag,
/// Fachliteratur ohne Zeile für 2026 (nicht zugeordnet), der Kauf eines Wechselrichters (Anlagenzugang).
/// </remarks>
internal static class Musterjahr
{
    // --- Stammdaten ---------------------------------------------------------------------------------

    public static readonly Guid Tracker = Id("a1");
    public static readonly Guid Dach = Id("a2");

    public static readonly Guid Anna = Id("f1");
    public static readonly Guid Bernd = Id("f2");

    public static readonly EinnahmenAusgabenKategorie Einspeisung = Kategorie("c1", KategorieKind.Einnahme, wiederkehrend: true, (2025, "Erloese"), (2026, "Erloese"));
    public static readonly EinnahmenAusgabenKategorie Verkauf = Kategorie("c2", KategorieKind.Einnahme, wiederkehrend: false, (2026, "UebrigeErtraege"));
    public static readonly EinnahmenAusgabenKategorie Netzkosten = Kategorie("c3", KategorieKind.Ausgabe, wiederkehrend: false, (2026, "UebrigeAufwendungen"));
    public static readonly EinnahmenAusgabenKategorie Versicherung = Kategorie("c4", KategorieKind.Ausgabe, wiederkehrend: false, (2026, "VersicherungenGebuehrenZinsen"));
    public static readonly EinnahmenAusgabenKategorie Telefon = Kategorie("c5", KategorieKind.Ausgabe, wiederkehrend: false, (2026, "UebrigeAufwendungen"));
    public static readonly EinnahmenAusgabenKategorie Instandhaltung = Kategorie("c6", KategorieKind.Ausgabe, wiederkehrend: false, (2025, "Instandhaltung"), (2026, "Instandhaltung"));
    public static readonly EinnahmenAusgabenKategorie Kleinmaterial = Kategorie("c7", KategorieKind.Ausgabe, wiederkehrend: false, (2026, "Material"));
    public static readonly EinnahmenAusgabenKategorie Fachliteratur = Kategorie("c8", KategorieKind.Ausgabe, wiederkehrend: false, (2025, "UebrigeAufwendungen"));
    public static readonly EinnahmenAusgabenKategorie Anlagenzugang = Kategorie("c9", KategorieKind.Ausgabe, wiederkehrend: false);

    public static readonly EinnahmenAusgabenKategorie[] Kategorien =
        [Einspeisung, Verkauf, Netzkosten, Versicherung, Telefon, Instandhaltung, Kleinmaterial, Fachliteratur, Anlagenzugang];

    // --- Buchungen ----------------------------------------------------------------------------------

    public static readonly Guid GutschriftWieseH1 = Id("b01");
    public static readonly Guid GutschriftWieseH2 = Id("b02");
    public static readonly Guid GutschriftWieseDez2026 = Id("b03");
    public static readonly Guid GutschriftWieseDez2025 = Id("b04");
    public static readonly Guid GutschriftDach = Id("b05");
    public static readonly Guid AltmoduleVerkauf = Id("b06");
    public static readonly Guid NetzDez2025 = Id("b07");
    public static readonly Guid NetzJanBisNov = Id("b08");
    public static readonly Guid NetzDez2026 = Id("b09");
    public static readonly Guid Polizze = Id("b10");
    public static readonly Guid Kontofuehrung = Id("b11");
    public static readonly Guid Handy = Id("b12");
    public static readonly Guid Reparatur = Id("b13");
    public static readonly Guid Fehlersuche2025 = Id("b14");
    public static readonly Guid FehlersucheStorno = Id("b15");
    public static readonly Guid DachInspektion = Id("b16");
    public static readonly Guid Buecher = Id("b17");
    public static readonly Guid WechselrichterKauf = Id("b18");
    public static readonly Guid Kabelbinder = Id("b19");
    public static readonly Guid Vorschlag = Id("b20");
    public static readonly Guid SpeicherErweiterung = Id("b21");

    public static readonly EinnahmenAusgabenPosition[] Positionen =
    [
        Einnahme(GutschriftWieseH1, Einspeisung, 2_184.37m, beleg: D(2026, 7, 5), leistung: D(2026, 6, 30), zahlung: D(2026, 7, 10), anlage: Tracker),
        Einnahme(GutschriftWieseH2, Einspeisung, 1_912.64m, beleg: D(2026, 12, 5), leistung: D(2026, 11, 30), zahlung: D(2026, 12, 10), anlage: Tracker),

        // December of the year, paid on 5 January, regelmäßig wiederkehrend: a person assigned it to the year it belongs to.
        Einnahme(GutschriftWieseDez2026, Einspeisung, 98.15m, beleg: D(2027, 1, 3), leistung: D(2026, 12, 31), zahlung: D(2027, 1, 5), anlage: Tracker, eaJahr: 2026),

        // December of the year before, paid on 5 January: assigned to 2025.
        Einnahme(GutschriftWieseDez2025, Einspeisung, 87.40m, beleg: D(2026, 1, 3), leistung: D(2025, 12, 31), zahlung: D(2026, 1, 5), anlage: Tracker, eaJahr: 2025),
        Einnahme(GutschriftDach, Einspeisung, 641.33m, beleg: D(2026, 12, 5), leistung: D(2026, 11, 30), zahlung: D(2026, 12, 12), anlage: Dach),
        Einnahme(AltmoduleVerkauf, Verkauf, 150.00m, beleg: D(2026, 9, 2), leistung: null, zahlung: D(2026, 9, 9), anlage: Tracker),

        // Not regelmäßig wiederkehrend: the plain day of payment decides, in both directions.
        Ausgabe(NetzDez2025, Netzkosten, 41.20m, beleg: D(2025, 12, 31), leistung: D(2025, 12, 31), zahlung: D(2026, 1, 5), anlage: Tracker),
        Ausgabe(NetzJanBisNov, Netzkosten, 312.87m, beleg: D(2026, 12, 3), leistung: D(2026, 11, 30), zahlung: D(2026, 12, 15), anlage: Tracker),
        Ausgabe(NetzDez2026, Netzkosten, 38.90m, beleg: D(2026, 12, 31), leistung: D(2026, 12, 31), zahlung: D(2027, 1, 5), anlage: Tracker),

        Ausgabe(Polizze, Versicherung, 486.20m, beleg: D(2026, 1, 15), leistung: null, zahlung: D(2026, 2, 1)),
        Ausgabe(Kontofuehrung, Versicherung, 74.40m, beleg: D(2026, 12, 31), leistung: null, zahlung: D(2026, 12, 31)),
        Ausgabe(Handy, Telefon, 179.55m, beleg: D(2026, 12, 31), leistung: null, zahlung: D(2026, 12, 31), privatanteil: 40m),
        Ausgabe(Reparatur, Instandhaltung, 346.50m, beleg: D(2026, 6, 18), leistung: D(2026, 6, 12), zahlung: D(2026, 6, 30), anlage: Tracker),

        // Paid in 2025, cancelled and paid back in 2026: the Storno counts in 2026 with its negative amount.
        Ausgabe(Fehlersuche2025, Instandhaltung, 308.00m, beleg: D(2025, 12, 5), leistung: D(2025, 12, 3), zahlung: D(2025, 12, 10), anlage: Tracker),
        Ausgabe(FehlersucheStorno, Instandhaltung, -308.00m, beleg: D(2026, 1, 14), leistung: D(2026, 1, 14), zahlung: D(2026, 1, 20), anlage: Tracker, stornoVon: Fehlersuche2025),

        // Not paid yet.
        Ausgabe(DachInspektion, Instandhaltung, 180.00m, beleg: D(2026, 12, 18), leistung: D(2026, 12, 16), zahlung: null, anlage: Dach),

        // The Kategorie names a line for 2025 only.
        Ausgabe(Buecher, Fachliteratur, 45.00m, beleg: D(2026, 3, 3), leistung: null, zahlung: D(2026, 3, 3)),

        // The purchase of a Wirtschaftsgut: depreciated, never an expense.
        Ausgabe(WechselrichterKauf, Anlagenzugang, 2_890.00m, beleg: D(2026, 8, 18), leistung: null, zahlung: D(2026, 8, 28), anlage: Tracker),
        Ausgabe(Kabelbinder, Kleinmaterial, 24.90m, beleg: D(2026, 11, 6), leistung: null, zahlung: D(2026, 11, 6)),

        // Material above the GWG limit: counts as booked, with a hint to check it.
        Ausgabe(SpeicherErweiterung, Kleinmaterial, 1_450.00m, beleg: D(2026, 10, 2), leistung: null, zahlung: D(2026, 10, 9)),

        // Prepared by an import, never confirmed.
        Ausgabe(Vorschlag, Kleinmaterial, 99.00m, beleg: D(2026, 5, 5), leistung: null, zahlung: D(2026, 5, 5), status: BuchungStatus.Vorschlag),
    ];

    // --- Anlagenverzeichnis 2026 --------------------------------------------------------------------

    public static readonly Guid TrackerAnlage = Id("d1");
    public static readonly Guid DachAnlage = Id("d2");
    public static readonly Guid Wechselrichter = Id("d3");

    /// <summary>64.800,00 over 20 years; 12.390,00 over 20 years; 2.890,00 over 10 years from August (half).</summary>
    public static readonly AbschreibungImJahr[] Abschreibungen =
    [
        new(TrackerAnlage, Tracker, 3_240.00m, false, 0m, null, null),
        new(DachAnlage, Dach, 619.50m, false, 0m, null, null),
        new(Wechselrichter, Tracker, 144.50m, false, 0m, null, null),
    ];

    public static readonly Anschaffung[] Anschaffungen = [new(Wechselrichter, WechselrichterKauf, 2_890.00m)];

    public static readonly BeteiligungsAnteil[] Beteiligungen = [new(Anna, D(2012, 4, 1), 50m), new(Bernd, D(2012, 4, 1), 50m)];

    public static EinnahmenAusgabenGrundlagen Grundlagen => new(Positionen, Kategorien, Abschreibungen, Anschaffungen, Beteiligungen);

    // --- Helpers ------------------------------------------------------------------------------------

    public static DateOnly D(int year, int month, int day) => new(year, month, day);

    /// <summary>A readable fixed ID, so that a failing test names the record: "…00b13" is the repair.</summary>
    public static Guid Id(string suffix) => Guid.Parse($"00000000-0000-7000-8000-{suffix.PadLeft(12, '0')}");

    public static EinnahmenAusgabenKategorie Kategorie(string id, KategorieKind kind, bool wiederkehrend, params (int Jahr, string Zeile)[] zeilen) =>
        new(Id(id), kind, [.. zeilen.Select(zeile => new AuswertungszeileZuordnung(zeile.Jahr, zeile.Zeile))], wiederkehrend, NichtAnsetzbar: false);

    public static EinnahmenAusgabenPosition Einnahme(Guid buchung, EinnahmenAusgabenKategorie kategorie, decimal netto, DateOnly beleg, DateOnly? leistung, DateOnly? zahlung, Guid? anlage = null, int? eaJahr = null) =>
        new(buchung, 1, BuchungArt.Einnahme, BuchungStatus.Geprueft, null, beleg, leistung, zahlung, kategorie.Id, anlage, netto, null, eaJahr);

    public static EinnahmenAusgabenPosition Ausgabe(
        Guid buchung,
        EinnahmenAusgabenKategorie kategorie,
        decimal netto,
        DateOnly beleg,
        DateOnly? leistung,
        DateOnly? zahlung,
        Guid? anlage = null,
        decimal? privatanteil = null,
        Guid? stornoVon = null,
        BuchungStatus status = BuchungStatus.Geprueft) =>
        new(buchung, 1, BuchungArt.Ausgabe, status, stornoVon, beleg, leistung, zahlung, kategorie.Id, anlage, netto, privatanteil);
}
