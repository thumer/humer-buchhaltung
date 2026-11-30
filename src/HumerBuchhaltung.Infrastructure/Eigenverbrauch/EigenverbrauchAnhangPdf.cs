using System.Globalization;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Infrastructure.PdfDokumente;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HumerBuchhaltung.Infrastructure.Eigenverbrauch;

/// <summary>
/// Lays the annex „Berechnung Eigenverbrauch JJJJ“ out as a calm A4 PDF: one column, headings, rows of
/// values, tables with figures right-aligned, page numbers. What it says comes from <see cref="EigenverbrauchAnhang"/>.
/// </summary>
internal static class EigenverbrauchAnhangPdf
{
    private const string Ink = "#1F2933";
    private const string Muted = "#616E7C";
    private const string Line = "#D9DEE3";

    /// <param name="kennung">Identifies the Buchung in the properties of the file, so that no two annexes are the same file.</param>
    public static byte[] Render(EigenverbrauchAnhang anhang, DateTimeOffset erstellt, TimeZoneInfo zeitzone, string kennung)
    {
        ArgumentNullException.ThrowIfNull(anhang);
        QuestPdfLizenz.Sicherstellen();
        var erstelltText = string.Create(CultureInfo.InvariantCulture, $"Erstellt am {TimeZoneInfo.ConvertTime(erstellt, zeitzone):dd.MM.yyyy} mit Humer Buchhaltung");
        return Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(2.2f, Unit.Centimetre);
                page.MarginVertical(2f, Unit.Centimetre);
                page.DefaultTextStyle(style => style.FontSize(9.5f).FontColor(Ink).LineHeight(1.35f));

                page.Header().PaddingBottom(14).Column(header =>
                {
                    header.Item().Text(anhang.Titel).FontSize(18).SemiBold();
                    header.Item().PaddingTop(2).Text(anhang.Untertitel).FontColor(Muted);
                });

                page.Content().Column(column =>
                {
                    column.Spacing(16);
                    foreach (var abschnitt in anhang.Abschnitte)
                    {
                        // A section of rows and sentences moves to the next page whole; one with a table, which may run
                        // over pages, at least never leaves its heading alone at the foot of a page.
                        var item = column.Item();
                        (abschnitt.Tabelle is null ? item.ShowEntire() : item.EnsureSpace(130)).Element(container => Abschnitt(container, abschnitt));
                    }
                });

                page.Footer().BorderTop(0.5f).BorderColor(Line).PaddingTop(6).Row(row =>
                {
                    row.RelativeItem().Text(erstelltText).FontSize(8).FontColor(Muted);
                    row.AutoItem().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(8).FontColor(Muted));
                        text.Span("Seite ");
                        text.CurrentPageNumber();
                        text.Span(" von ");
                        text.TotalPages();
                    });
                });
            }))
            .WithMetadata(new DocumentMetadata
            {
                Title = anhang.Titel,
                Subject = anhang.Untertitel,
                Keywords = $"{anhang.Stichworte}; {kennung}",
                Creator = "Humer Buchhaltung",
                CreationDate = erstellt,
                ModifiedDate = erstellt,
            })
            .GeneratePdf();
    }

    private static void Abschnitt(IContainer container, AnhangAbschnitt abschnitt) =>
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().BorderBottom(0.5f).BorderColor(Line).PaddingBottom(3).Text(abschnitt.Ueberschrift).FontSize(11.5f).SemiBold();

            foreach (var wert in abschnitt.Werte)
            {
                column.Item().Row(row =>
                {
                    row.ConstantItem(6.2f, Unit.Centimetre).Text(wert.Bezeichnung).FontColor(Muted);
                    row.RelativeItem().Text(wert.Wert);
                });
            }

            if (abschnitt.Tabelle is { } tabelle)
            {
                column.Item().PaddingTop(4).Element(inner => Tabelle(inner, tabelle));
            }

            foreach (var absatz in abschnitt.Absaetze)
            {
                column.Item().Text(absatz);
            }
        });

    private static void Tabelle(IContainer container, AnhangTabelle tabelle) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var index = 0; index < tabelle.Kopf.Count; index++)
                {
                    columns.RelativeColumn(index < tabelle.ZahlenAb ? 1.4f : 1f);
                }
            });

            table.Header(header =>
            {
                for (var index = 0; index < tabelle.Kopf.Count; index++)
                {
                    Zelle(header.Cell().BorderBottom(0.5f).BorderColor(Line), tabelle, index, tabelle.Kopf[index], kopf: true);
                }
            });

            foreach (var zeile in tabelle.Zeilen)
            {
                for (var index = 0; index < tabelle.Kopf.Count; index++)
                {
                    Zelle(table.Cell(), tabelle, index, index < zeile.Count ? zeile[index] : string.Empty, kopf: false);
                }
            }

            if (tabelle.Summe is { } summe)
            {
                for (var index = 0; index < tabelle.Kopf.Count; index++)
                {
                    Zelle(table.Cell().BorderTop(0.5f).BorderColor(Line), tabelle, index, index < summe.Count ? summe[index] : string.Empty, kopf: true);
                }
            }
        });

    private static void Zelle(IContainer cell, AnhangTabelle tabelle, int index, string text, bool kopf)
    {
        var padded = cell.PaddingVertical(2).PaddingHorizontal(3);
        var aligned = index >= tabelle.ZahlenAb ? padded.AlignRight() : padded.AlignLeft();
        var span = aligned.Text(text).FontSize(8.5f);
        if (kopf)
        {
            span.SemiBold().FontColor(Muted);
        }
    }
}
