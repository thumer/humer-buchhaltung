using QuestPDF.Infrastructure;

namespace HumerBuchhaltung.Infrastructure.PdfDokumente;

/// <summary>
/// The one place that states QuestPDF's licence, which the library asks for before the first
/// document. Every class that lays out a PDF calls <see cref="Sicherstellen"/> first.
/// </summary>
internal static class QuestPdfLizenz
{
    private static readonly Lock Gate = new();
    private static bool s_gesetzt;

    /// <summary>
    /// The Community licence covers this use: a family's own books, no revenue (README, „Hinweise zu
    /// Bibliotheken“). Setting it twice does no harm; the lock only keeps the first documents of
    /// parallel requests from racing.
    /// </summary>
    public static void Sicherstellen()
    {
        if (Volatile.Read(ref s_gesetzt))
        {
            return;
        }

        lock (Gate)
        {
            QuestPDF.Settings.License = LicenseType.Community;
            Volatile.Write(ref s_gesetzt, true);
        }
    }
}
