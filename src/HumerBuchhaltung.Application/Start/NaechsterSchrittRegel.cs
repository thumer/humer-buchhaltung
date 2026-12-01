using HumerBuchhaltung.Domain.Sozialversicherung;

namespace HumerBuchhaltung.Application.Start;

/// <summary>
/// The one step that helps most right now, as the main user accepted it in the prototype: first what
/// is prepared and only needs a confirmation (Eingang), then Belege to review, then a deadline that is
/// close or passed. For a business that writes invoices then: an exceeded Kleinunternehmer limit (the
/// exemption ends), an exceeded limit of the GSVG exemption (a report within a month), an overdue invoice, orders waiting
/// for their invoice, a draft waiting to be issued – money first, paperwork after – and a GSVG limit that comes near. Then expected Buchungen that are missing, then Buchungen without Beleg;
/// with none of these everything is done.
/// </summary>
public static class NaechsterSchrittRegel
{
    /// <summary>A deadline this close (in days), or passed, moves ahead of missing Buchungen.</summary>
    public const int FristBaldTage = 14;

    /// <param name="eingang">Vorschläge waiting in the Eingang.</param>
    /// <param name="belege">Belege waiting for the Belegprüfung.</param>
    /// <param name="naechsteFrist">The earliest deadline not met, if any.</param>
    /// <param name="fehlend">Expected Buchungen that are missing.</param>
    /// <param name="ohneBeleg">Buchungen without Beleg.</param>
    /// <param name="ueberfaellig">Issued invoices past their due day.</param>
    /// <param name="abrechnen">Cases whose order came through and that wait for an invoice.</param>
    /// <param name="entwuerfe">Invoice drafts.</param>
    /// <param name="grenzeUeberschritten">The Kleinunternehmer limit of the year is exceeded.</param>
    /// <param name="gsvg">Where the year stands against the limits of the GSVG exemption; null without that exemption.</param>
    public static NaechsterSchritt Bestimme(
        int eingang,
        int belege,
        Frist? naechsteFrist,
        int fehlend,
        int ohneBeleg,
        int ueberfaellig = 0,
        int abrechnen = 0,
        int entwuerfe = 0,
        bool grenzeUeberschritten = false,
        GsvgStufe? gsvg = null) =>
        eingang > 0 ? NaechsterSchritt.Eingang
        : belege > 0 ? NaechsterSchritt.Belege
        : naechsteFrist is { TageBis: <= FristBaldTage } ? NaechsterSchritt.Frist
        : grenzeUeberschritten ? NaechsterSchritt.Kleinunternehmer
        : gsvg == GsvgStufe.Ueberschritten ? NaechsterSchritt.Sozialversicherung
        : ueberfaellig > 0 ? NaechsterSchritt.Ueberfaellig
        : abrechnen > 0 ? NaechsterSchritt.Abrechnen
        : entwuerfe > 0 ? NaechsterSchritt.Entwurf
        : gsvg == GsvgStufe.NaehertSich ? NaechsterSchritt.Sozialversicherung
        : fehlend > 0 ? NaechsterSchritt.Fehlend
        : ohneBeleg > 0 ? NaechsterSchritt.OhneBeleg
        : NaechsterSchritt.Erledigt;
}
