using System.Collections.Frozen;
using System.Security.Cryptography;
using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Demo mode only: recognises the invented demo documents (<see cref="DemoBelegeSeeder"/>) by their
/// checksum, from a fixed table, without any call to the outside. Any other file yields a result in
/// which nothing was found. It takes a moment, as the real service does, so that the page shows its
/// running state.
/// </summary>
internal sealed class DemoBelegErkennung : IBelegErkennung
{
    public const string QuelleText = "Demo-Erkennung (erfundene Werte, keine Verbindung nach außen)";

    private static readonly Lazy<FrozenDictionary<string, ErkannterBeleg>> Table = new(Build);

    public bool IsAvailable => true;

    public int MaxSeiten => 10;

    /// <summary>How long a recognition seems to take.</summary>
    public TimeSpan Dauer { get; init; } = TimeSpan.FromMilliseconds(900);

    public async Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        await Task.Delay(Dauer, cancellationToken);
        return BelegErkennungAntwort.Ok(Table.Value.TryGetValue(eingabe.Sha256, out var beleg)
            ? beleg
            : new ErkannterBeleg { Quelle = QuelleText + ": nur die Beispielbelege werden erkannt", Seiten = 1 });
    }

    private static FrozenDictionary<string, ErkannterBeleg> Build()
    {
        var byName = Recognised().ToDictionary(entry => entry.FileName, entry => entry.Beleg, StringComparer.Ordinal);
        var documents = DemoBelegeSeeder.Documents().Select(document => (document.FileName, document.Content))
            .Append(("IMG_4711.png", DemoBelegeSeeder.Tankstelle()));
        return documents
            .Where(document => byName.ContainsKey(document.Item1))
            .ToFrozenDictionary(document => Convert.ToHexStringLower(SHA256.HashData(document.Item2)), document => byName[document.Item1], StringComparer.Ordinal);
    }

    private static Erkannt<T> E<T>(T wert, double konfidenz, int seite = 1) => new(wert, konfidenz, new ErkannteStelle(seite));

    private static DateOnly Day(int month, int day) => new(2026, month, day);

    /// <summary>What a service would plausibly read off each demo document; every value is invented.</summary>
    private static IEnumerable<(string FileName, ErkannterBeleg Beleg)> Recognised()
    {
        yield return ("Gutschrift-Einspeisung-November.pdf", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Gutschrift, 0.97),
            AusstellerName = E("Stromabnehmer Muster AG", 0.98),
            AusstellerUid = E("ATU87654321", 0.95),
            AusstellerAnschrift = E("Abnehmerstraße 5, 1010 Wien", 0.93),
            EmpfaengerName = E("Sonnenstrom Muster GesbR", 0.96),
            EmpfaengerUid = E("ATU12345678", 0.91),
            Belegnummer = E("GS-2026-11-0077", 0.97),
            Belegdatum = E(Day(11, 30), 0.96),
            LeistungVon = E(Day(11, 1), 0.92),
            LeistungBis = E(Day(11, 30), 0.92),
            Positionen = [new ErkanntePosition(E("Einspeisung Musterwiese 1.391 kWh à 0,1390 €", 0.94), E(193.35m, 0.95))],
            SummeNetto = E(193.35m, 0.96),
            SummeUmsatzsteuer = E(0.00m, 0.9),
            SummeBrutto = E(193.35m, 0.97),
            Waehrung = E("EUR", 0.9),
            UebergangSteuerschuld = E(true, 0.93),
            Leistungsort = E("Musterwiese", 0.81),
        });
        yield return ("Gutschrift-Einspeisung-Oktober.pdf", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Gutschrift, 0.88),
            AusstellerName = E("Stromabnehmer Muster AG", 0.98),
            EmpfaengerName = E("Sonnenstrom Muster GesbR", 0.95),
            Belegnummer = E("GS-2026-10-0077", 0.97),
            Belegdatum = E(Day(11, 4), 0.95),
            LeistungVon = E(Day(10, 1), 0.9),
            LeistungBis = E(Day(10, 31), 0.9),
            Positionen = [new ErkanntePosition(E("Einspeisung 2.184 kWh à 0,1430 €", 0.93), E(312.31m, 0.94))],
            SummeNetto = E(312.31m, 0.95),
            SummeUmsatzsteuer = E(0.00m, 0.9),
            SummeBrutto = E(312.31m, 0.96),
            Waehrung = E("EUR", 0.9),
        });
        yield return ("Netzrechnung-2026-Q3.pdf", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Rechnung, 0.96),
            AusstellerName = E("Netzbetreiber Beispiel GmbH", 0.97),
            AusstellerAnschrift = E("Musterplatz 3, 4020 Linz", 0.9),
            EmpfaengerName = E("Sonnenstrom Muster GesbR", 0.95),
            Belegnummer = E("NB-2026-30418", 0.96),
            Belegdatum = E(Day(10, 5), 0.95),
            LeistungVon = E(Day(7, 1), 0.89),
            LeistungBis = E(Day(9, 30), 0.89),
            Positionen =
            [
                new ErkanntePosition(E("Netznutzung Einspeisepunkt Musterwiese", 0.93), E(84.20m, 0.94)),
                new ErkanntePosition(E("Messentgelt Zähler", 0.92), E(12.60m, 0.93)),
            ],
            SummeNetto = E(96.80m, 0.95),
            SummeUmsatzsteuer = E(19.36m, 0.94),
            SummeBrutto = E(116.16m, 0.96),
            Waehrung = E("EUR", 0.9),
        });
        yield return ("Wartung-Wechselrichter.pdf", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Rechnung, 0.95),
            AusstellerName = E("Elektro Probe", 0.96),
            AusstellerAnschrift = E("Werkstattgasse 2, 4600 Wels", 0.9),
            EmpfaengerName = E("Sonnenstrom Muster GesbR", 0.95),
            Belegnummer = E("EP-2026-117", 0.95),
            Belegdatum = E(Day(8, 14), 0.94),
            LeistungVon = E(Day(8, 10), 0.9),
            Positionen =
            [
                new ErkanntePosition(E("Wartung Wechselrichter, Sichtprüfung", 0.93), E(250.00m, 0.95)),
                new ErkanntePosition(E("Kleinmaterial", 0.9), E(18.50m, 0.93)),
            ],
            SummeNetto = E(268.50m, 0.95),
            SummeUmsatzsteuer = E(53.70m, 0.94),
            SummeBrutto = E(322.20m, 0.96),
            Waehrung = E("EUR", 0.9),
        });
        yield return ("IMG_4702.png", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Kassenbon, 0.94),
            AusstellerName = E("BAUMARKT BEISPIEL", 0.86),
            AusstellerAnschrift = E("MUSTERSTRASSE 1, 4000 MUSTERDORF", 0.8),
            Belegdatum = E(Day(11, 3), 0.83),
            Positionen =
            [
                new ErkanntePosition(E("KABELBINDER 100 ST", 0.78), Brutto: E(6.90m, 0.8)),
                new ErkanntePosition(E("ISOLIERBAND 2 ST", 0.76), Brutto: E(5.80m, 0.79)),
                new ErkanntePosition(E("SICHERUNG 16A", 0.77), Brutto: E(4.20m, 0.81)),
            ],
            Steuerzeilen = [new ErkannteSteuerzeile(E(20m, 0.84), Umsatzsteuer: E(2.82m, 0.82))],
            SummeBrutto = E(16.90m, 0.88),
            Waehrung = E("EUR", 0.85),
        });
        yield return ("IMG_4705.png", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Kassenbon, 0.93),
            AusstellerName = E("ELEKTROHANDEL MUSTER", 0.85),
            AusstellerAnschrift = E("BEISPIELGASSE 12, 4020 BEISPIELSTADT", 0.79),
            Belegdatum = E(Day(11, 18), 0.84),
            Positionen =
            [
                new ErkanntePosition(E("MC4 STECKER 4 ST", 0.77), Brutto: E(23.60m, 0.8)),
                new ErkanntePosition(E("SOLARKABEL 10 M", 0.76), Brutto: E(29.90m, 0.8)),
            ],
            Steuerzeilen = [new ErkannteSteuerzeile(E(20m, 0.83), Umsatzsteuer: E(8.92m, 0.81))],
            SummeBrutto = E(53.50m, 0.87),
            Waehrung = E("EUR", 0.85),
        });
        yield return ("IMG_4711.png", new ErkannterBeleg
        {
            Quelle = QuelleText,
            Seiten = 1,
            Belegart = E(ErkannteBelegart.Kassenbon, 0.92),
            AusstellerName = E("TANKSTELLE MUSTER", 0.84),
            Belegdatum = E(Day(11, 21), 0.82),
            Positionen = [new ErkanntePosition(E("SUPER 95 32,15 L", 0.75), Brutto: E(54.30m, 0.79))],
            Steuerzeilen = [new ErkannteSteuerzeile(E(20m, 0.8), Umsatzsteuer: E(9.05m, 0.8))],
            SummeBrutto = E(54.30m, 0.86),
            Waehrung = E("EUR", 0.85),
        });
    }
}
