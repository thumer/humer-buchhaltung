using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using QuestPDF.Fluent;
using static HumerBuchhaltung.Infrastructure.Export.ExportText;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// One PDF per evaluation, for filing and for handing to someone: the Einnahmen-Ausgaben-Rechnung
/// (with the justification beside each expense when asked), the UVA of one period, the
/// Anlagenverzeichnis with the plan of each Wirtschaftsgut as an annex. Every figure is the
/// service's; the sums shown are the services' sums.
/// </summary>
internal static class PdfAuswertungen
{
    private const string AbschreibungZeile = EinnahmenAusgabenRechnung.AbschreibungZeile;

    // --- Einnahmen-Ausgaben-Rechnung -------------------------------------------------------------

    public static byte[] EinnahmenAusgaben(ExportKopf kopf, EinnahmenAusgabenView rechnung, bool mitBegruendungen, Func<EinnahmenAusgabenPostenView, string> begruendung)
    {
        var titel = $"Einnahmen-Ausgaben-Rechnung {kopf.Jahr}";
        return PdfBericht.Erstellen(kopf, titel, quer: false, column =>
        {
            PdfBericht.Titel(column, titel, kopf, mitBegruendungen ? "mit der Begründung jeder Ausgabe" : string.Empty);
            if (!rechnung.Vollstaendig)
            {
                PdfBericht.Warnung(column, $"Vorläufig: {ExportText.Anzahl(rechnung.NichtZugeordnet.Count, "Posten ist", "Posten sind")} keiner Zeile zugeordnet (siehe am Ende). Das Ergebnis kann sich noch ändern.");
            }

            PdfBericht.Kennzahlen(column,
            [
                ("Einnahmen", Euro(rechnung.SummeEinnahmen)),
                ("Ausgaben", Euro(rechnung.SummeAusgaben)),
                ("Abschreibung (AfA)", Euro(rechnung.SummeAbschreibung)),
                (rechnung.Ergebnis < 0m ? "Ergebnis (Verlust)" : "Ergebnis (Gewinn)", Euro(rechnung.Ergebnis)),
                ($"Grundfreibetrag ({Prozent(rechnung.Grundfreibetrag.Prozent)} von {Euro(rechnung.Grundfreibetrag.Bemessungsgrundlage)})", Euro(rechnung.Grundfreibetrag.Betrag)),
                ("Ergebnis nach Grundfreibetrag", Euro(rechnung.ErgebnisNachGrundfreibetrag)),
            ]);
            PdfBericht.Info(column, $"Abgezogen ist nur der Grundfreibetrag, kein investitionsbedingter Gewinnfreibetrag: {Prozent(rechnung.Grundfreibetrag.Prozent)} des Gewinns, bemessen höchstens von {Euro(rechnung.Grundfreibetrag.HoechstBemessungsgrundlage)} für den ganzen Betrieb; bei einem Verlust keiner.");
            if (ExportText.AusgabenBasis(rechnung.Vorsteuerabzug) is { } basis)
            {
                PdfBericht.Info(column, basis);
            }

            var spalte = ExportText.BetragSpalte(rechnung.Vorsteuerabzug);

            Verteilung(column, rechnung.Verteilung);
            NachAnlage(column, rechnung.NachAnlage);

            PdfBericht.Abschnitt(column, "Einnahmen");
            foreach (var zeile in rechnung.Zeilen.Where(zeile => zeile.Art == KategorieKind.Einnahme))
            {
                Zeile(column, zeile, begruendung: null, spalte);
            }

            PdfBericht.Tabelle(column, [new("Summe Einnahmen", 5), new(string.Empty, 1, Rechts: true)], [new([string.Empty, Euro(rechnung.SummeEinnahmen)], Summe: true)]);

            PdfBericht.Abschnitt(column, "Ausgaben");
            foreach (var zeile in rechnung.Zeilen.Where(zeile => zeile.Art == KategorieKind.Ausgabe && zeile.Code != AbschreibungZeile))
            {
                Zeile(column, zeile, mitBegruendungen ? begruendung : null, spalte);
            }

            PdfBericht.Tabelle(column, [new("Summe Ausgaben", 5), new(string.Empty, 1, Rechts: true)], [new([string.Empty, Euro(rechnung.SummeAusgaben)], Summe: true)]);

            PdfBericht.Abschnitt(column, "Abschreibung (AfA)");
            if (rechnung.Zeilen.FirstOrDefault(zeile => zeile.Code == AbschreibungZeile) is { } afa)
            {
                Zeile(column, afa, mitBegruendungen ? begruendung : null, spalte, ueberschrift: false);
            }

            NichtEnthalten(column, rechnung);
        });
    }

    private static void Zeile(ColumnDescriptor column, EinnahmenAusgabenZeileView zeile, Func<EinnahmenAusgabenPostenView, string>? begruendung, string spalte, bool ueberschrift = true)
    {
        if (ueberschrift)
        {
            PdfBericht.Ueberschrift(column, zeile.Bezeichnung);
        }

        if (zeile.Posten.Count == 0)
        {
            PdfBericht.Info(column, $"Keine Posten. Summe {Euro(zeile.Summe)}");
            return;
        }

        List<PdfSpalte> spalten = begruendung is null
            ? [new("Datum", 1.15f), new("Name", 2.4f), new("Art", 3.2f), new("Beleg-Nr.", 1.5f), new(spalte, 1.4f, Rechts: true)]
            : [new("Datum", 1.15f), new("Name", 2f), new("Art", 2.3f), new(spalte, 1.3f, Rechts: true), new("Begründung", 3.6f)];
        var zeilen = zeile.Posten.Select(posten =>
        {
            var art = posten.Text + Anmerkung(posten);
            return begruendung is null
                ? new PdfZeile([Datum(posten.Datum ?? posten.Belegdatum), posten.Partner ?? posten.Anlage ?? string.Empty, art, posten.Belegnummer ?? string.Empty, Betrag(posten.Betrag)])
                : new PdfZeile([Datum(posten.Datum ?? posten.Belegdatum), posten.Partner ?? posten.Anlage ?? string.Empty, art, Betrag(posten.Betrag), begruendung(posten)]);
        }).ToList();
        zeilen.Add(begruendung is null
            ? new PdfZeile([string.Empty, $"Summe {zeile.Bezeichnung}", string.Empty, string.Empty, Betrag(zeile.Summe)], Summe: true)
            : new PdfZeile([string.Empty, $"Summe {zeile.Bezeichnung}", string.Empty, Betrag(zeile.Summe), string.Empty], Summe: true));
        PdfBericht.Tabelle(column, spalten, zeilen);
    }

    /// <summary>What a reader must know about an item beside its text: Storno, private share, notes.</summary>
    private static string Anmerkung(EinnahmenAusgabenPostenView posten)
    {
        var hinweise = Hinweise(posten.Storno, posten.Netto, posten.PrivatanteilProzent, posten.Hinweise);
        return hinweise.Length == 0 ? string.Empty : $" ({hinweise})";
    }

    private static void Verteilung(ColumnDescriptor column, GewinnverteilungView verteilung)
    {
        if (verteilung.Anteile.Count == 0)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Aufteilung auf die Beteiligten");
        if (verteilung.Unterjaehrig)
        {
            PdfBericht.Info(column, "Die Anteile haben sich im Jahr geändert; das Ergebnis ist nach Tagen aufgeteilt: " +
                string.Join("; ", verteilung.Abschnitte.Select(abschnitt => $"{Datum(abschnitt.Von)} bis {Datum(abschnitt.Bis)} ({abschnitt.Tage} Tage) {string.Join(", ", abschnitt.Anteile.Select(anteil => $"{anteil.Name} {Prozent(anteil.Prozent)}"))}")));
        }

        var einAbschnitt = !verteilung.Unterjaehrig && verteilung.Abschnitte.Count == 1 ? verteilung.Abschnitte[0] : null;
        PdfBericht.Tabelle(
            column,
            [new("Name", 2.6f), new("Anteil", 0.9f, Rechts: true), new("Ergebnis", 1.5f, Rechts: true), new("Grundfreibetrag", 1.5f, Rechts: true), new("Nach Grundfreibetrag", 1.7f, Rechts: true)],
            verteilung.Anteile.Select(anteil => new PdfZeile(
            [
                anteil.Name,
                einAbschnitt?.Anteile.FirstOrDefault(entry => entry.PersonId == anteil.PersonId) is { } prozent ? Prozent(prozent.Prozent) : string.Empty,
                Euro(anteil.Betrag),
                anteil.Grundfreibetrag > 0m ? Euro(anteil.Grundfreibetrag) : "–",
                Euro(anteil.NachGrundfreibetrag),
            ])));
        PdfBericht.Info(column, "Der Grundfreibetrag des Betriebs ist nach den Anteilen am Gewinn aufgeteilt; zusammen ergeben die Teile genau den Betrag oben.");
    }

    private static void NachAnlage(ColumnDescriptor column, IReadOnlyList<AnlagenErgebnisView> anlagen)
    {
        if (anlagen.Count == 0)
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Ergebnis nach Anlage");
        PdfBericht.Tabelle(
            column,
            [new("Anlage", 3), new("Einnahmen", 1.3f, Rechts: true), new("Ausgaben", 1.3f, Rechts: true), new("AfA", 1.3f, Rechts: true), new("Ergebnis", 1.3f, Rechts: true)],
            anlagen.Select(anlage => new PdfZeile([anlage.Anlage ?? "Ohne Anlage", Betrag(anlage.Einnahmen), Betrag(anlage.Ausgaben), Betrag(anlage.Abschreibung), Betrag(anlage.Ergebnis)])));
    }

    private static void NichtEnthalten(ColumnDescriptor column, EinnahmenAusgabenView rechnung)
    {
        var listen = new (string Titel, IReadOnlyList<(EinnahmenAusgabenPostenView Posten, string Hinweis)> Posten)[]
        {
            ("Keiner Zeile zugeordnet – bitte die Kategorie prüfen", [.. rechnung.NichtZugeordnet.Select(entry => (entry.Posten, Grund(entry.Grund)))]),
            ("Nicht angesetzt – bewusst, zur Information (die Rechnung ist damit vollständig)", [.. rechnung.NichtAngesetzt.Select(entry => (entry.Posten, entry.Kostenart))]),
            ("Anschaffungen von Wirtschaftsgütern (zählen über die Abschreibung)", [.. rechnung.Anlagenzugaenge.Select(posten => (posten, string.Empty))]),
            ("Bis Jahresende nicht bezahlt (zählen im Jahr der Zahlung)", [.. rechnung.NichtBezahlt.Select(posten => (posten, string.Empty))]),
            ("Vorschläge, noch nicht bestätigt (zählen erst nach der Bestätigung)", [.. rechnung.Vorschlaege.Select(posten => (posten, string.Empty))]),
        };
        if (listen.All(liste => liste.Posten.Count == 0))
        {
            return;
        }

        PdfBericht.Abschnitt(column, "Nicht in der Rechnung enthalten");
        foreach (var (titel, posten) in listen.Where(liste => liste.Posten.Count > 0))
        {
            PdfBericht.Ueberschrift(column, titel);
            PdfBericht.Tabelle(
                column,
                [new("Datum", 1.15f), new("Name", 2.4f), new("Art", 3.2f), new("Beleg-Nr.", 1.5f), new(ExportText.BetragSpalte(rechnung.Vorsteuerabzug), 1.4f, Rechts: true)],
                posten.Select(entry => new PdfZeile(
                    [Datum(entry.Posten.Datum ?? entry.Posten.Belegdatum), entry.Posten.Partner ?? string.Empty, entry.Posten.Text + (entry.Hinweis.Length > 0 ? $" ({entry.Hinweis})" : string.Empty), entry.Posten.Belegnummer ?? string.Empty, Betrag(entry.Posten.Betrag)],
                    Leise: true)));
        }
    }

    // --- UVA -------------------------------------------------------------------------------------

    public static byte[] Uva(ExportKopf kopf, UvaAuswertungView periode, IReadOnlyDictionary<(Guid BuchungId, int Nr), PositionAngaben> positionen)
    {
        var zeitraum = periode.Zeitraum;
        var gemeldet = zeitraum.Gemeldet;
        var kennzahlen = gemeldet is not null ? periode.Gemeldet : periode.Kennzahlen;
        var titel = $"Umsatzsteuervoranmeldung {zeitraum.Bezeichnung}";
        return PdfBericht.Erstellen(kopf, titel, quer: false, column =>
        {
            PdfBericht.Titel(
                column,
                titel,
                kopf,
                [
                    $"Zeitraum {Datum(zeitraum.Von)} bis {Datum(zeitraum.Bis)} · fällig am {Datum(zeitraum.FaelligAm)}",
                    gemeldet is not null
                        ? $"{Stand(zeitraum)}, erfasst von {gemeldet.ErfasstVon} am {Zeitpunkt(BuchungenQuery.InAustria(gemeldet.ErfasstAm))}. Die Zahlen sind die gemeldeten."
                        : $"{Stand(zeitraum)}. Die Zahlen ergeben sich aus den Buchungen zum Zeitpunkt des Exports.",

                    // Calmly, beside the figures: what of the rule set of the year is still provisional, and how a negative
                    // figure is reported.
                    .. periode.Vorlaeufig ?? [],
                    .. periode.Hinweise ?? [],
                ]);

            if (zeitraum.Abweichung)
            {
                PdfBericht.Warnung(column, "Die Buchungen ergeben heute andere Zahlen als gemeldet.", box =>
                {
                    PdfBericht.Tabelle(
                        box,
                        [new("Kennzahl", 0.8f), new("Bezeichnung", 3.4f), new("Gemeldet", 1.2f, Rechts: true), new("Heute", 1.2f, Rechts: true), new("Differenz", 1.2f, Rechts: true)],
                        periode.Abweichungen.Select(abweichung => new PdfZeile([abweichung.Nummer, abweichung.Label, Betrag(abweichung.Gemeldet), Betrag(abweichung.Heute), Betrag(abweichung.Differenz)])));
                    box.Item().Text("Eine Berichtigung meldet die heutigen Zahlen; bis dahin gelten die gemeldeten.").FontColor(PdfBericht.Warning);
                });
            }

            var ergebnis = gemeldet?.Ergebnis ?? periode.Ergebnis;
            PdfBericht.Abschnitt(column, gemeldet is not null ? "Kennzahlen wie gemeldet" : "Kennzahlen");
            PdfBericht.Tabelle(
                column,
                [new("Kennzahl", 0.8f), new("Bezeichnung", 4.2f), new("Betrag", 1.3f, Rechts: true), new("Steuer", 1.3f, Rechts: true)],
                kennzahlen.Select(kennzahl => new PdfZeile([kennzahl.Nummer, kennzahl.Label, Betrag(kennzahl.Betrag), kennzahl.Steuer is { } steuer ? Betrag(steuer) : string.Empty])));
            if (ergebnis is not null)
            {
                PdfBericht.Kennzahlen(column, [("Ergebnis", Ergebnis(ergebnis))]);
            }

            foreach (var (nummer, titel, summeLabel) in ExcelMappe.UvaEinnahmenAbschnitte)
            {
                if (kennzahlen.FirstOrDefault(kennzahl => kennzahl.Nummer == nummer) is not { } gesamt || (nummer != "000" && gesamt.Posten.Count == 0))
                {
                    continue;
                }

                PdfBericht.Abschnitt(column, titel);
                var zeilen = gesamt.Posten.Select(posten =>
                {
                    var position = positionen.GetValueOrDefault((posten.BuchungId, posten.PositionNr));
                    return new PdfZeile([Datum(posten.Datum), posten.PartnerName, posten.Bezeichnung, posten.Belegnummer, Betrag(posten.Betrag), position?.SatzProzent is { } satz ? Prozent(satz) : string.Empty, position is null ? string.Empty : Betrag(position.Umsatzsteuer)]);
                }).ToList();
                zeilen.Add(new PdfZeile([string.Empty, $"{summeLabel} (Kennzahl {gesamt.Nummer})", string.Empty, string.Empty, Betrag(gesamt.Betrag), string.Empty, string.Empty], Summe: true));
                PdfBericht.Tabelle(column, UvaSpalten(), zeilen);
            }

            foreach (var vorsteuer in kennzahlen.Where(kennzahl => kennzahl.Rolle == UvaKennzahlRole.Vorsteuer))
            {
                PdfBericht.Abschnitt(column, vorsteuer.Nummer == "060" ? $"Ausgaben mit Vorsteuer (Kennzahl {vorsteuer.Nummer})" : $"{vorsteuer.Label} (Kennzahl {vorsteuer.Nummer})");
                var zeilen = vorsteuer.Posten.Select(posten =>
                {
                    var position = positionen.GetValueOrDefault((posten.BuchungId, posten.PositionNr));
                    var privat = position?.PrivatanteilProzent is { } anteil and > 0m ? $" (ohne {Prozent(anteil)} Privatanteil{(position.Erwerb ? " der Erwerbsteuer" : string.Empty)})" : string.Empty;
                    return new PdfZeile([Datum(posten.Datum), posten.PartnerName, posten.Bezeichnung + privat, posten.Belegnummer, position is null ? string.Empty : Betrag(position.Netto), position?.SatzProzent is { } satz ? Prozent(satz) : string.Empty, Betrag(posten.Betrag)]);
                }).ToList();
                zeilen.Add(new PdfZeile([string.Empty, $"Vorsteuer (Kennzahl {vorsteuer.Nummer})", string.Empty, string.Empty, string.Empty, string.Empty, Betrag(vorsteuer.Betrag)], Summe: true));
                PdfBericht.Tabelle(column, UvaSpalten(), zeilen);
            }

            if (periode.Nachtraege.Count > 0)
            {
                PdfBericht.Abschnitt(column, "In keiner Meldung enthalten");
                PdfBericht.Tabelle(
                    column,
                    [new("Datum", 1.1f), new("Name", 2.2f), new("Art", 3f), new("Beleg-Nr.", 1.4f), new("Brutto", 1.3f, Rechts: true)],
                    periode.Nachtraege.Select(posten => new PdfZeile([Datum(posten.Datum), posten.PartnerName, posten.Bezeichnung, posten.Belegnummer, Betrag(posten.Betrag)])));
            }

            if (periode.Meldungen.Count > 0)
            {
                PdfBericht.Abschnitt(column, "Meldungen");
                PdfBericht.Tabelle(
                    column,
                    [new("Gemeldet am", 1.2f), new("Art", 1.3f), new("Erfasst", 3.4f), new("Ergebnis", 2f, Rechts: true)],
                    periode.Meldungen.Select(meldung => new PdfZeile(
                        [Datum(meldung.GemeldetAm), meldung.Berichtigung ? "Berichtigung" : "Erstmeldung", $"von {meldung.ErfasstVon} am {Zeitpunkt(BuchungenQuery.InAustria(meldung.ErfasstAm))}", Ergebnis(meldung.Ergebnis)])));
            }
        });
    }

    private static List<PdfSpalte> UvaSpalten() =>
        [new("Datum", 1.1f), new("Name", 2.1f), new("Art", 2.7f), new("Beleg-Nr.", 1.3f), new("Netto", 1.2f, Rechts: true), new("Satz", 0.7f, Rechts: true), new("Steuer", 1.1f, Rechts: true)];

    // --- Anlagenverzeichnis ----------------------------------------------------------------------

    public static byte[] Anlagenverzeichnis(ExportKopf kopf, AnlagenverzeichnisJahr verzeichnis, IReadOnlyList<AnlageExport> anlagen)
    {
        var jahr = kopf.Jahr;
        var titel = $"Anlagenverzeichnis {jahr}";
        var imVerzeichnis = anlagen.Where(anlage => anlage.Eintrag.Zeile.ImVerzeichnis).ToList();
        return PdfBericht.Erstellen(kopf, titel, quer: true, column =>
        {
            PdfBericht.Titel(column, titel, kopf, verzeichnis.Abgeschlossen ? "Das Jahr ist abgeschlossen (Buchungen festgeschrieben)." : string.Empty);
            var zeilen = imVerzeichnis.Select((anlage, index) =>
            {
                var zeile = anlage.Eintrag.Zeile;
                return new PdfZeile(
                [
                    (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    anlage.Eintrag.Bezeichnung,
                    anlage.Lieferant ?? string.Empty,
                    Datum(anlage.Eintrag.Inbetriebnahme),
                    anlage.Eintrag.NutzungsdauerJahre.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Betrag(zeile.Anschaffungskosten),
                    Betrag(zeile.BuchwertBeginn),
                    Betrag(zeile.Zugang),
                    Betrag(zeile.Abschreibung),
                    Betrag(zeile.Abgang),
                    Betrag(zeile.BuchwertEnde),
                    ExportText.AnlageHinweis(anlage.Eintrag),
                ]);
            }).ToList();
            var summen = verzeichnis.Summen;
            zeilen.Add(new PdfZeile(
                [string.Empty, "Summe", string.Empty, string.Empty, string.Empty, Betrag(summen.Anschaffungskosten), Betrag(summen.BuchwertBeginn), Betrag(summen.Zugang), Betrag(summen.Abschreibung), Betrag(summen.Abgang), Betrag(summen.BuchwertEnde), string.Empty],
                Summe: true));
            PdfBericht.Tabelle(
                column,
                [
                    new("Lfd. Nr.", 0.5f), new("Bezeichnung des Anlagegutes", 2.3f), new("Lieferant", 2f), new("Inbetrieb- nahme", 1.15f),
                    new("ND", 0.45f, Rechts: true), new("Anschaffungs- kosten", 1.2f, Rechts: true), new($"Buchwert 01.01.{jahr}", 1.2f, Rechts: true),
                    new($"Zugang {jahr}", 1.05f, Rechts: true), new($"AfA {jahr}", 1.05f, Rechts: true), new("Rest- buchwert Abgang", 1.15f, Rechts: true),
                    new($"Buchwert 31.12.{jahr}", 1.2f, Rechts: true), new("Hinweis", 1.6f),
                ],
                zeilen);
            PdfBericht.Info(column, "ND = Nutzungsdauer in Jahren. Buchwert 01.01. + Zugang − AfA − Restbuchwert ausgeschiedener Anlagen = Buchwert 31.12.");

            if (verzeichnis.EndetBald.Count > 0)
            {
                PdfBericht.Info(column, "Abschreibung endet bald: " + string.Join("; ", verzeichnis.EndetBald.Select(gut => $"{gut.Bezeichnung} ({gut.LetztesJahr})")));
            }

            column.Item().PageBreak();
            PdfBericht.Abschnitt(column, "Anhang: Abschreibungspläne");
            for (var index = 0; index < imVerzeichnis.Count; index++)
            {
                Plan(column, index + 1, imVerzeichnis[index], jahr);
            }
        });
    }

    private static void Plan(ColumnDescriptor column, int nummer, AnlageExport anlage, int jahr)
    {
        // Heading, facts and the first years start on one page; a long plan (a useful life of up to
        // 100 years) runs on over the next pages, its table repeating the column header.
        column.Item().EnsureSpace(150).Column(block =>
        {
            block.Spacing(4);
            PdfBericht.Ueberschrift(block, $"{nummer}. {anlage.Eintrag.Bezeichnung}");
            if (anlage.Detail is not { } detail)
            {
                PdfBericht.Info(block, "Kein Plan verfügbar.");
                return;
            }

            var plan = detail.Plan;
            var fakten = new List<string>
            {
                $"Anschaffungskosten {Euro(detail.Stand.Data.Anschaffungskosten ?? 0m)}",
                $"Inbetriebnahme {Datum(anlage.Eintrag.Inbetriebnahme)}",
                $"Nutzungsdauer {anlage.Eintrag.NutzungsdauerJahre} Jahre",
                $"Jahresbetrag {Euro(plan.Jahresbetrag)}",
            };
            if (plan.HalbeAbschreibungImErstenJahr)
            {
                fakten.Add("im ersten Jahr halbe AfA (Halbjahresregel)");
            }

            if (plan.Abweichung is { } abweichung)
            {
                fakten.Add($"übernommen mit Buchwert {Euro(abweichung.Uebernommen)} zum 31.12.{abweichung.Jahr}, berechnet {Euro(abweichung.Berechnet)}");
            }

            if (plan.Abgang is { } abgang)
            {
                fakten.Add($"Abgang am {Datum(abgang.Datum)}, Restbuchwert {Euro(abgang.Restbuchwert)}");
            }

            PdfBericht.Info(block, string.Join(" · ", fakten));
            PdfBericht.Tabelle(
                block,
                [new("Jahr", 0.7f), new("Buchwert 01.01.", 1.3f, Rechts: true), new("Zugang", 1.2f, Rechts: true), new("AfA", 1.2f, Rechts: true), new("Abgang", 1.2f, Rechts: true), new("Buchwert 31.12.", 1.3f, Rechts: true), new("Kumuliert", 1.3f, Rechts: true), new(string.Empty, 2.2f)],
                plan.Jahre.Select(eintrag => new PdfZeile(
                    [
                        eintrag.Jahr.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Betrag(eintrag.BuchwertBeginn),
                        Betrag(eintrag.Zugang),
                        Betrag(eintrag.Abschreibung),
                        Betrag(eintrag.Abgang),
                        Betrag(eintrag.BuchwertEnde),
                        Betrag(eintrag.Kumuliert),
                        eintrag.Jahr == jahr ? "dieses Verzeichnis" : eintrag.Rekonstruiert ? "vor der Übernahme, nur zur Anzeige" : string.Empty,
                    ],
                    Summe: eintrag.Jahr == jahr,
                    Leise: eintrag.Rekonstruiert)));
        });
    }
}
