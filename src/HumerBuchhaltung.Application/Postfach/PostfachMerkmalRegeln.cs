using System.Globalization;
using System.Text;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// Whether the text of a document itself says which Mandant it belongs to: the application looks for the marks of each
/// Mandant (<see cref="PostfachFirma.Merkmale"/>: its name, its UID, the names of its persons) in the text. The language
/// model only names a Mandant; it counts as certain only where this rule confirms it, so that a weak or misled model leads
/// to more attachments waiting for a person, never to a wrong confident placement.
/// </summary>
/// <remarks>
/// <para>
/// Text and marks are compared in one normal form: lower case; „ä“, „ö“, „ü“, „ß“ as „ae“, „oe“, „ue“, „ss“ and other accents
/// dropped („é“ as „e“); everything that is neither letter nor digit (spaces, line breaks, punctuation) removed. So „ATU 1234
/// 5678“ equals „ATU12345678“, „Muster  GesbR“ equals „Muster-GesbR“ and „Maerz“ equals „März“. A mark is found only from the
/// start of a word to the end of a word: „Solar“ is not found in „Photovoltaiksolaranlage“, „ATU12345678“ not in
/// „ATU123456789“. A mark of fewer than <see cref="MinZeichen"/> letters and digits is ignored: it would be found everywhere.
/// </para>
/// <para>
/// A place where a mark of one Mandant is found does not count for it when a mark of another Mandant is found at the same
/// place or around it: of „Bernd Beispiel“ (one Mandant) and „Bernd Beispiel Vermittlung“ (another), the text „Bernd
/// Beispiel Vermittlung“ counts for the second only, the text „Bernd Beispiel, Hauptplatz 1“ for the first; a mark both have
/// counts for neither. The text confirms a Mandant exactly when places count for it and for no other Mandant.
/// </para>
/// </remarks>
public static class PostfachMerkmalRegeln
{
    /// <summary>A mark with fewer letters and digits than this (after the normal form) is ignored.</summary>
    public const int MinZeichen = 4;

    /// <summary>
    /// The one of <paramref name="firmen"/> the text confirms, or null: when no mark is found, or marks of more than one
    /// Mandant count.
    /// </summary>
    public static PostfachFirma? BestaetigteFirma(string? text, IReadOnlyList<PostfachFirma> firmen)
    {
        ArgumentNullException.ThrowIfNull(firmen);
        if (string.IsNullOrWhiteSpace(text) || firmen.Count == 0)
        {
            return null;
        }

        var fundstellen = Fundstellen(text, firmen);

        // A place counts only where no mark of another Mandant is found at the same place or around it.
        var zaehlen = fundstellen
            .Where(fund => !fundstellen.Any(andere => andere.Firma != fund.Firma && andere.Von <= fund.Von && fund.Bis <= andere.Bis))
            .Select(fund => fund.Firma)
            .Distinct()
            .ToList();
        return zaehlen.Count == 1 ? firmen[zaehlen[0]] : null;
    }

    /// <summary>
    /// Whether the text carries any mark of any of <paramref name="firmen"/>, also one they share or marks of several: then it
    /// has to do with one of them, even where it is not clear with which.
    /// </summary>
    public static bool NenntEineFirma(string? text, IReadOnlyList<PostfachFirma> firmen)
    {
        ArgumentNullException.ThrowIfNull(firmen);
        return !string.IsNullOrWhiteSpace(text) && Fundstellen(text, firmen).Count > 0;
    }

    /// <summary>Every place in the normal form of the text where a mark of one of the Mandanten stands as whole words.</summary>
    private static List<(int Firma, int Von, int Bis)> Fundstellen(string text, IReadOnlyList<PostfachFirma> firmen)
    {
        var (kompakt, grenzen) = Normalform(text);
        var fundstellen = new List<(int Firma, int Von, int Bis)>();
        for (var firma = 0; firma < firmen.Count; firma++)
        {
            foreach (var merkmal in firmen[firma].Merkmale ?? [])
            {
                var gesucht = Normalform(merkmal ?? string.Empty).Kompakt;
                if (gesucht.Length < MinZeichen)
                {
                    continue;
                }

                for (var stelle = kompakt.IndexOf(gesucht, StringComparison.Ordinal); stelle >= 0; stelle = kompakt.IndexOf(gesucht, stelle + 1, StringComparison.Ordinal))
                {
                    if (grenzen[stelle] && grenzen[stelle + gesucht.Length])
                    {
                        fundstellen.Add((firma, stelle, stelle + gesucht.Length));
                    }
                }
            }
        }

        return fundstellen;
    }

    /// <summary>Whether the text confirms the Mandant <paramref name="mandantId"/> (see <see cref="BestaetigteFirma"/>).</summary>
    public static bool Bestaetigt(string? text, IReadOnlyList<PostfachFirma> firmen, Guid mandantId) =>
        BestaetigteFirma(text, firmen) is { } firma && firma.MandantId == mandantId;

    /// <summary>
    /// The text in the normal form, letters and digits only, and where words start and end in it
    /// (<c>Grenzen[i]</c>: a word starts or ends before position <c>i</c>; one longer than the text).
    /// </summary>
    private static (string Kompakt, bool[] Grenzen) Normalform(string text)
    {
        var gefaltet = new StringBuilder(text.Length);
        foreach (var zeichen in text.ToLowerInvariant())
        {
            gefaltet.Append(zeichen switch
            {
                'ä' => "ae",
                'ö' => "oe",
                'ü' => "ue",
                'ß' or 'ẞ' => "ss",
                _ => zeichen.ToString(),
            });
        }

        var kompakt = new StringBuilder(gefaltet.Length);
        var grenzen = new List<bool> { true };
        var trennung = false;
        foreach (var zeichen in gefaltet.ToString().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(zeichen) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (!char.IsLetterOrDigit(zeichen))
            {
                trennung = true;
                continue;
            }

            if (trennung && kompakt.Length > 0)
            {
                grenzen[^1] = true;
            }

            trennung = false;
            kompakt.Append(zeichen);
            grenzen.Add(false);
        }

        grenzen[^1] = true;
        return (kompakt.ToString(), [.. grenzen]);
    }
}
