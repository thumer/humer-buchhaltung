using System.Globalization;
using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;
using QuestPDF.Fluent;
using static HumerBuchhaltung.Infrastructure.Export.ExportText;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// The Ausfüllhilfe of the Arbeitnehmerveranlagung as PDF, laid out from what <see cref="IVeranlagungService"/> answers: the
/// Kennzahlen to type in, per line the Herleitung with its Belege, the Lohnzettel, Telearbeit and furniture, the
/// Pflichtveranlagung with its deadlines, the hints and the stand. Calculates nothing.
/// </summary>
internal static class PdfVeranlagung
{
    public static byte[] Ausfuellhilfe(ExportKopf kopf, VeranlagungView view)
    {
        ArgumentNullException.ThrowIfNull(kopf);
        ArgumentNullException.ThrowIfNull(view);
        var titel = $"Arbeitnehmerveranlagung {view.Jahr} – Ausfüllhilfe";
        return PdfBericht.Erstellen(kopf, titel, quer: false, column =>
        {
            PdfBericht.Titel(column, titel, kopf, $"Stand {Zeitpunkt(kopf.ExportiertAm)} · Humer Buchhaltung {kopf.Version}");
            PdfBericht.Warnung(column, "Ausfüllhilfe – keine Erklärung. Die Anwendung meldet nichts an das Finanzamt; die Erklärung wird in FinanzOnline abgegeben.");
            foreach (var punkt in view.Vorlaeufig)
            {
                PdfBericht.Info(column, punkt);
            }

            Eingereicht(column, view);
            Kennzahlen(column, view);
            Herleitung(column, view);
            Lohnzettel(column, view);
            TelearbeitUndMobiliar(column, view);
            Pflichtveranlagung(column, view);
            Hinweise(column, view);
        });
    }

    /// <summary>The words of the year for working at home: „Homeoffice“ up to 2024, „Telearbeit“ from 2025, as the form of the year says.</summary>
    private static TelearbeitBegriffe Begriffe(int jahr) =>
        Regelwerke.Exists(jahr) && Regelwerke.ForJahr(jahr).Veranlagung?.Telearbeit is { } regel ? regel.Begriffe : TelearbeitBegriffe.Telearbeit;

    private static void Eingereicht(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Eingereicht is not { } eingereicht)
        {
            return;
        }

        var text = $"Als eingereicht markiert: am {Datum(eingereicht.Einreichung.EingereichtAm)}" +
            (eingereicht.Einreichung.BerichtigtEinreichungId is null ? "." : " (Berichtigung).");
        if (eingereicht.Abweichungen.Count == 0)
        {
            PdfBericht.Info(column, text + " Seither hat sich nichts geändert.");
            return;
        }

        PdfBericht.Warnung(column, text + " Seither hat sich etwas geändert:", box =>
        {
            foreach (var abweichung in eingereicht.Abweichungen)
            {
                box.Item().Text($"{Mit(abweichung.Kennzahl, abweichung.Bezeichnung)}: eingereicht {Euro(abweichung.Eingereicht)}, jetzt {Euro(abweichung.Jetzt)}");
            }
        });
    }

    private static void Kennzahlen(ColumnDescriptor column, VeranlagungView view)
    {
        PdfBericht.Abschnitt(column, "Einzutragen");
        var eintragen = view.Zeilen.Where(zeile => zeile.Kennzahl is not null && zeile.Einzutragen != 0m).ToList();
        if (eintragen.Count == 0)
        {
            PdfBericht.Info(column, "Nichts einzutragen.");
        }
        else
        {
            PdfBericht.Kennzahlen(column, [.. eintragen.Select(zeile => ($"Kennzahl {zeile.Kennzahl} · {zeile.Name}", Euro(zeile.Einzutragen)))]);
        }

        var uebrige = view.Zeilen.Where(zeile => !eintragen.Contains(zeile)).ToList();
        if (uebrige.Count > 0)
        {
            PdfBericht.Tabelle(
                column,
                [new("Zeile", 3.4f), new("Angesetzt", 1f, Rechts: true), new("Warum nicht eintragen", 3f)],
                uebrige.Select(zeile => new PdfZeile([Mit(zeile.Kennzahl, zeile.Name), Euro(zeile.Anzusetzen), Erfassung(zeile.Erfassung)])));
        }

        if (view.Gruppen.Count > 0)
        {
            PdfBericht.Tabelle(
                column,
                [new("Gruppe", 3.4f), new("Angesetzt", 1f, Rechts: true), new("Einzutragen", 1f, Rechts: true)],
                view.Gruppen.Select(gruppe => new PdfZeile([Gruppe(gruppe.Gruppe), Euro(gruppe.Betrag), Euro(gruppe.Einzutragen)])));
        }

        if (view.Werbungskosten is { } werbungskosten)
        {
            PdfBericht.Info(
                column,
                $"Werbungskosten insgesamt {Euro(werbungskosten.Insgesamt)}: auf die Pauschale angerechnet {Euro(werbungskosten.MitAnrechnung)}, " +
                $"Pauschale {Euro(werbungskosten.Pauschale)}, zusätzlich {Euro(werbungskosten.OhneAnrechnung)}, Differenz {Begriffe(view.Jahr).ZurPauschale} {Euro(werbungskosten.TelearbeitDifferenz)}.");
        }
    }

    private static void Herleitung(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Zeilen.Count == 0)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Herleitung je Zeile");
        foreach (var zeile in view.Zeilen)
        {
            PdfBericht.Ueberschrift(column, Mit(zeile.Kennzahl, zeile.Name));
            PdfBericht.Tabelle(
                column,
                [new("Datum", 0.9f), new("Bezeichnung", 3.2f), new("Betrag", 1f, Rechts: true), new("Privat", 0.7f, Rechts: true), new("Angesetzt", 1f, Rechts: true), new("Beleg", 0.6f)],
                zeile.Herleitung.Select(schritt => Schritt(schritt, Begriffe(view.Jahr))));
        }
    }

    private static PdfZeile Schritt(VeranlagungSchrittView schritt, TelearbeitBegriffe wort)
    {
        var summe = schritt.Art is VeranlagungSchrittArt.Summe or VeranlagungSchrittArt.Anzusetzen;
        var leise = schritt.Referenz is null && !summe;
        return new PdfZeile(
            [
                Datum(schritt.Datum),
                Bezeichnung(schritt, wort),
                schritt.Ausgangsbetrag is { } ausgang ? Euro(ausgang) : string.Empty,
                schritt.PrivatanteilProzent is { } prozent and > 0m ? Prozent(prozent) : string.Empty,
                Euro(schritt.Betrag),
                schritt.MitBeleg switch { true => "ja", false => "nein", null => string.Empty },
            ],
            Summe: summe,
            Leise: leise);
    }

    private static string Bezeichnung(VeranlagungSchrittView schritt, TelearbeitBegriffe wort)
    {
        var name = schritt.Referenz?.Bezeichnung;
        return schritt.Art switch
        {
            VeranlagungSchrittArt.Position => name ?? "Position",
            VeranlagungSchrittArt.Abschreibung when schritt.Abschreibung is { } afa =>
                $"{name}: Abschreibung {Euro(afa.Anschaffungskosten)} über {afa.NutzungsdauerJahre.ToString(CultureInfo.InvariantCulture)} Jahre{(afa.HalbesJahr ? ", halbes Jahr" : string.Empty)}, Buchwert Ende {Euro(afa.BuchwertEnde)}",
            VeranlagungSchrittArt.Abschreibung => $"{name}: Abschreibung",
            VeranlagungSchrittArt.Sofortabzug => $"{name}: sofort abgesetzt",
            VeranlagungSchrittArt.Mobiliar => $"{name}: Mobiliar",
            VeranlagungSchrittArt.Summe => "Summe",
            VeranlagungSchrittArt.KuerzungTelearbeit => $"Kürzung um {wort.DiePauschale} (kürzt das Finanzamt)",
            VeranlagungSchrittArt.Hoechstbetrag => "Über dem Höchstbetrag",
            VeranlagungSchrittArt.MobiliarVortrag => "Vortrag aus Vorjahren",
            VeranlagungSchrittArt.MobiliarOhneVoraussetzung => "Ohne Voraussetzung in diesem Jahr, vorgetragen",
            VeranlagungSchrittArt.NichtUnterNull => "Nicht unter 0 €",
            VeranlagungSchrittArt.Anzusetzen => "Angesetzt",
            _ => name ?? string.Empty,
        };
    }

    private static void Lohnzettel(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Lohnzettel is not { } summen)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Lohnzettel");
        PdfBericht.Tabelle(
            column,
            [new("Summe der Lohnzettel", 3.4f), new("Betrag", 1f, Rechts: true)],
            [
                new PdfZeile(["Anzahl", summen.Anzahl.ToString(CultureInfo.InvariantCulture)]),
                new PdfZeile(["Steuerpflichtige Bezüge (Kennzahl 245)", Euro(summen.SteuerpflichtigeBezuege)]),
                new PdfZeile(["Anrechenbare Lohnsteuer (Kennzahl 260)", Euro(summen.AnrechenbareLohnsteuer)]),
                new PdfZeile(["Pendlerpauschale", Euro(summen.Pendlerpauschale)]),
                new PdfZeile(["Pendlereuro", Euro(summen.Pendlereuro)]),
            ]);
    }

    private static void TelearbeitUndMobiliar(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Telearbeit is { } telearbeit)
        {
            var wort = Begriffe(view.Jahr);
            PdfBericht.Abschnitt(column, wort.Name);
            PdfBericht.Tabelle(
                column,
                [new(wort.Pauschale, 3.4f), new("Wert", 1f, Rechts: true)],
                [
                    new PdfZeile([$"{wort.Tage} laut Lohnzettel", telearbeit.Telearbeitstage.ToString(CultureInfo.InvariantCulture)]),
                    new PdfZeile(["Anrechenbare Tage", telearbeit.AnrechenbareTage.ToString(CultureInfo.InvariantCulture)]),
                    new PdfZeile(["Pauschale", Euro(telearbeit.Pauschale)]),
                    new PdfZeile(["Vom Arbeitgeber steuerfrei", Euro(telearbeit.VomArbeitgeberSteuerfrei)]),
                    new PdfZeile(["Differenz (zieht das Finanzamt ab)", Euro(telearbeit.Differenz)]),
                    new PdfZeile(["Kürzung digitaler Arbeitsmittel", Euro(telearbeit.KuerzungDigitaleArbeitsmittel)]),
                ]);
        }

        if (view.Mobiliar is { } mobiliar && (mobiliar.AufwandDesJahres != 0m || mobiliar.VortragAusVorjahren != 0m))
        {
            PdfBericht.Abschnitt(column, "Ergonomisches Mobiliar");
            PdfBericht.Tabelle(
                column,
                [new("Mobiliar", 3.4f), new("Betrag", 1f, Rechts: true)],
                [
                    new PdfZeile([$"Vortrag aus Vorjahren ({Quelle(mobiliar)})", Euro(mobiliar.VortragAusVorjahren)]),
                    new PdfZeile(["Aufwand des Jahres", Euro(mobiliar.AufwandDesJahres)]),
                    new PdfZeile(["Angesetzt", Euro(mobiliar.Anzusetzen)]),
                    new PdfZeile(["Vortrag ins Folgejahr", Euro(mobiliar.VortragInsFolgejahr)], Summe: true),
                ]);
        }
    }

    private static void Pflichtveranlagung(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Pflichtveranlagung is not { } pflicht)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Pflichtveranlagung und Fristen");
        PdfBericht.Ueberschrift(column, pflicht.Text);
        foreach (var grund in pflicht.Gruende)
        {
            column.Item().Text($"• {grund.Text} ({grund.Fundstelle})");
        }

        PdfBericht.Tabelle(
            column,
            [new("Frist", 3.4f), new("Tag", 1f, Rechts: true)],
            [
                new PdfZeile(["Erklärung auf Papier", Datum(pflicht.AbgabePapier)]),
                new PdfZeile(["Erklärung über FinanzOnline", Datum(pflicht.AbgabeElektronisch)]),
                new PdfZeile(["Antrag ohne Pflicht spätestens", Datum(pflicht.AntragBis)]),
                new PdfZeile(["Maßgeblich", Datum(pflicht.Frist)], Summe: true),
            ]);
        if (view.Nebeneinkuenfte is { Summe: not 0m } neben)
        {
            PdfBericht.Info(column, $"Nebeneinkünfte {Euro(neben.Summe)}, Veranlagungsfreibetrag {Euro(neben.Freibetrag)}, steuerpflichtig {Euro(neben.Steuerpflichtig)}.");
        }
    }

    private static void Hinweise(ColumnDescriptor column, VeranlagungView view)
    {
        if (view.Hinweise.Count == 0 && view.OhneZeile.Anzahl == 0 && view.NichtBezahlt.Anzahl == 0)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Hinweise");
        foreach (var hinweis in view.Hinweise.OrderBy(hinweis => hinweis.Schwere == PruefSchwere.BitteAnsehen ? 0 : 1))
        {
            column.Item().Text($"• {hinweis.Text}");
        }

        if (view.NichtBezahlt.Anzahl > 0)
        {
            PdfBericht.Info(column, $"{Anzahl(view.NichtBezahlt.Anzahl, "Buchung", "Buchungen")} des Jahres ({Euro(view.NichtBezahlt.Summe)}) {(view.NichtBezahlt.Anzahl == 1 ? "ist" : "sind")} noch nicht bezahlt und {(view.NichtBezahlt.Anzahl == 1 ? "zählt" : "zählen")} erst im Jahr der Zahlung. Bitte den Zahltag bei der Buchung eintragen.");
        }

        if (view.OhneZeile.Anzahl > 0)
        {
            PdfBericht.Info(column, $"{Anzahl(view.OhneZeile.Anzahl, "Buchung", "Buchungen")} des Jahres ({Euro(view.OhneZeile.Summe)}) haben eine Kategorie ohne Zeile der Veranlagung und zählen nicht mit.");
        }
    }

    private static string Mit(string? kennzahl, string name) => kennzahl is null ? name : $"{kennzahl} · {name}";

    private static string Quelle(MobiliarView mobiliar) => mobiliar.VortragQuelle switch
    {
        MobiliarVortragQuelle.Eingegeben => "eingegeben",
        MobiliarVortragQuelle.AusVorjahr when mobiliar.VortragAusEinreichung => $"aus der Einreichung {mobiliar.VortragAusJahr?.ToString(CultureInfo.InvariantCulture)}",
        MobiliarVortragQuelle.AusVorjahr => $"aus {mobiliar.VortragAusJahr?.ToString(CultureInfo.InvariantCulture)}",
        _ => "keiner",
    };

    private static string Erfassung(VeranlagungErfassung erfassung) => erfassung switch
    {
        VeranlagungErfassung.AutomatischUebermittelt => "Übermittelt der Empfänger selbst.",
        VeranlagungErfassung.AndereErklaerung => "Gehört nicht in die L 1.",
        VeranlagungErfassung.EintragenWennNichtImLohnzettel => "Nur, soweit nicht am Lohnzettel berücksichtigt.",
        _ => "Nichts einzutragen.",
    };

    private static string Gruppe(VeranlagungGruppe gruppe) => gruppe switch
    {
        VeranlagungGruppe.Werbungskosten => "Werbungskosten",
        VeranlagungGruppe.Sonderausgaben => "Sonderausgaben",
        VeranlagungGruppe.AussergewoehnlicheBelastungen => "Außergewöhnliche Belastungen",
        VeranlagungGruppe.Einkuenfte => "Nebeneinkünfte",
        _ => gruppe.ToString(),
    };
}
