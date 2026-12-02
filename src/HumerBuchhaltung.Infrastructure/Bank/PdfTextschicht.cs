using System.Diagnostics;
using HumerBuchhaltung.Domain.Bank;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>
/// The words of a PDF with their places, from its text layer (PdfPig), for <see cref="ElbaPdf"/>. Nothing is guessed: a
/// scan has no words, and a PDF that cannot be opened (damaged, encrypted) gives no pages. A PDF far larger than a list of
/// bookings – too many pages or words, or reading longer than a request should take – is given up page by page
/// (PdfPig reads one page at a time and offers no cancellation inside a page).
/// </summary>
internal static class PdfTextschicht
{
    /// <summary>A list of years has a few dozen pages; far more is no bank list.</summary>
    private const int MaxSeiten = 500;

    /// <summary>A full page of the list has a few hundred words.</summary>
    private const int MaxWoerter = 250_000;

    private static readonly TimeSpan MaxDauer = TimeSpan.FromSeconds(20);

    /// <summary>The pages, or null with <paramref name="zuGross"/> false for a PDF that cannot be read, true for one too large.</summary>
    public static IReadOnlyList<PdfSeite>? Lesen(byte[] inhalt, CancellationToken cancellationToken, out bool zuGross)
    {
        zuGross = false;
        var uhr = Stopwatch.StartNew();
        try
        {
            using var dokument = PdfDocument.Open(inhalt);
            if (dokument.NumberOfPages > MaxSeiten)
            {
                zuGross = true;
                return null;
            }

            var seiten = new List<PdfSeite>(dokument.NumberOfPages);
            var woerter = 0;
            for (var nummer = 1; nummer <= dokument.NumberOfPages; nummer++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var seite = dokument.GetPage(nummer);
                var liste = seite.GetWords().Select(wort => new PdfWort(wort.Text, wort.BoundingBox.Left, wort.BoundingBox.Right, wort.BoundingBox.Bottom)).ToList();
                woerter += liste.Count;
                if (woerter > MaxWoerter || uhr.Elapsed > MaxDauer)
                {
                    zuGross = true;
                    return null;
                }

                seiten.Add(new PdfSeite(seite.Number, liste));
            }

            return seiten;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever a broken or foreign PDF throws, it is no statement this application reads.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
