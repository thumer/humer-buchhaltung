using System.Globalization;
using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Export;
using HumerBuchhaltung.Infrastructure.PdfDokumente;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static HumerBuchhaltung.Infrastructure.Export.ExportText;

namespace HumerBuchhaltung.Infrastructure.Rechnungen;

/// <summary>
/// The issuer as the letterhead and the footer print it, from the Stammdaten of the Mandant. Steuernummer and Finanzamt are
/// not among it: an Austrian invoice needs the UID of an issuer who has one (§ 11 UStG 1994), not the tax number.
/// </summary>
internal sealed record Briefkopf(
    string Name,
    string? Rechtsform,
    string Strasse,
    string PlzOrt,
    string? Telefon,
    string? Email,
    string? Uid);

/// <summary>The account the payment goes to.</summary>
internal sealed record Zahlungskonto(string Iban, string? Bic, string? Bank, string? Inhaber);

/// <summary>One line as printed, with the order details of a commission line.</summary>
internal sealed record RechnungPdfPosition(
    int Nr,
    string Bezeichnung,
    decimal Menge,
    string? Einheit,
    decimal Einzelpreis,
    string? Auftragsnummer,
    decimal? Auftragssumme,
    decimal? ProvisionssatzProzent,
    bool ProvisionVonHand = false);

/// <summary>
/// Everything an invoice or Stornorechnung prints; every figure comes from <see cref="Betraege"/>, the Fachkern's result.
/// <see cref="AuftragsangabenDrucken"/>: the order details under a commission line are printed (otherwise none at all).
/// <see cref="Vorschau"/>: a draft shown before issuing; every page carries a large, light „Vorschau“ behind the content.
/// </summary>
internal sealed record RechnungPdfDaten(
    Guid RechnungId,
    RechnungArt Art,
    string Nummer,
    DateOnly Rechnungsdatum,
    DateOnly? LeistungVon,
    DateOnly LeistungBis,
    DateOnly FaelligAm,
    string? Betreff,
    string? Text,
    string? Schlusstext,
    Briefkopf Aussteller,
    RechnungEmpfaenger Empfaenger,
    UmsatzsteuerStatus Umsatzsteuer,
    string? Befreiungshinweis,
    IReadOnlyList<RechnungPdfPosition> Positionen,
    Rechnungsbetraege Betraege,
    Zahlungskonto? Konto,
    string? StornoVonNummer,
    DateOnly? StornoVonDatum,
    DateTimeOffset Erstellt,
    bool AuftragsangabenDrucken = true,
    bool Vorschau = false);

/// <summary>
/// An invoice as a calm A4 portrait PDF (requirement H-03): letterhead of the Mandant, the recipient, number and dates, the
/// service period, the lines (a commission line with order number, order sum and rate, unless the invoice says not to), the
/// sums per tax rate or the note on the exemption, the texts, the payment note last, and the mandatory details of the issuer
/// in the footer. The PDF only lays out: every
/// amount is the one the Fachkern calculated. The invoice's ID goes into the properties of the file, so that no two
/// invoices are ever the same file (the Belege recognise a file by its checksum).
/// </summary>
internal static class RechnungPdf
{
    private const string Ink = PdfBericht.Ink;
    private const string Muted = PdfBericht.Muted;
    private const string Line = PdfBericht.Line;
    private const string Sunken = PdfBericht.Sunken;
    private const string Accent = PdfBericht.Accent;

    private static readonly NumberFormatInfo Austrian = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    public static string Dateiname(RechnungArt art, string nummer) =>
        $"{(art == RechnungArt.Stornorechnung ? "Stornorechnung" : "Rechnung")} {Sicher(nummer)}.pdf";

    public static byte[] Render(RechnungPdfDaten daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        var storno = daten.Art == RechnungArt.Stornorechnung;
        var titel = storno ? "Stornorechnung" : "Rechnung";
        var kleinunternehmer = daten.Umsatzsteuer == UmsatzsteuerStatus.Kleinunternehmer;
        var kennung = daten.Vorschau ? $"Vorschau Rechnung {daten.RechnungId:D}" : $"Rechnung {daten.RechnungId:D}";
        return Dokument(daten.Aussteller, $"{(daten.Vorschau ? "Vorschau " : string.Empty)}{titel} {daten.Nummer}", kennung, daten.Erstellt, vorschau: daten.Vorschau, inhalt: column =>
        {
            Kopfbereich(column, daten.Empfaenger,
            [
                (storno ? "Stornorechnung Nr." : "Rechnung Nr.", daten.Nummer),
                ("Rechnungsdatum", Datum(daten.Rechnungsdatum)),
                daten.LeistungVon is { } von && von != daten.LeistungBis
                    ? ("Leistungszeitraum", $"{Datum(von)} – {Datum(daten.LeistungBis)}")
                    : ("Leistungsdatum", Datum(daten.LeistungBis)),
                .. storno ? Array.Empty<(string, string)>() : [("Zahlbar bis", Datum(daten.FaelligAm))],
            ]);

            column.Item().PaddingTop(18).Text($"{titel} {daten.Nummer}").FontSize(16).SemiBold();
            if (storno && daten.StornoVonNummer is { } original)
            {
                column.Item().Text($"zur Rechnung {original}{(daten.StornoVonDatum is { } am ? $" vom {Datum(am)}" : string.Empty)}. Diese Stornorechnung hebt die genannte Rechnung vollständig auf.").FontColor(Muted);
            }

            if (daten.Betreff is { Length: > 0 } betreff)
            {
                column.Item().Text(betreff).SemiBold();
            }

            Positionen(column, daten, kleinunternehmer);
            Summen(column, daten.Betraege, kleinunternehmer);

            if (kleinunternehmer && daten.Befreiungshinweis is { Length: > 0 } hinweis)
            {
                column.Item().PaddingTop(4).Text(hinweis);
            }

            if (daten.Text is { Length: > 0 } text)
            {
                column.Item().PaddingTop(6).Text(text);
            }

            if (daten.Schlusstext is { Length: > 0 } schluss)
            {
                column.Item().PaddingTop(6).Text(schluss);
            }

            // The payment note is the last thing to read: where the money goes, or how the Stornorechnung is settled.
            column.Item().PaddingTop(10).Text(storno
                ? "Der Betrag wird mit der aufgehobenen Rechnung verrechnet. Wurde sie bereits bezahlt, erhalten Sie den Betrag gesondert zurück."
                : Zahlungshinweis(daten));
        });
    }

    /// <summary>
    /// The frame shared by invoice and reminder: A4 portrait, the letterhead (name, street and „PLZ Ort“ on lines of their own,
    /// the contact line), the issuer's mandatory details in the footer, page x of y. With <paramref name="vorschau"/> every page
    /// carries a large, very light, diagonal „Vorschau“ in its background layer, which takes no space: the pages break exactly
    /// as without it.
    /// </summary>
    internal static byte[] Dokument(Briefkopf aussteller, string titel, string kennung, DateTimeOffset erstellt, Action<ColumnDescriptor> inhalt, bool vorschau = false)
    {
        QuestPdfLizenz.Sicherstellen();
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(2.0f, Unit.Centimetre);
            page.MarginTop(1.6f, Unit.Centimetre);
            page.MarginBottom(1.4f, Unit.Centimetre);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(style => style.FontSize(9.5f).FontColor(Ink).LineHeight(1.3f));
            if (vorschau)
            {
                Wasserzeichen(page.Background());
            }

            page.Header().Column(header =>
            {
                header.Item().Text(aussteller.Name).FontSize(14).SemiBold().FontColor(Accent);
                // One line each: street, place, country, telephone, e-mail. The issuer is always in Austria: the Stammdaten of a
                // Mandant have no country.
                var telefon = aussteller.Telefon is { Length: > 0 } nummer ? $"Tel. {nummer}" : null;
                foreach (var zeile in new[] { aussteller.Strasse, aussteller.PlzOrt, Land("AT"), telefon, aussteller.Email }.OfType<string>().Where(teil => teil.Length > 0))
                {
                    header.Item().Text(zeile).FontColor(Muted);
                }

                header.Item().PaddingTop(6).LineHorizontal(0.5f).LineColor(Line);
            });

            page.Content().PaddingTop(14).Column(column =>
            {
                column.Spacing(4);
                inhalt(column);
            });

            page.Footer().PaddingTop(6).BorderTop(0.5f).BorderColor(Line).PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text(Fusszeile(aussteller)).FontSize(7.5f).FontColor(Muted);
                row.AutoItem().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(7.5f).FontColor(Muted));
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
                Title = $"{titel} – {aussteller.Name}",
                Subject = kennung,
                Author = aussteller.Name,
                Creator = "Humer Buchhaltung",
                Producer = "Humer Buchhaltung",
                CreationDate = erstellt,
                ModifiedDate = erstellt,
            })
            .GeneratePdf();
    }

    /// <summary>
    /// The recipient on the left (as for a window envelope), the facts of the document on the right. No sender line above the
    /// recipient: the letterhead says who writes.
    /// </summary>
    internal static void Kopfbereich(ColumnDescriptor column, RechnungEmpfaenger empfaenger, IReadOnlyList<(string Label, string Wert)> angaben)
    {
        column.Item().Row(row =>
        {
            row.RelativeItem(3).Column(adresse =>
            {
                adresse.Item().Text(empfaenger.Name).SemiBold();
                foreach (var zeile in new[]
                         {
                             empfaenger.Zusatz,
                             empfaenger.Strasse,
                             string.Join(" ", new[] { empfaenger.Plz, empfaenger.Ort }.Where(teil => !string.IsNullOrWhiteSpace(teil))),
                             empfaenger.Land is { Length: > 0 } land ? Land(land) : null,
                             empfaenger.Uid is { Length: > 0 } uid ? $"UID: {uid}" : null,
                         })
                {
                    if (!string.IsNullOrWhiteSpace(zeile))
                    {
                        adresse.Item().Text(zeile);
                    }
                }
            });

            row.RelativeItem(2).Table(table =>
            {
                table.ColumnsDefinition(definition =>
                {
                    definition.RelativeColumn(1.2f);
                    definition.RelativeColumn(1);
                });
                foreach (var (label, wert) in angaben)
                {
                    table.Cell().PaddingVertical(1).Text(label).FontColor(Muted);
                    table.Cell().PaddingVertical(1).AlignRight().Text(wert);
                }
            });
        });
    }

    private static void Positionen(ColumnDescriptor column, RechnungPdfDaten daten, bool kleinunternehmer)
    {
        column.Item().PaddingTop(10).Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                definition.ConstantColumn(26);
                definition.RelativeColumn(5);
                definition.RelativeColumn(1.2f);
                definition.RelativeColumn(1.6f);
                if (!kleinunternehmer)
                {
                    definition.RelativeColumn(0.9f);
                }

                definition.RelativeColumn(1.6f);
            });

            table.Header(header =>
            {
                Kopf(header.Cell(), "Pos.");
                Kopf(header.Cell(), "Leistung");
                Kopf(header.Cell().AlignRight(), "Menge");
                Kopf(header.Cell().AlignRight(), kleinunternehmer ? "Einzelpreis €" : "Einzelpreis netto €");
                if (!kleinunternehmer)
                {
                    Kopf(header.Cell().AlignRight(), "USt");
                }

                Kopf(header.Cell().AlignRight(), kleinunternehmer ? "Betrag €" : "Betrag netto €");
            });

            for (var index = 0; index < daten.Positionen.Count; index++)
            {
                var position = daten.Positionen[index];
                var betrag = daten.Betraege.Positionen[index];
                Zelle(table.Cell()).Text(position.Nr.ToString(CultureInfo.InvariantCulture));
                Zelle(table.Cell()).Column(text =>
                {
                    text.Item().Text(position.Bezeichnung);
                    if (daten.AuftragsangabenDrucken && Auftrag(position) is { } auftrag)
                    {
                        text.Item().Text(auftrag).FontSize(8).FontColor(Muted);
                    }
                });
                Zelle(table.Cell()).AlignRight().Text($"{position.Menge.ToString("#,##0.###", Austrian)}{(position.Einheit is { } einheit ? $" {einheit}" : string.Empty)}");
                Zelle(table.Cell()).AlignRight().Text(Betrag(position.Einzelpreis));
                if (!kleinunternehmer)
                {
                    Zelle(table.Cell()).AlignRight().Text(ProzentFest(betrag.SteuersatzProzent));
                }

                Zelle(table.Cell()).AlignRight().Text(Betrag(betrag.Netto));
            }
        });
    }

    private static void Summen(ColumnDescriptor column, Rechnungsbetraege betraege, bool kleinunternehmer)
    {
        column.Item().PaddingTop(6).AlignRight().Width(260).Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                definition.RelativeColumn(2);
                definition.RelativeColumn(1);
            });

            if (!kleinunternehmer)
            {
                foreach (var satz in betraege.JeSteuersatz)
                {
                    Summenzeile(table, $"Summe netto {ProzentFest(satz.SteuersatzProzent)}", Euro(satz.Netto));
                    Summenzeile(table, $"Umsatzsteuer {ProzentFest(satz.SteuersatzProzent)}", Euro(satz.Umsatzsteuer));
                }
            }

            table.Cell().BorderTop(0.75f).BorderColor(Ink).PaddingTop(3).Text(kleinunternehmer ? "Gesamtbetrag" : "Gesamtbetrag brutto").SemiBold().FontSize(11);
            table.Cell().BorderTop(0.75f).BorderColor(Ink).PaddingTop(3).AlignRight().Text(Euro(betraege.Brutto)).SemiBold().FontSize(11);
        });
    }

    private static void Summenzeile(TableDescriptor table, string label, string wert)
    {
        table.Cell().PaddingVertical(1).Text(label).FontColor(Muted);
        table.Cell().PaddingVertical(1).AlignRight().Text(wert);
    }

    private static string Zahlungshinweis(RechnungPdfDaten daten)
    {
        var betrag = Euro(daten.Betraege.Brutto);
        var ziel = $"Bitte überweisen Sie den Betrag von {betrag} bis {Datum(daten.FaelligAm)}";
        return daten.Konto is { } konto
            ? $"{ziel} auf das Konto IBAN {Iban(konto.Iban)}{(konto.Bic is { } bic ? $", BIC {bic}" : string.Empty)}{(konto.Bank is { } bank ? $" ({bank})" : string.Empty)}{(konto.Inhaber is { } inhaber ? $", lautend auf {inhaber}" : string.Empty)}, mit dem Verwendungszweck „{daten.Nummer}“."
            : $"{ziel}, mit dem Verwendungszweck „{daten.Nummer}“.";
    }

    /// <summary>
    /// „Auftrag A-77 · Auftragssumme 20.000,00 € · Provision 3 %“ under a commission line. When the amount was agreed apart
    /// from the rate (<see cref="RechnungPdfPosition.ProvisionVonHand"/>) the rate would make the line read as a wrong sum, so
    /// it says „Provision laut Vereinbarung“ instead: the installer still finds the order by its number and sum.
    /// </summary>
    private static string? Auftrag(RechnungPdfPosition position)
    {
        var teile = new[]
        {
            position.Auftragsnummer is { } nummer ? $"Auftrag {nummer}" : null,
            position.Auftragssumme is { } summe ? $"Auftragssumme {Euro(summe)}" : null,
            position.ProvisionVonHand
                ? (position.Auftragsnummer is not null || position.Auftragssumme is not null ? "Provision laut Vereinbarung" : null)
                : position.ProvisionssatzProzent is { } satz ? $"Provision {ProzentFest(satz)}" : null,
        }.OfType<string>().ToList();
        return teile.Count == 0 ? null : string.Join(" · ", teile);
    }

    /// <summary>
    /// „Vorschau“ large, very light and diagonal across the middle of the page, so that a preview is never taken for the
    /// invoice. The background layer spans the whole page and takes no space from the content. The word is centred on the
    /// page and turned about its own centre (QuestPDF turns about the centre of what the content measures).
    /// </summary>
    private static void Wasserzeichen(IContainer hintergrund)
    {
        hintergrund
            .AlignCenter()
            .AlignMiddle()
            .Rotate(-40)
            .Text("Vorschau")
            .FontSize(80)
            .SemiBold()
            .FontColor(Colors.Grey.Lighten3);
    }

    /// <summary>A rate whose „%“ never wraps to a line of its own: „2,5 %“ with a non-breaking space before the sign.</summary>
    internal static string ProzentFest(decimal satz) => Prozent(satz).Replace(' ', ' ');

    /// <summary>The issuer in one line: name with legal form, address, and the UID when there is one.</summary>
    internal static string Fusszeile(Briefkopf aussteller) =>
        string.Join(" · ", new[]
        {
            aussteller.Rechtsform is { Length: > 0 } rechtsform ? $"{aussteller.Name} ({rechtsform})" : aussteller.Name,
            $"{aussteller.Strasse}, {aussteller.PlzOrt}",
            aussteller.Uid is { Length: > 0 } uid ? $"UID {uid}" : null,
        }.OfType<string>().Where(teil => teil.Length > 0));

    internal static string Iban(string iban) => string.Join(" ", Enumerable.Range(0, (iban.Length + 3) / 4).Select(index => iban.Substring(index * 4, Math.Min(4, iban.Length - (index * 4)))));

    private static string Land(string code) => code switch
    {
        "AT" => "Österreich",
        "DE" => "Deutschland",
        "IT" => "Italien",
        "CH" => "Schweiz",
        "SI" => "Slowenien",
        "CZ" => "Tschechien",
        "HU" => "Ungarn",
        "SK" => "Slowakei",
        _ => code,
    };

    private static IContainer Zelle(IContainer cell) => cell.BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingHorizontal(2);

    private static void Kopf(IContainer cell, string text) =>
        cell.Background(Sunken).BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingHorizontal(2).Text(text).SemiBold();

    /// <summary>A number of an invoice as part of a file name: without characters a file system refuses.</summary>
    private static string Sicher(string nummer) => string.Concat(nummer.Select(zeichen => Path.GetInvalidFileNameChars().Contains(zeichen) || zeichen is '/' or '\\' ? '-' : zeichen));
}
