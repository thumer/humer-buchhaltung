using System.Globalization;
using System.Text;

namespace HumerBuchhaltung.Application.Export;

/// <summary>
/// Names of exported files and of the entries of a Jahresmappe: valid on Windows, of bounded length,
/// and, where a program might not understand anything else, plain ASCII.
/// </summary>
public static class ExportDateinamen
{
    /// <summary>Characters Windows does not allow in a name, besides control characters.</summary>
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>Names Windows reserves for devices, also with an ending.</summary>
    private static readonly string[] Reserved =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    /// <summary>
    /// A name as offered for saving: what Windows forbids becomes a space, runs of spaces become one,
    /// no dot or space at the end, at most <paramref name="maxLength"/> characters. Umlauts stay; the
    /// download carries them in <c>filename*</c> and <see cref="Ascii"/> in the plain <c>filename</c>.
    /// </summary>
    public static string Windows(string name, int maxLength = 120)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            text.Append(char.IsControl(character) || Array.IndexOf(Forbidden, character) >= 0 ? ' ' : character);
        }

        var cleaned = Collapse(text.ToString());
        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength];
        }

        cleaned = cleaned.TrimEnd(' ', '.');
        if (cleaned.Length == 0)
        {
            return "Export";
        }

        var stem = cleaned.Split('.')[0];
        return Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase) ? $"_{cleaned}" : cleaned;
    }

    /// <summary>
    /// The same name in plain ASCII: German umlauts and ß spelt out (ä → ae), other accents dropped,
    /// anything else that is not ASCII becomes an underscore. For entries of the ZIP archive, which
    /// older unpackers read in a code page of their own, and for the plain <c>filename</c> of a download.
    /// </summary>
    public static string Ascii(string name, int maxLength = 120)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            switch (character)
            {
                case 'ä': text.Append("ae"); break;
                case 'ö': text.Append("oe"); break;
                case 'ü': text.Append("ue"); break;
                case 'Ä': text.Append("Ae"); break;
                case 'Ö': text.Append("Oe"); break;
                case 'Ü': text.Append("Ue"); break;
                case 'ß': text.Append("ss"); break;
                case '–' or '—': text.Append('-'); break;
                default: text.Append(character); break;
            }
        }

        var decomposed = text.ToString().Normalize(NormalizationForm.FormD);
        var ascii = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            ascii.Append(character is >= ' ' and <= '~' ? character : '_');
        }

        return Windows(ascii.ToString(), maxLength);
    }

    /// <summary>One part of a composed name (partner, Belegnummer): ASCII, no spaces, at most <paramref name="maxLength"/> characters.</summary>
    public static string Teil(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var ascii = Ascii(value, maxLength * 2).Replace(' ', '-').Replace('_', '-');
        while (ascii.Contains("--", StringComparison.Ordinal))
        {
            ascii = ascii.Replace("--", "-", StringComparison.Ordinal);
        }

        ascii = ascii.Trim('-', '.');
        return ascii.Length > maxLength ? ascii[..maxLength].TrimEnd('-', '.') : ascii;
    }

    private static string Collapse(string value)
    {
        var text = new StringBuilder(value.Length);
        var space = false;
        foreach (var character in value.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                if (!space)
                {
                    text.Append(' ');
                }

                space = true;
                continue;
            }

            space = false;
            text.Append(character);
        }

        return text.ToString();
    }
}
