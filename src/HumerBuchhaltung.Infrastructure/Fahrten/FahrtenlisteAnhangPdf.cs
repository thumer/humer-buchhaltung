using System.Globalization;
using HumerBuchhaltung.Application.Fahrten;
using HumerBuchhaltung.Infrastructure.Export;
using QuestPDF.Fluent;
using static HumerBuchhaltung.Infrastructure.Export.ExportText;

namespace HumerBuchhaltung.Infrastructure.Fahrten;

/// <summary>What the Beleg of a transferred Fahrtenliste shows besides the trips: whose books, which Buchung, who transferred it when.</summary>
internal sealed record FahrtenlisteAnhangDaten(
    string Mandant,
    int Jahr,
    IReadOnlyList<FahrtView> Fahrten,
    FahrtenSummen Summen,
    KilometergeldSaetze Saetze,
    Guid BuchungId,
    string Belegnummer,
    DateOnly Buchungsdatum,
    string Partner,
    string Kategorie,
    DateTimeOffset UebernommenAm,
    string UebernommenVon);

/// <summary>
/// The Fahrtenliste of a year as the Beleg of its Buchung: a calm A4 PDF (landscape, for the many
/// columns) with every trip – date, route, kilometres, purpose, driver, passengers, rate, amount –,
/// the totals, the rates of the rule set, and who took the year over when. Every figure is the one
/// the Fahrtenliste calculated; the PDF only lays them out.
/// </summary>
internal static class FahrtenlisteAnhangPdf
{
    private static readonly NumberFormatInfo Punkt = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    public static string Dateiname(int jahr) => string.Create(CultureInfo.InvariantCulture, $"Fahrtenliste {jahr}.pdf");

    public static byte[] Render(FahrtenlisteAnhangDaten daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        var titel = string.Create(CultureInfo.InvariantCulture, $"Fahrtenliste {daten.Jahr}");
        var uebernommen = Buchhaltung.BuchungenQuery.InAustria(daten.UebernommenAm);
        var fusszeile = $"Übernommen am {Zeitpunkt(uebernommen)} von {daten.UebernommenVon} · Humer Buchhaltung";
        var saetze = daten.Saetze;
        var summen = daten.Summen;
        return PdfBericht.Erstellen(daten.Mandant, titel, fusszeile, daten.UebernommenAm, quer: true, kennung: $"Buchung {daten.BuchungId:D}", inhalt: column =>
        {
            column.Item().Text(titel).FontSize(16).SemiBold();
            PdfBericht.Info(column, $"Beleg der Buchung „{daten.Belegnummer}“ vom {Datum(daten.Buchungsdatum)}: Kilometergeld als Ausgabe ({daten.Kategorie}), privat bezahlt von {daten.Partner}.");

            PdfBericht.Kennzahlen(column,
            [
                ("Fahrten", summen.Anzahl.ToString(CultureInfo.InvariantCulture)),
                ("Gefahrene Kilometer", $"{Km(summen.KmGefahren)} km"),
                ("Kilometer mit Kilometergeld", $"{Km(summen.KmAngesetzt)} km"),
                ("davon Zuschlag für Mitfahrer", Euro(summen.MitfahrerZuschlag)),
                ("Kilometergeld", Euro(summen.Betrag)),
            ]);

            PdfBericht.Abschnitt(column, "Sätze des Regelwerks " + daten.Jahr.ToString(CultureInfo.InvariantCulture));
            PdfBericht.Tabelle(
                column,
                [new("Satz", 3), new("Wert", 1.4f, Rechts: true)],
                [
                    new PdfZeile(["Kilometergeld je Kilometer", Euro(saetze.RatePerKm)]),
                    new PdfZeile(["Zuschlag je Mitfahrer und Kilometer", Euro(saetze.MitfahrerSurchargePerKm)]),
                    new PdfZeile(["Höchstens Kilometer im Jahr mit Kilometergeld", $"{saetze.MaxKmPerJahr.ToString("#,##0", Punkt)} km"]),
                ]);
            if (summen.KmUeberGrenze > 0m)
            {
                PdfBericht.Info(column, $"{Km(summen.KmUeberGrenze)} km liegen über der Höchstgrenze des Jahres und tragen kein Kilometergeld.");
            }

            PdfBericht.Abschnitt(column, "Fahrten");
            var zeilen = daten.Fahrten.Select(fahrt => new PdfZeile(
            [
                Datum(fahrt.Datum),
                Strecke(fahrt),
                $"{Km(fahrt.KmGefahren)}{(fahrt.KmAngesetzt != fahrt.KmGefahren ? $" ({Km(fahrt.KmAngesetzt)})" : string.Empty)}",
                fahrt.Zweck,
                fahrt.FahrerName,
                fahrt.Mitfahrer == 0 ? "–" : $"{fahrt.Mitfahrer}{(string.IsNullOrWhiteSpace(fahrt.MitfahrerNamen) ? string.Empty : $": {fahrt.MitfahrerNamen}")}",
                fahrt.Mitfahrer == 0 ? Betrag(saetze.RatePerKm) : $"{Betrag(saetze.RatePerKm)} + {fahrt.Mitfahrer} × {Betrag(saetze.MitfahrerSurchargePerKm)}",
                Betrag(fahrt.Betrag),
            ])).ToList();
            zeilen.Add(new PdfZeile(
                [string.Empty, $"Summe ({summen.Anzahl} Fahrten)", Km(summen.KmGefahren), string.Empty, string.Empty, string.Empty, string.Empty, Betrag(summen.Betrag)],
                Summe: true));
            PdfBericht.Tabelle(
                column,
                [
                    new("Datum", 0.9f), new("Strecke", 3.3f), new("km", 0.6f, Rechts: true), new("Zweck", 2.8f),
                    new("Fahrer", 1.3f), new("Mitfahrer", 1.5f), new("Satz €/km", 1.2f, Rechts: true), new("Betrag €", 0.9f, Rechts: true),
                ],
                zeilen);
            PdfBericht.Info(column, "km: gefahrene Kilometer, in Klammern die mit Kilometergeld, wo die Höchstgrenze erreicht ist. Satz: Kilometergeld je km, dazu der Zuschlag je Mitfahrer.");
            PdfBericht.Info(column, $"Übernommen in die Buchhaltung am {Zeitpunkt(uebernommen)} von {daten.UebernommenVon}. Die Fahrten des Jahres sind seither unverändert.");
        });
    }

    private static string Km(decimal km) => km.ToString("#,##0.0", Punkt);

    private static string Strecke(FahrtView fahrt)
    {
        var route = string.Join(" – ", new[] { fahrt.Von, fahrt.Nach }.Where(teil => !string.IsNullOrWhiteSpace(teil)));
        var weg = fahrt.HinUndZurueck ? " (hin und zurück)" : string.Empty;
        return fahrt.StreckeName is { Length: > 0 } name ? $"{name}{weg}" : $"{route}{weg}";
    }
}
