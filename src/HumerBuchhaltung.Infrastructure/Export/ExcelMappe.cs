using ClosedXML.Excel;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Regelwerk;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// The workbook of a year in the layout of the family's own workbooks: a cover sheet, the
/// Einnahmen-Ausgaben-Rechnung (and, when asked, the expenses with their justification as in their
/// second file), one sheet per Voranmeldungszeitraum as in their quarterly workbook, and the
/// Anlagenverzeichnis after the chamber's form.
/// </summary>
/// <remarks>
/// Every amount is a figure of the evaluation services. A sum that is by definition the sum of the
/// rows above it is written as a formula, as in the familiar workbook, so that it can be checked in
/// Excel; everything else (Kennzahlen as reported, the result of a UVA, the shares of the partners) is
/// the service's value. The cover sheet sets the service's figures beside the sheets' sums with
/// their difference, so that a reader sees in Excel itself that both agree. A test proves it.
/// </remarks>
internal static class ExcelMappe
{
    public const string BlattUebersicht = "Übersicht";
    public const string BlattEinnahmenAusgaben = "Einnahmen-Ausgaben";
    public const string BlattBegruendungen = "Begründungen";
    public const string BlattAnlagenverzeichnis = "Anlagenverzeichnis";

    private const string AbschreibungZeile = EinnahmenAusgabenRechnung.AbschreibungZeile;

    public static byte[] Auswertungen(Jahresdaten daten)
    {
        using var workbook = new XLWorkbook();
        Eigenschaften(workbook, daten.Kopf, $"Jahresauswertung {daten.Kopf.Jahr}");
        var uebersicht = workbook.AddWorksheet(BlattUebersicht);
        var ea = EinnahmenAusgaben(workbook.AddWorksheet(BlattEinnahmenAusgaben), daten);
        if (daten.MitBegruendungen)
        {
            Begruendungen(workbook.AddWorksheet(BlattBegruendungen), daten);
        }

        var uva = daten.Uva.Select(periode => Uva(workbook.AddWorksheet(ExportText.UvaBlatt(periode.Zeitraum)), daten, periode)).ToList();
        var anlagen = Anlagenverzeichnis(workbook.AddWorksheet(BlattAnlagenverzeichnis), daten);
        Uebersicht(uebersicht, daten, ea, uva, anlagen, [.. workbook.Worksheets.Select(sheet => sheet.Name)]);
        return Speichern(workbook);
    }

    // --- Einnahmen-Ausgaben-Rechnung -------------------------------------------------------------

    /// <summary>Where the sums of the statement stand, for the cover sheet.</summary>
    internal sealed record EaZellen(ExcelBlatt Blatt, string Einnahmen, string Ausgaben, string Abschreibung, string Ergebnis, string Grundfreibetrag, string NachGrundfreibetrag);

    private static EaZellen EinnahmenAusgaben(IXLWorksheet sheet, Jahresdaten daten)
    {
        var rechnung = daten.Rechnung;
        var blatt = new ExcelBlatt(sheet, ("Datum", 11), ("Name", 26), ("Art", 34), (ExportText.BetragSpalte(rechnung.Vorsteuerabzug), 13), ("Beleg-Nr.", 18), ("Anlage", 24), ("Hinweis", 44)).Rechts(4);
        blatt.Kopf($"Einnahmen-Ausgaben-Rechnung {daten.Kopf.Jahr}", daten.Kopf);
        if (!rechnung.Vollstaendig)
        {
            blatt.Warnung($"Achtung: {ExportText.Anzahl(rechnung.NichtZugeordnet.Count, "Posten ist", "Posten sind")} keiner Zeile zugeordnet (siehe unten). Das Ergebnis ist vorläufig.");
        }

        if (ExportText.AusgabenBasis(rechnung.Vorsteuerabzug) is { } basis)
        {
            blatt.Info(basis);
        }

        blatt.Leerzeile();
        var kopfzeile = blatt.Spaltenkopf();
        blatt.Sheet.Column(7).Style.Alignment.WrapText = true;

        blatt.Abschnitt("Einnahmen");
        var einnahmen = rechnung.Zeilen.Where(zeile => zeile.Art == KategorieKind.Einnahme).Select(zeile => Zeile(blatt, zeile, nachAnlage: true)).ToList();
        var summeEinnahmen = blatt.Rechenzeile("Summe Einnahmen", 4, Addiert(einnahmen), fett: true, doppelt: true);
        blatt.Leerzeile();

        blatt.Abschnitt("Ausgaben");
        var ausgaben = rechnung.Zeilen
            .Where(zeile => zeile.Art == KategorieKind.Ausgabe && zeile.Code != AbschreibungZeile)
            .Select(zeile => Zeile(blatt, zeile, nachAnlage: false))
            .ToList();
        var summeAusgaben = blatt.Rechenzeile("Summe Ausgaben", 4, Addiert(ausgaben), fett: true, doppelt: true);
        blatt.Leerzeile();

        blatt.Abschnitt("Abschreibung (AfA)");
        var afa = rechnung.Zeilen.FirstOrDefault(zeile => zeile.Code == AbschreibungZeile);
        var ersteAfa = blatt.Zeile;
        foreach (var posten in afa?.Posten ?? [])
        {
            PostenZeile(blatt, posten);
        }

        var summeAfa = blatt.Summe("Summe Abschreibung", 4, ersteAfa, blatt.Zeile - 1, doppelt: true);
        blatt.Leerzeile();

        blatt.Abschnitt($"Ergebnis {daten.Kopf.Jahr}");
        blatt.Rechenzeile("Einnahmen", 4, $"={summeEinnahmen}");
        blatt.Rechenzeile("abzüglich Ausgaben", 4, $"={summeAusgaben}");
        blatt.Rechenzeile("abzüglich Abschreibung (AfA)", 4, $"={summeAfa}");
        var ergebnis = blatt.Rechenzeile(rechnung.Ergebnis < 0m ? "Ergebnis (Verlust)" : "Ergebnis (Gewinn)", 4, $"={summeEinnahmen}-{summeAusgaben}-{summeAfa}", fett: true, doppelt: true);

        // The Grundfreibetrag as the application calculated it (15 % of the profit up to the highest base, for the whole
        // Mandant), then the result after it as a formula.
        var freibetrag = rechnung.Grundfreibetrag;
        blatt.Text(1, $"abzüglich Grundfreibetrag ({ExportText.Prozent(freibetrag.Prozent)} von {ExportText.Euro(freibetrag.Bemessungsgrundlage)})");
        blatt.Betrag(4, freibetrag.Betrag);
        blatt.Text(7, $"Nur der Grundfreibetrag, ohne investitionsbedingten Gewinnfreibetrag; Bemessung höchstens {ExportText.Euro(freibetrag.HoechstBemessungsgrundlage)} für den ganzen Betrieb, kein Freibetrag bei Verlust.", umbrechen: true);
        var grundfreibetrag = blatt.Sheet.Cell(blatt.Zeile, 4).Address.ToStringRelative();
        blatt.Weiter();
        var nachFreibetrag = blatt.Rechenzeile("Ergebnis nach Grundfreibetrag", 4, $"={ergebnis}-{grundfreibetrag}", fett: true, doppelt: true);
        blatt.Leerzeile();

        Verteilung(blatt, rechnung.Verteilung, ergebnis, grundfreibetrag);
        NichtEnthalten(blatt, rechnung);
        blatt.Druck(daten.Kopf, $"Einnahmen-Ausgaben-Rechnung {daten.Kopf.Jahr}", quer: true, kopfzeile);
        return new EaZellen(blatt, summeEinnahmen, summeAusgaben, summeAfa, ergebnis, grundfreibetrag, nachFreibetrag);
    }

    /// <summary>One line of the statement: its heading, its items (Einnahmen grouped by plant, as the family does) and its sum.</summary>
    private static string Zeile(ExcelBlatt blatt, EinnahmenAusgabenZeileView zeile, bool nachAnlage)
    {
        blatt.Ueberschrift(zeile.Bezeichnung);
        var erste = blatt.Zeile;
        var gruppieren = nachAnlage && zeile.Posten.Any(posten => posten.Anlage is not null);
        foreach (var gruppe in zeile.Posten.GroupBy(posten => gruppieren ? posten.Anlage : null))
        {
            if (gruppieren)
            {
                blatt.Ueberschrift(gruppe.Key ?? "Ohne Anlage", kursiv: true);
            }

            foreach (var posten in gruppe)
            {
                PostenZeile(blatt, posten);
            }
        }

        return blatt.Summe($"Summe {zeile.Bezeichnung}", 4, erste, blatt.Zeile - 1);
    }

    private static void PostenZeile(ExcelBlatt blatt, EinnahmenAusgabenPostenView posten, bool kursiv = false, string? hinweis = null)
    {
        blatt.Datum(1, posten.Datum ?? posten.Belegdatum);
        blatt.Text(2, posten.Partner);
        blatt.Text(3, posten.Text);
        blatt.Betrag(4, posten.Betrag);
        blatt.Text(5, posten.Belegnummer);
        blatt.Text(6, posten.Anlage);
        blatt.Text(7, hinweis ?? ExportText.Hinweise(posten.Storno, posten.Netto, posten.PrivatanteilProzent, posten.Hinweise), umbrechen: true);
        if (kursiv)
        {
            blatt.Sheet.Range(blatt.Zeile, 1, blatt.Zeile, 7).Style.Font.Italic = true;
        }

        blatt.Weiter();
    }

    /// <summary>The shares of the Beteiligten: the service's amounts, which add up to the result to the cent.</summary>
    private static void Verteilung(ExcelBlatt blatt, GewinnverteilungView verteilung, string ergebnis, string grundfreibetrag)
    {
        if (verteilung.Anteile.Count == 0)
        {
            return;
        }

        blatt.Abschnitt("Aufteilung auf die Beteiligten");
        if (verteilung.Unterjaehrig)
        {
            blatt.Info("Die Anteile haben sich im Jahr geändert; das Ergebnis ist nach Tagen aufgeteilt:");
            foreach (var abschnitt in verteilung.Abschnitte)
            {
                blatt.Info($"{ExportText.Datum(abschnitt.Von)} bis {ExportText.Datum(abschnitt.Bis)} ({abschnitt.Tage} Tage): {string.Join(", ", abschnitt.Anteile.Select(anteil => $"{anteil.Name} {ExportText.Prozent(anteil.Prozent)}"))}");
            }
        }

        var erste = blatt.Zeile;
        foreach (var anteil in verteilung.Anteile)
        {
            blatt.Text(2, anteil.Name);
            if (!verteilung.Unterjaehrig && verteilung.Abschnitte.Count == 1
                && verteilung.Abschnitte[0].Anteile.FirstOrDefault(entry => entry.PersonId == anteil.PersonId) is { } prozent)
            {
                blatt.Text(3, $"Anteil {ExportText.Prozent(prozent.Prozent)}");
            }

            blatt.Betrag(4, anteil.Betrag);
            blatt.Betrag(5, anteil.Grundfreibetrag);
            blatt.Betrag(6, anteil.NachGrundfreibetrag);
            blatt.Text(7, "Anteil vor dem Grundfreibetrag (D), Anteil am Grundfreibetrag (E), Anteil danach (F)", umbrechen: true);
            blatt.Weiter();
        }

        var summe = blatt.Summe("Summe der Anteile", 4, erste, blatt.Zeile - 1);
        blatt.Text(1, "Probe: Summe der Anteile weniger Ergebnis");
        blatt.Formel(4, $"={summe}-{ergebnis}");
        blatt.Formel(5, $"=SUM(E{erste}:E{blatt.Zeile - 2})-{grundfreibetrag}");
        blatt.Weiter();
        blatt.Info("Die Anteile und ihre Teile am Grundfreibetrag hat die Anwendung auf den Cent genau so aufgeteilt, dass sie zusammen das Ergebnis und den Grundfreibetrag des Betriebs ergeben.");
        blatt.Leerzeile();
    }

    /// <summary>What is in the books of the year but counts in no line, each with the reason; no sums, it is not part of the result.</summary>
    private static void NichtEnthalten(ExcelBlatt blatt, EinnahmenAusgabenView rechnung)
    {
        if (rechnung.NichtZugeordnet.Count + rechnung.NichtAngesetzt.Count + rechnung.Anlagenzugaenge.Count + rechnung.NichtBezahlt.Count + rechnung.Vorschlaege.Count == 0)
        {
            return;
        }

        blatt.Abschnitt("Nicht in der Rechnung enthalten");
        Liste("Keiner Zeile zugeordnet – bitte die Kategorie prüfen", rechnung.NichtZugeordnet.Select(entry => (entry.Posten, (string?)ExportText.Grund(entry.Grund))));
        Liste("Nicht angesetzt – bewusst, zur Information (die Rechnung ist damit vollständig)", rechnung.NichtAngesetzt.Select(entry => (entry.Posten, (string?)entry.Kostenart)));
        Liste("Anschaffungen von Wirtschaftsgütern (zählen über die Abschreibung)", rechnung.Anlagenzugaenge.Select(posten => (posten, (string?)null)));
        Liste("Bis Jahresende nicht bezahlt (zählen im Jahr der Zahlung)", rechnung.NichtBezahlt.Select(posten => (posten, (string?)null)));
        Liste("Vorschläge, noch nicht bestätigt (zählen erst nach der Bestätigung)", rechnung.Vorschlaege.Select(posten => (posten, (string?)null)));

        void Liste(string titel, IEnumerable<(EinnahmenAusgabenPostenView Posten, string? Hinweis)> eintraege)
        {
            var liste = eintraege.ToList();
            if (liste.Count == 0)
            {
                return;
            }

            blatt.Ueberschrift(titel);
            foreach (var (posten, hinweis) in liste)
            {
                PostenZeile(blatt, posten, kursiv: true, hinweis);
            }

            blatt.Leerzeile();
        }
    }

    // --- Begründungen ----------------------------------------------------------------------------

    /// <summary>
    /// The expenses with the justification of each, as the family's second file of the statement:
    /// Datum, Name, Art, Netto, Begründung; the depreciation with the justification of the Wirtschaftsgut.
    /// </summary>
    private static void Begruendungen(IXLWorksheet sheet, Jahresdaten daten)
    {
        var blatt = new ExcelBlatt(sheet, ("Datum", 11), ("Name", 26), ("Art", 32), (ExportText.BetragSpalte(daten.Rechnung.Vorsteuerabzug), 13), ("Begründung", 70)).Rechts(4);
        blatt.Kopf($"Einnahmen-Ausgaben-Rechnung {daten.Kopf.Jahr}: Ausgaben mit Begründung", daten.Kopf);
        if (ExportText.AusgabenBasis(daten.Rechnung.Vorsteuerabzug) is { } basis)
        {
            blatt.Info(basis);
        }
        blatt.Leerzeile();
        var kopfzeile = blatt.Spaltenkopf();
        blatt.Sheet.Column(5).Style.Alignment.WrapText = true;

        blatt.Abschnitt("Ausgaben");
        var summen = new List<string>();
        foreach (var zeile in daten.Rechnung.Zeilen.Where(zeile => zeile.Art == KategorieKind.Ausgabe && zeile.Code != AbschreibungZeile))
        {
            blatt.Ueberschrift(zeile.Bezeichnung);
            var erste = blatt.Zeile;
            foreach (var posten in zeile.Posten)
            {
                BegruendungsZeile(blatt, posten, daten.Begruendung(posten));
            }

            summen.Add(blatt.Summe($"Summe {zeile.Bezeichnung}", 4, erste, blatt.Zeile - 1));
        }

        blatt.Rechenzeile("Summe Ausgaben", 4, Addiert(summen), fett: true, doppelt: true);
        blatt.Leerzeile();

        blatt.Abschnitt("Abschreibung (AfA)");
        var ersteAfa = blatt.Zeile;
        foreach (var posten in daten.Rechnung.Zeilen.FirstOrDefault(zeile => zeile.Code == AbschreibungZeile)?.Posten ?? [])
        {
            BegruendungsZeile(blatt, posten, daten.Begruendung(posten));
        }

        blatt.Summe("Summe Abschreibung", 4, ersteAfa, blatt.Zeile - 1, doppelt: true);
        blatt.Druck(daten.Kopf, $"Ausgaben mit Begründung {daten.Kopf.Jahr}", quer: true, kopfzeile);
    }

    private static void BegruendungsZeile(ExcelBlatt blatt, EinnahmenAusgabenPostenView posten, string begruendung)
    {
        blatt.Datum(1, posten.Datum ?? posten.Belegdatum);
        blatt.Text(2, posten.Partner);
        blatt.Text(3, posten.Text);
        blatt.Betrag(4, posten.Betrag);
        blatt.Text(5, begruendung, umbrechen: true);
        blatt.Weiter();
    }

    // --- UVA -------------------------------------------------------------------------------------

    /// <summary>Where the sums of a period's sheet stand, for the cover sheet.</summary>
    /// <param name="Blatt">The sheet of the period.</param>
    /// <param name="Periode">The period as the service gave it.</param>
    /// <param name="Kennzahlen">The Kennzahlen the sheet shows: as reported, or today's.</param>
    /// <param name="Summen">The address of the sum of the items of a Kennzahl, by its number.</param>
    internal sealed record UvaZellen(ExcelBlatt Blatt, UvaAuswertungView Periode, IReadOnlyList<UvaKennzahlView> Kennzahlen, IReadOnlyDictionary<string, string> Summen);

    /// <summary>
    /// One period as in the family's quarterly workbook: the income (here under Übergang der
    /// Steuerschuld) and the expenses with their Vorsteuer, item by item, then the Kennzahlen and the
    /// result as Guthaben or Zahllast. A reported period shows the figures as reported, marked with
    /// the day of filing, and says so when today's Buchungen give other figures.
    /// </summary>
    private static UvaZellen Uva(IXLWorksheet sheet, Jahresdaten daten, UvaAuswertungView periode)
    {
        var zeitraum = periode.Zeitraum;
        var gemeldet = zeitraum.Gemeldet;
        var kennzahlen = gemeldet is not null ? periode.Gemeldet : periode.Kennzahlen;
        var blatt = new ExcelBlatt(sheet, ("Datum", 11), ("Name", 26), ("Art", 34), ("Netto", 13), ("USt-Satz", 11), ("Steuer", 13), ("Beleg-Nr.", 18), ("Hinweis", 40)).Rechts(4, 5, 6);
        blatt.Kopf(
            $"Umsatzsteuervoranmeldung {zeitraum.Bezeichnung}",
            daten.Kopf,
            $"Zeitraum {ExportText.Datum(zeitraum.Von)} bis {ExportText.Datum(zeitraum.Bis)}, fällig am {ExportText.Datum(zeitraum.FaelligAm)}");
        if (gemeldet is not null)
        {
            blatt.Ueberschrift($"{ExportText.Stand(zeitraum)}. Die Zahlen auf diesem Blatt sind die gemeldeten (erfasst von {gemeldet.ErfasstVon} am {ExportText.Zeitpunkt(BuchungenQueryZeit(gemeldet.ErfasstAm))}).");
        }
        else
        {
            blatt.Ueberschrift($"{ExportText.Stand(zeitraum)}. Die Zahlen ergeben sich aus den Buchungen zum Zeitpunkt des Exports.");
        }

        if (zeitraum.Abweichung)
        {
            blatt.Warnung("Achtung: Die Buchungen ergeben heute andere Zahlen als gemeldet. Die Unterschiede stehen unten unter „Abweichungen“.");
        }

        // Calmly, as information: what of the rule set of the year is still provisional, and how a negative figure is reported.
        foreach (var punkt in (periode.Vorlaeufig ?? []).Concat(periode.Hinweise ?? []))
        {
            blatt.Info(punkt);
        }

        blatt.Leerzeile();
        var kopfzeile = blatt.Spaltenkopf();
        blatt.Sheet.Column(8).Style.Alignment.WrapText = true;

        // The sum of the items of each Kennzahl that lists them, by its number: 000, the Eigenverbrauch 001 and every
        // Kennzahl of Vorsteuer.
        var summen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (nummer, titel, summeLabel) in UvaEinnahmenAbschnitte)
        {
            if (kennzahlen.FirstOrDefault(kennzahl => kennzahl.Nummer == nummer) is not { } gesamt || (nummer != "000" && gesamt.Posten.Count == 0))
            {
                continue;
            }

            blatt.Abschnitt(titel);
            var erste = blatt.Zeile;
            foreach (var posten in gesamt.Posten)
            {
                var position = daten.Positionen.GetValueOrDefault((posten.BuchungId, posten.PositionNr));
                UvaPostenZeile(blatt, posten);
                blatt.Betrag(4, posten.Betrag);
                if (position is not null)
                {
                    blatt.Text(5, position.SatzProzent is { } satz ? ExportText.Prozent(satz) : null);
                    blatt.Betrag(6, position.Umsatzsteuer);
                }

                blatt.Weiter();
            }

            summen[gesamt.Nummer] = blatt.Summe($"{summeLabel} (Kennzahl {gesamt.Nummer})", 4, erste, blatt.Zeile - 1, doppelt: true);
            blatt.Leerzeile();
        }

        foreach (var vorsteuer in kennzahlen.Where(kennzahl => kennzahl.Rolle == UvaKennzahlRole.Vorsteuer))
        {
            blatt.Abschnitt(vorsteuer.Nummer == "060" ? $"Ausgaben mit Vorsteuer (Kennzahl {vorsteuer.Nummer})" : $"{vorsteuer.Label} (Kennzahl {vorsteuer.Nummer})");
            var erste = blatt.Zeile;
            foreach (var posten in vorsteuer.Posten)
            {
                var position = daten.Positionen.GetValueOrDefault((posten.BuchungId, posten.PositionNr));
                UvaPostenZeile(blatt, posten);
                if (position is not null)
                {
                    blatt.Betrag(4, position.Netto);
                    blatt.Text(5, position.SatzProzent is { } satz ? ExportText.Prozent(satz) : null);
                    if (position.PrivatanteilProzent is { } privat and > 0m)
                    {
                        // An Erwerb has no Umsatzsteuer on the Beleg; its Erwerbsteuer is calculated, less the private share.
                        blatt.Text(8, position.Erwerb
                            ? $"ohne {ExportText.Prozent(privat)} Privatanteil der Erwerbsteuer"
                            : $"ohne {ExportText.Prozent(privat)} Privatanteil; Umsatzsteuer lt. Beleg {ExportText.Betrag(position.Umsatzsteuer)}", umbrechen: true);
                    }
                }

                blatt.Betrag(6, posten.Betrag);
                blatt.Weiter();
            }

            summen[vorsteuer.Nummer] = blatt.Summe($"Vorsteuer (Kennzahl {vorsteuer.Nummer})", 6, erste, blatt.Zeile - 1, doppelt: true);
            blatt.Leerzeile();
        }

        Kennzahlen(blatt, periode, kennzahlen, summen);
        Abweichungen(blatt, periode);
        Meldungen(blatt, periode);
        // On one page, as the family prints its quarter; a long period still shrinks only so far.
        blatt.Druck(daten.Kopf, $"UVA {zeitraum.Bezeichnung}", quer: true, kopfzeile, eineSeite: blatt.Zeile < 90);
        return new UvaZellen(blatt, periode, kennzahlen, summen);
    }

    /// <summary>The Kennzahlen of Einnahmen whose items are listed with a sum check: all Einnahmen, and the Eigenverbrauch when there is one.</summary>
    internal static readonly (string Nummer, string Titel, string SummeLabel)[] UvaEinnahmenAbschnitte =
    [
        ("000", "Einnahmen", "Einnahmen netto"),
        ("001", "Eigenverbrauch", "Eigenverbrauch netto"),
    ];

    private static void UvaPostenZeile(ExcelBlatt blatt, UvaPostenView posten)
    {
        blatt.Datum(1, posten.Datum);
        blatt.Text(2, posten.PartnerName);
        blatt.Text(3, posten.Bezeichnung);
        blatt.Text(7, posten.Belegnummer);
    }

    /// <summary>The Kennzahlen of the form with the service's figures; beside the two that have their items above, those items' sum and the difference.</summary>
    private static void Kennzahlen(ExcelBlatt blatt, UvaAuswertungView periode, IReadOnlyList<UvaKennzahlView> kennzahlen, IReadOnlyDictionary<string, string> summen)
    {
        blatt.Abschnitt(periode.Zeitraum.Gemeldet is not null ? "Kennzahlen wie gemeldet" : "Kennzahlen");
        blatt.Spaltenkopf("Kennzahl", "Bezeichnung", string.Empty, "Betrag", string.Empty, "Steuer", "Summe der Posten", "Differenz");
        foreach (var kennzahl in kennzahlen)
        {
            blatt.Text(1, kennzahl.Nummer);
            blatt.Text(2, kennzahl.Label);
            blatt.Betrag(4, kennzahl.Betrag);
            if (kennzahl.Steuer is { } steuer)
            {
                blatt.Betrag(6, steuer);
            }

            if (summen.TryGetValue(kennzahl.Nummer, out var probe))
            {
                blatt.Formel(7, $"={probe}");

                // Where a negative total is reported other than its items add up to (NegativeBetraege), the items are checked
                // against the figure as calculated; the line below says what is reported instead.
                blatt.Formel(8, kennzahl.RechnerischBetrag is { } berechnet
                    ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"={berechnet}-G{blatt.Zeile}")
                    : $"=D{blatt.Zeile}-G{blatt.Zeile}");
            }

            blatt.Weiter();
            if (kennzahl.RechnerischBetrag is { } rechnerisch)
            {
                blatt.Info(
                    kennzahl.Rolle == UvaKennzahlRole.Vorsteuer ? $"rechnerisch {ExportText.Betrag(rechnerisch)}: gemeldet wird Null, der Betrag mit Plus als Berichtigung in Kennzahl 067"
                    : kennzahl.Betrag != 0m ? $"rechnerisch {ExportText.Betrag(rechnerisch)}: gemeldet wird {ExportText.Betrag(kennzahl.Betrag)}, so weit die Kennzahlen darunter die Entgeltsänderungen aufnehmen"
                    : kennzahl.RechnerischSteuer is { } steuerRechnerisch ? $"rechnerisch {ExportText.Betrag(rechnerisch)}, Steuer {ExportText.Betrag(steuerRechnerisch)}: gemeldet wird Null, die Steuer als Berichtigung in Kennzahl 090"
                    : $"rechnerisch {ExportText.Betrag(rechnerisch)}: gemeldet wird Null",
                    2);
            }
        }

        var ergebnis = periode.Zeitraum.Gemeldet?.Ergebnis ?? periode.Ergebnis;
        if (ergebnis is not null)
        {
            blatt.Text(1, "Ergebnis", fett: true);
            blatt.Text(2, ergebnis.Art.ToString(), fett: true);
            blatt.Betrag(4, ergebnis.Betrag, fett: true);
            blatt.Cell(4).Style.Border.TopBorder = XLBorderStyleValues.Double;
            blatt.Text(8, ergebnis.Art == UvaErgebnisArt.Guthaben ? "wird dem Abgabenkonto gutgeschrieben" : "an das Finanzamt zu zahlen");
            blatt.Weiter();
        }

        if (periode.Zeitraum.Gemeldet is null && periode.NochOffen is { } offen
            && (offen.Vorschlaege + offen.BelegeZuPruefen + offen.OhneBeleg.Count + offen.Unbezahlt.Count) > 0)
        {
            blatt.Leerzeile();
            blatt.Info($"Vor dem Melden noch offen: {ExportText.Anzahl(offen.Vorschlaege, "Vorschlag", "Vorschläge")}, {ExportText.Anzahl(offen.BelegeZuPruefen, "Beleg", "Belege")} in der Belegprüfung, {ExportText.Anzahl(offen.OhneBeleg.Count, "Position", "Positionen")} ohne Beleg, {ExportText.Anzahl(offen.Unbezahlt.Count, "Position", "Positionen")} noch nicht bezahlt.");
        }

        blatt.Leerzeile();
    }

    private static void Abweichungen(ExcelBlatt blatt, UvaAuswertungView periode)
    {
        if (periode.Abweichungen.Count == 0 && periode.Nachtraege.Count == 0)
        {
            return;
        }

        blatt.Abschnitt("Abweichungen: heute gegenüber gemeldet");
        if (periode.Abweichungen.Count > 0)
        {
            blatt.Spaltenkopf("Kennzahl", "Bezeichnung", string.Empty, "Gemeldet", "Heute", "Differenz", string.Empty, string.Empty);
            foreach (var abweichung in periode.Abweichungen)
            {
                blatt.Text(1, abweichung.Nummer);
                blatt.Text(2, abweichung.Label);
                blatt.Betrag(4, abweichung.Gemeldet);
                blatt.Betrag(5, abweichung.Heute);
                blatt.Betrag(6, abweichung.Differenz);
                blatt.Weiter();
            }
        }

        if (periode.Nachtraege.Count > 0)
        {
            blatt.Leerzeile();
            blatt.Ueberschrift("Buchungen des Zeitraums, die in keiner Meldung enthalten sind (Beträge brutto, Ausgaben negativ)");
            foreach (var posten in periode.Nachtraege)
            {
                UvaPostenZeile(blatt, posten);
                blatt.Betrag(4, posten.Betrag);
                blatt.Weiter();
            }
        }

        blatt.Leerzeile();
    }

    private static void Meldungen(ExcelBlatt blatt, UvaAuswertungView periode)
    {
        if (periode.Meldungen.Count == 0)
        {
            return;
        }

        blatt.Abschnitt("Meldungen");
        foreach (var meldung in periode.Meldungen)
        {
            blatt.Datum(1, meldung.GemeldetAm);
            blatt.Text(2, meldung.Berichtigung ? "Berichtigung" : "Erstmeldung");
            blatt.Text(3, meldung.Ergebnis.Art.ToString());
            blatt.Betrag(4, meldung.Ergebnis.Betrag);
            blatt.Text(8, $"erfasst von {meldung.ErfasstVon} am {ExportText.Zeitpunkt(BuchungenQueryZeit(meldung.ErfasstAm))}");
            blatt.Weiter();
        }
    }

    // --- Anlagenverzeichnis ----------------------------------------------------------------------

    internal sealed record AnlagenZellen(ExcelBlatt Blatt, string Abschreibung, string BuchwertEnde);

    /// <summary>
    /// The register as on the chamber's form the family uses: Lfd. Nr., designation, supplier, date,
    /// useful life, cost, then the year: book value at its start, addition, linear depreciation,
    /// remaining book value of what left, book value at its end; with the sums at the foot.
    /// </summary>
    private static AnlagenZellen Anlagenverzeichnis(IXLWorksheet sheet, Jahresdaten daten)
    {
        var jahr = daten.Kopf.Jahr;
        var blatt = new ExcelBlatt(
            sheet,
            ("Lfd. Nr.", 6),
            ("Bezeichnung des Anlagegutes", 34),
            ("Name und Anschrift des Lieferanten", 32),
            ("Datum der Anschaffung/Inbetriebnahme", 14),
            ("Nutzungsdauer (Jahre)", 11),
            ("Anschaffungs- oder Herstellungskosten", 15),
            ($"Buchwert 01.01.{jahr}", 14),
            ($"Zugang {jahr}", 13),
            ($"jährliche AfA linear {jahr}", 13),
            ("Restbuchwert ausgeschiedener Anlagen", 14),
            ($"Buchwert 31.12.{jahr}", 14),
            ("Hinweis", 30)).Rechts(5, 6, 7, 8, 9, 10, 11);
        blatt.Kopf($"Anlagenverzeichnis {jahr}", daten.Kopf);
        blatt.Leerzeile();
        var kopfzeile = blatt.Spaltenkopf();
        blatt.Sheet.Row(kopfzeile).Height = 45;
        blatt.Sheet.Columns(2, 3).Style.Alignment.WrapText = true;
        blatt.Sheet.Column(12).Style.Alignment.WrapText = true;

        var erste = blatt.Zeile;
        var nummer = 0;
        foreach (var anlage in daten.Anlagen.Where(anlage => anlage.Eintrag.Zeile.ImVerzeichnis))
        {
            var eintrag = anlage.Eintrag;
            var zeile = eintrag.Zeile;
            blatt.Zahl(1, ++nummer);
            blatt.Text(2, eintrag.Bezeichnung);
            blatt.Text(3, anlage.Lieferant);
            blatt.Datum(4, eintrag.Inbetriebnahme);
            blatt.Zahl(5, eintrag.NutzungsdauerJahre);
            blatt.Betrag(6, zeile.Anschaffungskosten);
            blatt.Betrag(7, zeile.BuchwertBeginn);
            blatt.Betrag(8, zeile.Zugang);
            blatt.Betrag(9, zeile.Abschreibung);
            blatt.Betrag(10, zeile.Abgang);
            blatt.Betrag(11, zeile.BuchwertEnde);
            blatt.Text(12, ExportText.AnlageHinweis(eintrag), umbrechen: true);
            blatt.Weiter();
        }

        var letzte = blatt.Zeile - 1;
        blatt.Text(2, "Summe", fett: true);
        string Sum(int spalte)
        {
            var column = XLHelper.GetColumnLetterFromNumber(spalte);
            return blatt.Formel(spalte, letzte >= erste ? $"SUM({column}{erste}:{column}{letzte})" : "0", fett: true, XLBorderStyleValues.Double);
        }

        Sum(6);
        Sum(7);
        Sum(8);
        var afa = Sum(9);
        Sum(10);
        var ende = Sum(11);
        blatt.Weiter();
        blatt.Leerzeile();
        blatt.Info("Buchwert 01.01. + Zugang − AfA − Restbuchwert ausgeschiedener Anlagen = Buchwert 31.12. Abgeschrieben wird linear nach dem Regelwerk des Jahres.");
        blatt.Druck(daten.Kopf, $"Anlagenverzeichnis {jahr}", quer: true, kopfzeile);
        return new AnlagenZellen(blatt, afa, ende);
    }

    // --- Übersicht -------------------------------------------------------------------------------

    /// <summary>
    /// The cover sheet: whose books, which year, when and by whom exported, from which version; the key
    /// figures as the application gave them beside the sums of the sheets and their difference; where
    /// each period of the UVA stands.
    /// </summary>
    private static void Uebersicht(IXLWorksheet sheet, Jahresdaten daten, EaZellen ea, IReadOnlyList<UvaZellen> uva, AnlagenZellen anlagen, IReadOnlyList<string> blaetter)
    {
        var kopf = daten.Kopf;
        var blatt = new ExcelBlatt(sheet, ("Angabe", 46), ("Laut Anwendung", 18), ("In dieser Mappe", 18), ("Differenz", 14)).Rechts(3, 4);
        blatt.Kopf($"Jahresauswertung {kopf.Jahr}", kopf);
        blatt.Leerzeile();
        Angabe("Mandant", kopf.Mandant);
        Angabe("Jahr", kopf.Jahr.ToString(System.Globalization.CultureInfo.InvariantCulture));
        blatt.Text(1, "Exportiert am");
        blatt.Zeitpunkt(2, kopf.ExportiertAm);
        blatt.Weiter();
        Angabe("Exportiert von", kopf.ExportiertVon);
        Angabe("Anwendung", $"Humer Buchhaltung, Version {kopf.Version}");
        blatt.Leerzeile();
        blatt.Info("Die Zahlen stammen aus der Anwendung zum Zeitpunkt des Exports. Spätere Änderungen in der Anwendung ändern diese Datei nicht.");
        blatt.Info("Summen auf den Blättern sind Formeln über die Posten darüber; die Spalte „Differenz“ zeigt, dass sie die Zahlen der Anwendung ergeben.");

        // Whatever of the rule set of the year is still provisional, said once for the whole Mappe; the GSVG limit and the
        // Arbeitnehmerveranlagung are no part of the books handed to the Steuerberatung.
        foreach (var punkt in RegelwerkAuskunft.Vorlaeufig(kopf.Jahr).Where(punkt => punkt.Bereich is not (RegelwerkBereich.Sozialversicherung or RegelwerkBereich.Veranlagung)))
        {
            blatt.Info(punkt.Text);
        }

        blatt.Leerzeile();

        blatt.Abschnitt("Kennzahlen");
        blatt.Spaltenkopf();
        var rechnung = daten.Rechnung;
        Kennzahl("Einnahmen", rechnung.SummeEinnahmen, ea.Blatt.Verweis(ea.Einnahmen));
        Kennzahl("Ausgaben", rechnung.SummeAusgaben, ea.Blatt.Verweis(ea.Ausgaben));
        Kennzahl("Abschreibung (AfA)", rechnung.SummeAbschreibung, ea.Blatt.Verweis(ea.Abschreibung));
        Kennzahl(rechnung.Ergebnis < 0m ? "Ergebnis (Verlust)" : "Ergebnis (Gewinn)", rechnung.Ergebnis, ea.Blatt.Verweis(ea.Ergebnis), fett: true);
        Kennzahl("Grundfreibetrag", rechnung.Grundfreibetrag.Betrag, ea.Blatt.Verweis(ea.Grundfreibetrag));
        Kennzahl("Ergebnis nach Grundfreibetrag", rechnung.ErgebnisNachGrundfreibetrag, ea.Blatt.Verweis(ea.NachGrundfreibetrag), fett: true);
        Kennzahl($"Anlagenverzeichnis: AfA {kopf.Jahr}", daten.Verzeichnis.Summen.Abschreibung, anlagen.Blatt.Verweis(anlagen.Abschreibung));
        Kennzahl($"Anlagenverzeichnis: Buchwert 31.12.{kopf.Jahr}", daten.Verzeichnis.Summen.BuchwertEnde, anlagen.Blatt.Verweis(anlagen.BuchwertEnde));
        foreach (var periode in uva)
        {
            var bezeichnung = periode.Periode.Zeitraum.Bezeichnung;
            foreach (var kennzahl in periode.Kennzahlen)
            {
                if (periode.Summen.TryGetValue(kennzahl.Nummer, out var summe))
                {
                    var was = kennzahl.Rolle == UvaKennzahlRole.Vorsteuer ? "Vorsteuer" : "Einnahmen netto";
                    // The items add up to the figure as calculated; where a negative total is reported otherwise, the sheet says so.
                    Kennzahl($"UVA {bezeichnung}: {was} (Kz {kennzahl.Nummer})", kennzahl.RechnerischBetrag ?? kennzahl.Betrag, periode.Blatt.Verweis(summe));
                }
            }
        }

        blatt.Leerzeile();
        blatt.Abschnitt("Stand");
        blatt.Text(1, "Einnahmen-Ausgaben-Rechnung");
        blatt.Text(2, rechnung.Vollstaendig ? "vollständig" : $"vorläufig: {ExportText.Anzahl(rechnung.NichtZugeordnet.Count, "Posten", "Posten")} keiner Zeile zugeordnet");
        blatt.Weiter();
        if (daten.MitBegruendungen)
        {
            var ohne = rechnung.Zeilen
                .Where(zeile => zeile.Art == KategorieKind.Ausgabe)
                .SelectMany(zeile => zeile.Posten)
                .Count(posten => daten.Begruendung(posten).Length == 0);
            blatt.Text(1, "Begründungen der Ausgaben");
            blatt.Text(2, ohne == 0 ? "bei jeder Ausgabe erfasst" : $"{ExportText.Anzahl(ohne, "Ausgabe", "Ausgaben")} ohne Begründung");
            blatt.Weiter();
        }

        foreach (var periode in uva)
        {
            var zeitraum = periode.Periode.Zeitraum;
            var ergebnis = zeitraum.Gemeldet?.Ergebnis ?? periode.Periode.Ergebnis;
            blatt.Text(1, $"UVA {zeitraum.Bezeichnung}");
            blatt.Text(2, ExportText.Stand(zeitraum) + (zeitraum.Abweichung ? "; heute andere Zahlen als gemeldet" : string.Empty));
            blatt.Weiter();
            if (ergebnis is not null)
            {
                blatt.Text(1, $"   Ergebnis: {ergebnis.Art}");
                blatt.Betrag(2, ergebnis.Betrag);
                blatt.Weiter();
            }
        }

        blatt.Leerzeile();
        blatt.Abschnitt("Blätter dieser Mappe");
        foreach (var name in blaetter.Where(name => name != BlattUebersicht))
        {
            blatt.Text(1, name);
            blatt.Weiter();
        }

        blatt.Druck(kopf, $"Jahresauswertung {kopf.Jahr}", quer: false, kopfzeile: null);
        sheet.SetTabActive();

        void Angabe(string label, string wert)
        {
            blatt.Text(1, label);
            blatt.Text(2, wert);
            blatt.Weiter();
        }

        void Kennzahl(string label, decimal wert, string verweis, bool fett = false)
        {
            blatt.Text(1, label, fett);
            blatt.Betrag(2, wert, fett);
            blatt.Formel(3, $"={verweis}", fett);
            blatt.Formel(4, $"=B{blatt.Zeile}-C{blatt.Zeile}");
            blatt.Weiter();
        }
    }

    // --- Allgemeines -----------------------------------------------------------------------------

    internal static void Eigenschaften(XLWorkbook workbook, ExportKopf kopf, string titel)
    {
        workbook.Properties.Title = $"{titel} – {kopf.Mandant}";
        workbook.Properties.Author = "Humer Buchhaltung";
        workbook.Properties.Company = kopf.Mandant;
        workbook.Properties.Comments = $"Exportiert am {ExportText.Zeitpunkt(kopf.ExportiertAm)} von {kopf.ExportiertVon}, Version {kopf.Version}";
    }

    /// <summary>Saved with the results of the formulas, so that a viewer that does not calculate shows the sums too.</summary>
    internal static byte[] Speichern(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        return stream.ToArray();
    }

    /// <summary>„=D12+D20+D31“, or „=0“ when there is nothing to add.</summary>
    private static string Addiert(IReadOnlyList<string> zellen) => zellen.Count == 0 ? "=0" : "=" + string.Join('+', zellen);


    /// <summary>The moment a report was recorded, on the clock in Austria.</summary>
    private static DateTimeOffset BuchungenQueryZeit(DateTimeOffset moment) => Buchhaltung.BuchungenQuery.InAustria(moment);
}
