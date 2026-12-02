using HumerBuchhaltung.Domain.Bank;
using UglyToad.PdfPig;

namespace HumerBuchhaltung.Infrastructure.Bank;

/// <summary>
/// The words of a PDF with their places, from its text layer (PdfPig), for <see cref="ElbaPdf"/>. Nothing is guessed: a
/// scan has no words, and a PDF that cannot be opened (damaged, encrypted) gives null.
/// </summary>
internal static class PdfTextschicht
{
    /// <summary>A list of years has a few dozen pages; far more is no bank list.</summary>
    private const int MaxSeiten = 500;

    public static IReadOnlyList<PdfSeite>? Lesen(byte[] inhalt)
    {
        try
        {
            using var dokument = PdfDocument.Open(inhalt);
            if (dokument.NumberOfPages > MaxSeiten)
            {
                return null;
            }

            var seiten = new List<PdfSeite>(dokument.NumberOfPages);
            foreach (var seite in dokument.GetPages())
            {
                seiten.Add(new PdfSeite(
                    seite.Number,
                    [.. seite.GetWords().Select(wort => new PdfWort(wort.Text, wort.BoundingBox.Left, wort.BoundingBox.Right, wort.BoundingBox.Bottom))]));
            }

            return seiten;
        }
#pragma warning disable CA1031 // Whatever a broken or foreign PDF throws, it is no statement this application reads.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
