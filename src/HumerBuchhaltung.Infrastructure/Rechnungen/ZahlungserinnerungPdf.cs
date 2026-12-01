using HumerBuchhaltung.Domain.Rechnungen;
using HumerBuchhaltung.Infrastructure.Export;
using QuestPDF.Fluent;
using static HumerBuchhaltung.Infrastructure.Export.ExportText;

namespace HumerBuchhaltung.Infrastructure.Rechnungen;

/// <summary>One open invoice as the reminder lists it.</summary>
internal sealed record ErinnerungPosten(string Nummer, DateOnly Rechnungsdatum, DateOnly FaelligAm, decimal Betrag);

internal sealed record ZahlungserinnerungDaten(
    Guid Kennung,
    DateOnly Datum,
    Briefkopf Aussteller,
    RechnungEmpfaenger Empfaenger,
    IReadOnlyList<ErinnerungPosten> Rechnungen,
    Zahlungskonto? Konto,
    DateTimeOffset Erstellt);

/// <summary>
/// A calm payment reminder (requirement H-05): friendly words, the open invoices of one customer with their amounts and due
/// dates, the sum and where to pay. No dunning fees, no threats; sent by the family themselves.
/// </summary>
internal static class ZahlungserinnerungPdf
{
    public static string Dateiname(DateOnly datum) => $"Zahlungserinnerung {Datum(datum)}.pdf";

    public static byte[] Render(ZahlungserinnerungDaten daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        var summe = daten.Rechnungen.Sum(rechnung => rechnung.Betrag);
        var mehrere = daten.Rechnungen.Count > 1;
        return RechnungPdf.Dokument(daten.Aussteller, "Zahlungserinnerung", $"Zahlungserinnerung {daten.Kennung:D}", daten.Erstellt, column =>
        {
            RechnungPdf.Kopfbereich(column, daten.Aussteller, daten.Empfaenger, [("Datum", Datum(daten.Datum))]);
            column.Item().PaddingTop(18).Text("Zahlungserinnerung").FontSize(16).SemiBold();
            column.Item().PaddingTop(6).Text("Sehr geehrte Damen und Herren,");
            column.Item().Text(mehrere
                ? "vielleicht ist es Ihrer Aufmerksamkeit entgangen: Für die folgenden Rechnungen konnten wir noch keinen Zahlungseingang feststellen."
                : "vielleicht ist es Ihrer Aufmerksamkeit entgangen: Für die folgende Rechnung konnten wir noch keinen Zahlungseingang feststellen.");

            PdfBericht.Tabelle(
                column,
                [new("Rechnung", 1.6f), new("vom", 1.2f), new("fällig am", 1.2f), new("Betrag €", 1.4f, Rechts: true)],
                [
                    .. daten.Rechnungen.Select(rechnung => new PdfZeile([rechnung.Nummer, Datum(rechnung.Rechnungsdatum), Datum(rechnung.FaelligAm), Betrag(rechnung.Betrag)])),
                    new PdfZeile(["Offen gesamt", string.Empty, string.Empty, Betrag(summe)], Summe: true),
                ]);

            var konto = daten.Konto is { } k
                ? $" auf das Konto IBAN {RechnungPdf.Iban(k.Iban)}{(k.Bic is { } bic ? $", BIC {bic}" : string.Empty)}{(k.Inhaber is { } inhaber ? $", lautend auf {inhaber}" : string.Empty)}"
                : string.Empty;
            column.Item().PaddingTop(8).Text($"Wir bitten Sie, den offenen Betrag von {Euro(summe)} in den nächsten Tagen{konto} zu überweisen.");
            column.Item().Text("Sollten Sie die Zahlung bereits veranlasst haben, betrachten Sie dieses Schreiben bitte als gegenstandslos. Bei Fragen melden Sie sich gerne.");
            column.Item().PaddingTop(10).Text("Mit freundlichen Grüßen");
            column.Item().Text(daten.Aussteller.Name);
        });
    }
}
