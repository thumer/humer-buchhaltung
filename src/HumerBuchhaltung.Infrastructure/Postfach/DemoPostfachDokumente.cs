using System.IO.Compression;
using System.Text;
using HumerBuchhaltung.Infrastructure.Belege;
using static HumerBuchhaltung.Infrastructure.Belege.DemoBelegDocuments;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: the files attached to the mails of <see cref="DemoPostfach"/>, drawn in code like the other demo
/// documents (<see cref="DemoBelegDocuments"/>). Every name, address, number and amount is invented, and every file says on
/// its face that it is an example. The bytes depend on nothing but the code, so the demo recognition finds each invoice
/// again by its checksum (<see cref="Belege.Erkennung.DemoBelegErkennung"/>).
/// </summary>
/// <remarks>
/// The texts are written for the demo answer of the judgement (<see cref="PostfachVorpruefungDemoAntwort"/>) and for the
/// marks the application looks for itself: an invoice for one demo firm names exactly that firm as in the demo Stammdaten
/// and nothing of the other – no name of a person the two share either.
/// </remarks>
internal static class DemoPostfachDokumente
{
    public const string Sonnenstrom = DemoBelegeSeeder.MandantName;

    public const string Vermittlung = "Bernd Beispiel Vermittlung";

    private const string Anschrift = "Musterweg 1, 4000 Musterdorf";

    // --- Folder of the PV firm -----------------------------------------------------------------------------------

    public const string Modulreinigung = "Rechnung-MR-26-031.pdf";
    public const string Monitoring = "Rechnung-MM-2026-1204.pdf";
    public const string MonitoringAgb = "AGB-Monitoring-Muster.pdf";
    public const string Angebot = "Angebot-Speichererweiterung.docx";
    public const string Druckerei = "Rechnung-DB-26-5521.pdf";
    public const string Mobilfunk = "Rechnung-MF-2026-12-7731.pdf";

    // --- Folder of the sole proprietorship -------------------------------------------------------------------------

    public const string Autoservice = "Rechnung-AS-26-1912.pdf";
    public const string Bahnreisen = "Fahrkarte-BR-2026-448210.pdf";

    // --- The shared Posteingang ------------------------------------------------------------------------------------

    public const string Baumarkt = "Rechnung-BB-2026-7781.pdf";
    public const string Buerobedarf = "Rechnung-BM-2026-0457.pdf";
    public const string Kassenbon = "Kassenbon.jpg";
    public const string Elektrohandel = "Rechnung-2026-1188.pdf";
    public const string Arztbrief = "Arztbrief.pdf";
    public const string Gruss = "bild001.png";

    public const string WordMedientyp = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> Dateien = new(Zeichnen);

    /// <summary>The content of one attachment by its file name.</summary>
    public static byte[] Datei(string dateiname) => Dateien.Value[dateiname];

    /// <summary>The invoices the demo recognition knows, with their content.</summary>
    public static IEnumerable<(string FileName, byte[] Content)> Belege() =>
        new[] { Modulreinigung, Monitoring, Druckerei, Mobilfunk, Autoservice, Bahnreisen, Baumarkt, Buerobedarf, Elektrohandel }
            .Select(name => (name, Datei(name)));

    private static Dictionary<string, byte[]> Zeichnen() => new(StringComparer.Ordinal)
    {
        [Modulreinigung] = DemoBelegeSeeder.Invoice(
            "Modulreinigung Beispiel e.U.",
            "Glanzweg 4, 4070 Musterau",
            "Rechnung MR-26-031",
            "Rechnungsdatum 09.12.2026 · Leistung 07.12.2026",
            [("Modulreinigung PV Dach 6,6 kWp", "145,00"), ("Anfahrt", "32,50")],
            "177,50",
            "35,50",
            "213,00"),
        [Monitoring] = DemoBelegeSeeder.Invoice(
            "Monitoring Muster GmbH",
            "Datenweg 4, 8010 Graz",
            "Rechnung MM-2026-1204",
            "Rechnungsdatum 04.12.2026 · Leistung 01.01.–31.12.2027",
            [("Jahreslizenz Anlagenüberwachung 2027", "118,00")],
            "118,00",
            "23,60",
            "141,60"),
        [MonitoringAgb] = Text(
            "Monitoring Muster GmbH",
            "Allgemeine Geschäftsbedingungen",
            [
                "1. Geltungsbereich: Diese Bedingungen gelten für die Überwachung von Anlagen.",
                "2. Leistungen: Die Daten der Anlage werden einmal je Stunde abgefragt.",
                "3. Zahlung: Die Lizenz wird jährlich im Voraus verrechnet.",
                "4. Kündigung: Drei Monate vor Ablauf des Jahres.",
            ]),
        [Angebot] = Word(
        [
            "Solartechnik Muster GmbH (erfunden)",
            "Angebot Speichererweiterung um 5,12 kWh",
            "BEISPIEL – erfundene Daten, kein echtes Angebot",
        ]),
        [Druckerei] = DemoBelegeSeeder.Invoice(
            "Druckerei Beispiel GmbH",
            "Papiergasse 3, 4600 Wels",
            "Rechnung DB-26-5521",
            "Rechnungsdatum 11.12.2026 · Lieferung 10.12.2026",
            [("Visitenkarten 500 Stück", "64,00")],
            "64,00",
            "12,80",
            "76,80",
            empfaenger: [Vermittlung, Anschrift]),
        [Mobilfunk] = DemoBelegeSeeder.Invoice(
            "Mobilfunk Muster AG",
            "Funkstraße 1, 1100 Wien",
            "Rechnung MF-2026-12-7731",
            "Rechnungsdatum 18.12.2026 · Leistung 01.12.–31.12.2026",
            [("Mobilfunk und Datentarif Dezember", "24,95")],
            "24,95",
            "4,99",
            "29,94"),
        [Autoservice] = DemoBelegeSeeder.Invoice(
            "Autoservice Beispiel GmbH",
            "Werkstattstraße 8, 4600 Wels",
            "Rechnung AS-26-1912",
            "Rechnungsdatum 07.12.2026 · Leistung 04.12.2026",
            [("Service Firmenwagen", "152,00"), ("Begutachtung § 57a", "38,00")],
            "190,00",
            "38,00",
            "228,00",
            empfaenger: [Vermittlung, Anschrift]),
        [Bahnreisen] = DemoBelegeSeeder.Invoice(
            "Bahnreisen Muster AG",
            "Bahnhofplatz 1, 1100 Wien",
            "Rechnung BR-2026-448210",
            "Rechnungsdatum 15.12.2026 · Fahrt 17.12.2026",
            [("Fahrkarte Wels – Wien und retour", "62,73")],
            "62,73",
            "6,27",
            "69,00",
            "Umsatzsteuer 10 % (Personenbeförderung).",
            empfaenger: [Vermittlung, Anschrift]),
        [Baumarkt] = DemoBelegeSeeder.Invoice(
            "Baumarkt Beispiel GmbH",
            "Gewerbepark 7, 4050 Musterhausen",
            "Rechnung BB-2026-7781",
            "Rechnungsdatum 12.12.2026 · Lieferung 12.12.2026",
            [("Montageschiene Aluminium 4 Stück", "86,40"), ("Modulklemmen 20 Stück", "31,80")],
            "118,20",
            "23,64",
            "141,84"),
        [Buerobedarf] = DemoBelegeSeeder.Invoice(
            "Bürobedarf Muster GmbH",
            "Papierweg 2, 4020 Linz, UID ATU55554444",
            "Rechnung BM-2026-0457",
            "Rechnungsdatum 14.12.2026 · Lieferung 14.12.2026",
            [("Druckerpatronen schwarz 2 Stück", "39,90")],
            "39,90",
            "7,98",
            "47,88",
            empfaenger: [Vermittlung, Anschrift]),
        [Elektrohandel] = DemoBelegeSeeder.Invoice(
            "Elektrohandel Muster",
            "Beispielgasse 12, 4020 Beispielstadt",
            "Rechnung EM-2026-1188",
            "Rechnungsdatum 16.12.2026 · Barverkauf",
            [("Überspannungsschutz Steckdosenleiste", "45,00")],
            "45,00",
            "9,00",
            "54,00",
            empfaenger: ["Kunde"]),
        [Kassenbon] = KassenbonFoto(),
        [Arztbrief] = Text(
            "Ordination Dr. Beispiel",
            "Arztbrief",
            [
                "Befund der Untersuchung vom 10.12.2026.",
                "Keine Auffälligkeiten. Kontrolle in einem Jahr empfohlen.",
                "Mit freundlichen Grüßen, die Ordination",
            ]),
        [Gruss] = ReceiptPhoto(["#FROHE FESTE", "*** BEISPIEL ***"]),
    };

    /// <summary>A one-page letter: who writes, a title and a few paragraphs, marked as an example.</summary>
    private static byte[] Text(string absender, string titel, IReadOnlyList<string> absaetze)
    {
        var lines = new List<PdfLine>
        {
            new(56, 780, 18, absender, Bold: true),
            new(56, 700, 16, titel, Bold: true),
        };
        lines.AddRange(absaetze.Select((absatz, index) => new PdfLine(56, 660 - (index * 22), 11, absatz)));
        lines.Add(new PdfLine(56, 120, 14, "BEISPIEL – erfundene Daten", Bold: true));
        lines.Add(new PdfLine(56, 102, 9, "Erzeugt vom Demo-Modus der Humer Buchhaltung."));
        return Pdf(lines, [680]);
    }

    /// <summary>
    /// A Word file (Office Open XML) with one paragraph per line: what a supplier might send as an offer. The application
    /// does not keep it as a Beleg; its content check knows no Word file.
    /// </summary>
    private static byte[] Word(IReadOnlyList<string> absaetze)
    {
        const string Kopf = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
        var dokument = new StringBuilder(Kopf)
            .Append("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>");
        foreach (var absatz in absaetze)
        {
            dokument.Append("<w:p><w:r><w:t>").Append(System.Security.SecurityElement.Escape(absatz)).Append("</w:t></w:r></w:p>");
        }

        dokument.Append("</w:body></w:document>");
        (string Name, string Inhalt)[] teile =
        [
            ("[Content_Types].xml", Kopf
                + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
                + "</Types>"),
            ("_rels/.rels", Kopf
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
                + "</Relationships>"),
            ("word/document.xml", dokument.ToString()),
        ];

        using var ausgabe = new MemoryStream();
        using (var zip = new ZipArchive(ausgabe, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, inhalt) in teile)
            {
                var eintrag = zip.CreateEntry(name, CompressionLevel.Optimal);
                eintrag.LastWriteTime = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
                using var schreiben = eintrag.Open();
                schreiben.Write(Encoding.UTF8.GetBytes(inhalt));
            }
        }

        return ausgabe.ToArray();
    }

    /// <summary>
    /// A photo of a till receipt as JPEG, as a phone sends it: a white slip with grey bars where the lines are, on a darker
    /// table. Without any text a machine could read.
    /// </summary>
    private static byte[] KassenbonFoto()
    {
        const int Breite = 30;
        const int Hoehe = 40;
        int[] zeilen = [6, 9, 11, 13, 15, 19, 21, 25, 29];
        return DemoJpeg.Graustufen(Breite, Hoehe, (spalte, zeile) =>
        {
            var aufDemZettel = spalte is >= 7 and < 23 && zeile is >= 3 and < 36;
            if (!aufDemZettel)
            {
                // The table, lighter towards the bottom right, and the shadow of the slip.
                return spalte is >= 23 and < 24 && zeile is >= 4 and < 37 ? (byte)70 : (byte)(96 + ((spalte + zeile) / 2));
            }

            var laenge = zeile switch
            {
                6 => 12,
                19 => 14,
                29 => 8,
                _ => 6 + (zeile % 5),
            };
            return zeilen.Contains(zeile) && spalte >= 9 && spalte < 9 + laenge && spalte < 21 ? (byte)60 : (byte)238;
        });
    }
}
