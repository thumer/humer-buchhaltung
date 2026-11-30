using HumerBuchhaltung.Infrastructure.PdfDokumente;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>A column of a table in a PDF: its title, its share of the width, whether amounts stand right.</summary>
internal sealed record PdfSpalte(string Titel, float Breite, bool Rechts = false);

/// <summary>A row of a table in a PDF; a sum row is bold with a line above, a quiet row italic and grey.</summary>
internal sealed record PdfZeile(IReadOnlyList<string> Zellen, bool Summe = false, bool Leise = false);

/// <summary>
/// The frame of every exported PDF in the calm style of the application: A4, one accent colour,
/// thin lines, amounts right-aligned; in the header the Mandant and the evaluation with its year,
/// in the footer when and by whom it was exported and „Seite x von y“.
/// </summary>
internal static class PdfBericht
{
    public const string Ink = "#141C26";
    public const string Muted = "#566270";
    public const string Line = "#DFE3E9";
    public const string Sunken = "#EEF0F3";
    public const string Accent = "#1B6B58";
    public const string AccentSoft = "#E4F2EE";
    public const string Warning = "#A23B12";
    public const string WarningSoft = "#FBEFE8";

    public static byte[] Erstellen(ExportKopf kopf, string titel, bool quer, Action<ColumnDescriptor> inhalt) =>
        Erstellen(
            kopf.Mandant,
            titel,
            $"Exportiert am {ExportText.Zeitpunkt(kopf.ExportiertAm)} von {kopf.ExportiertVon} · Humer Buchhaltung {kopf.Version}",
            kopf.ExportiertAm,
            quer,
            inhalt);

    /// <summary>
    /// The same frame for a document that is no export, such as a Beleg the application writes: the
    /// Mandant in the header, <paramref name="fusszeile"/> (who made it when) in the footer.
    /// <paramref name="kennung"/> goes into the properties of the file: a Beleg written for one Buchung
    /// names it there, so that the same content written for two Buchungen is never the same file – the
    /// Belege recognise a file by its checksum.
    /// </summary>
    public static byte[] Erstellen(string mandant, string titel, string fusszeile, DateTimeOffset erstellt, bool quer, Action<ColumnDescriptor> inhalt, string? kennung = null)
    {
        QuestPdfLizenz.Sicherstellen();
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(quer ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.MarginHorizontal(1.6f, Unit.Centimetre);
            page.MarginVertical(1.3f, Unit.Centimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(style => style.FontSize(8.5f).FontColor(Ink).LineHeight(1.25f));

            page.Header().PaddingBottom(10).BorderBottom(0.5f).BorderColor(Line).PaddingBottom(4).Row(row =>
            {
                row.RelativeItem().Text(mandant).SemiBold();
                row.AutoItem().Text(titel).FontColor(Muted);
            });

            page.Content().Column(column =>
            {
                column.Spacing(8);
                inhalt(column);
            });

            page.Footer().PaddingTop(6).BorderTop(0.5f).BorderColor(Line).PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text(fusszeile).FontSize(7).FontColor(Muted);
                row.AutoItem().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(7).FontColor(Muted));
                    text.Span("Seite ");
                    text.CurrentPageNumber();
                    text.Span(" von ");
                    text.TotalPages();
                });
            });
        }));

        return document
            .WithMetadata(new DocumentMetadata
            {
                Title = $"{titel} – {mandant}",
                Subject = kennung,
                Author = "Humer Buchhaltung",
                Creator = "Humer Buchhaltung",
                Producer = "Humer Buchhaltung",
                CreationDate = erstellt,
                ModifiedDate = erstellt,
            })
            .GeneratePdf();
    }

    /// <summary>The title of the document with the Mandant and its Steuernummer below.</summary>
    public static void Titel(ColumnDescriptor column, string titel, ExportKopf kopf, params string[] weitere)
    {
        column.Item().Text(titel).FontSize(16).SemiBold();
        column.Item().Column(lines =>
        {
            lines.Item().Text(kopf.Mandant + (kopf.Steuernummer is { Length: > 0 } nummer ? $" · Steuernummer {nummer}" : string.Empty)).FontColor(Muted);
            foreach (var text in weitere.Where(text => text.Length > 0))
            {
                lines.Item().Text(text).FontColor(Muted);
            }
        });
    }

    public static void Abschnitt(ColumnDescriptor column, string titel) =>
        column.Item().PaddingTop(8).Text(titel).FontSize(11.5f).SemiBold().FontColor(Accent);

    public static void Ueberschrift(ColumnDescriptor column, string titel) =>
        column.Item().PaddingTop(2).Text(titel).SemiBold();

    public static void Info(ColumnDescriptor column, string text) =>
        column.Item().Text(text).FontColor(Muted).Italic();

    /// <summary>A box that cannot be overlooked, for what a reader must know before trusting the figures.</summary>
    public static void Warnung(ColumnDescriptor column, string text, Action<ColumnDescriptor>? mehr = null) =>
        column.Item().Background(WarningSoft).BorderLeft(3).BorderColor(Warning).Padding(8).Column(box =>
        {
            box.Spacing(4);
            box.Item().Text(text).SemiBold().FontColor(Warning);
            mehr?.Invoke(box);
        });

    /// <summary>The key figures of an evaluation, large and right-aligned, the last one emphasised.</summary>
    public static void Kennzahlen(ColumnDescriptor column, IReadOnlyList<(string Label, string Wert)> zahlen)
    {
        column.Item().Background(AccentSoft).Padding(10).Column(box =>
        {
            box.Spacing(3);
            for (var index = 0; index < zahlen.Count; index++)
            {
                var (label, wert) = zahlen[index];
                var last = index == zahlen.Count - 1;
                var linie = last && zahlen.Count > 1;
                box.Item().Element(item => linie ? item.BorderTop(0.75f).BorderColor(Accent).PaddingTop(4) : item).Row(row =>
                {
                    var labelText = row.RelativeItem().Text(label);
                    var wertText = row.AutoItem().AlignRight().Text(wert);
                    if (last)
                    {
                        labelText.SemiBold().FontSize(11);
                        wertText.SemiBold().FontSize(11);
                    }
                    else
                    {
                        wertText.FontSize(10);
                    }
                });
            }
        });
    }

    public static void Tabelle(ColumnDescriptor column, IReadOnlyList<PdfSpalte> spalten, IEnumerable<PdfZeile> zeilen)
    {
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var spalte in spalten)
                {
                    definition.RelativeColumn(spalte.Breite);
                }
            });

            table.Header(header =>
            {
                foreach (var spalte in spalten)
                {
                    var cell = header.Cell().Background(Sunken).BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingHorizontal(3);
                    (spalte.Rechts ? cell.AlignRight() : cell).Text(spalte.Titel).SemiBold();
                }
            });

            foreach (var zeile in zeilen)
            {
                for (var index = 0; index < spalten.Count; index++)
                {
                    var cell = zeile.Summe
                        ? table.Cell().BorderTop(0.75f).BorderColor(Ink).PaddingVertical(3).PaddingHorizontal(3)
                        : table.Cell().BorderBottom(0.5f).BorderColor(Line).PaddingVertical(2.5f).PaddingHorizontal(3);
                    var text = (spalten[index].Rechts ? cell.AlignRight() : cell).Text(index < zeile.Zellen.Count ? zeile.Zellen[index] : string.Empty);
                    if (zeile.Summe)
                    {
                        text.SemiBold();
                    }

                    if (zeile.Leise)
                    {
                        text.Italic().FontColor(Muted);
                    }
                }
            }
        });
    }
}
