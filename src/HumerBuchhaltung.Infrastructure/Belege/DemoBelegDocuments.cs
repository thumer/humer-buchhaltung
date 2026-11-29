using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// Draws the fictitious documents of the demo mode in code: invoices as one-page PDFs, till
/// receipts as photos (PNG). Every one says on its face that it is an example with made-up data.
/// The output depends on nothing but the input, so the same document always has the same SHA-256.
/// </summary>
internal static class DemoBelegDocuments
{
    /// <summary>One line of text on an A4 page; positions in points from the bottom left.</summary>
    public sealed record PdfLine(float X, float Y, float Size, string Text, bool Bold = false);

    /// <summary>A one-page A4 PDF with the given lines in Helvetica, plus thin rules at the given heights.</summary>
    public static byte[] Pdf(IReadOnlyList<PdfLine> lines, IReadOnlyList<float> rules)
    {
        var content = new StringBuilder();
        content.Append("0.6 0.6 0.6 RG 0.5 w\n");
        foreach (var y in rules)
        {
            content.Append(CultureInfo.InvariantCulture, $"56 {y:0.##} m 539 {y:0.##} l S\n");
        }

        foreach (var line in lines)
        {
            content.Append(CultureInfo.InvariantCulture, $"BT /{(line.Bold ? "F2" : "F1")} {line.Size:0.##} Tf {line.X:0.##} {line.Y:0.##} Td (")
                .Append(PdfString(line.Text))
                .Append(") Tj ET\n");
        }

        var stream = Encoding.Latin1.GetBytes(content.ToString());
        byte[] contentObject = [.. Ascii($"<< /Length {stream.Length} >>\nstream\n"), .. stream, .. Ascii("\nendstream")];
        byte[][] objects =
        [
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            contentObject,
        ];

        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(output.Position);
            Write(output, $"{index + 1} 0 obj\n");
            output.Write(objects[index]);
            Write(output, "\nendobj\n");
        }

        var xref = output.Position;
        Write(output, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Write(output, $"{offset.ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
        }

        Write(output, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>
    /// A till receipt photographed on a grey table: a white slip with the given lines in a simple
    /// pixel font (capital letters, digits, a few signs). A line starting with "#" is printed large.
    /// </summary>
    public static byte[] ReceiptPhoto(IReadOnlyList<string> lines)
    {
        const int Width = 420;
        const int Margin = 44;
        const int Padding = 18;
        var height = 120 + lines.Sum(line => line.StartsWith('#') ? 34 : 22);
        var pixels = new byte[Width * height];

        // The table: a soft gradient, as light falls on it.
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                pixels[(y * Width) + x] = (byte)(96 + ((x + y) * 40 / (Width + height)));
            }
        }

        // The slip, with a faint shadow on the right and below.
        Fill(pixels, Width, Margin + 6, 46, Width - Margin + 6, height - 34, 70);
        Fill(pixels, Width, Margin, 40, Width - Margin, height - 40, 244);

        var top = 40 + Padding;
        foreach (var line in lines)
        {
            var large = line.StartsWith('#');
            var text = large ? line[1..] : line;
            var scale = large ? 3 : 2;
            var textWidth = text.Length * 6 * scale;
            var left = large ? (Width - textWidth) / 2 : Margin + Padding;
            DrawText(pixels, Width, left, top, scale, text);
            top += large ? 34 : 22;
        }

        return Png(Width, height, pixels);
    }

    private static void Write(Stream output, string text) => output.Write(Encoding.Latin1.GetBytes(text));

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    /// <summary>Text in WinAnsi with the three characters PDF strings reserve escaped; the euro sign has its own code there.</summary>
    private static string PdfString(string text)
    {
        var escaped = new StringBuilder();
        foreach (var character in text)
        {
            switch (character)
            {
                case '(' or ')' or '\\':
                    escaped.Append('\\').Append(character);
                    break;
                case '€':
                    escaped.Append('\u0080');
                    break;
                case '–':
                    escaped.Append('\u0096');
                    break;
                case < 'Ā':
                    escaped.Append(character);
                    break;
                default:
                    escaped.Append('?');
                    break;
            }
        }

        return escaped.ToString();
    }

    private static void Fill(byte[] pixels, int width, int left, int top, int right, int bottom, byte value)
    {
        for (var y = top; y < bottom; y++)
        {
            pixels.AsSpan((y * width) + left, right - left).Fill(value);
        }
    }

    private static void DrawText(byte[] pixels, int width, int left, int top, int scale, string text)
    {
        var height = pixels.Length / width;
        for (var index = 0; index < text.Length; index++)
        {
            var rows = Glyph(char.ToUpperInvariant(text[index]));
            for (var row = 0; row < 7; row++)
            {
                for (var column = 0; column < 5; column++)
                {
                    if ((rows[row] & (0x10 >> column)) == 0)
                    {
                        continue;
                    }

                    var x0 = left + (((index * 6) + column) * scale);
                    var y0 = top + (row * scale);
                    if (x0 + scale <= width && y0 + scale <= height)
                    {
                        Fill(pixels, width, x0, y0, x0 + scale, y0 + scale, 40);
                    }
                }
            }
        }
    }

    /// <summary>Eight-bit greyscale PNG, unfiltered rows, compressed with zlib.</summary>
    private static byte[] Png(int width, int height, byte[] pixels)
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(pixels, y * width, width);
            }
        }

        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BigEndian(header, 0, width);
        BigEndian(header, 4, height);
        header[8] = 8; // bit depth
        header[9] = 0; // greyscale
        Chunk(output, "IHDR", header);
        Chunk(output, "IDAT", raw.ToArray());
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, data.Length);
        output.Write(length);
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        output.Write(typed);
        var crc = new byte[4];
        BigEndian(crc, 0, unchecked((int)Crc32(typed)));
        output.Write(crc);
    }

    private static void BigEndian(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>Rows of a 5×7 pixel font, the leftmost pixel in the highest of five bits.</summary>
    private static byte[] Glyph(char character) => character switch
    {
        'A' => [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'B' => [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        'C' => [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        'D' => [0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C],
        'E' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        'F' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        'G' => [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        'H' => [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'I' => [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        'J' => [0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C],
        'K' => [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        'L' => [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        'M' => [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        'N' => [0x11, 0x11, 0x19, 0x15, 0x13, 0x11, 0x11],
        'O' => [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'P' => [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        'Q' => [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
        'R' => [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        'S' => [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        'T' => [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        'U' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'V' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        'W' => [0x11, 0x11, 0x11, 0x15, 0x15, 0x15, 0x0A],
        'X' => [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        'Y' => [0x11, 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04],
        'Z' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        '0' => [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        '1' => [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        '2' => [0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F],
        '3' => [0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E],
        '4' => [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        '5' => [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        '6' => [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        '7' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        '8' => [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        '9' => [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        ',' => [0x00, 0x00, 0x00, 0x00, 0x0C, 0x04, 0x08],
        '.' => [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
        '-' => [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        ':' => [0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00],
        '/' => [0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x00],
        '%' => [0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03],
        '*' => [0x00, 0x04, 0x15, 0x0E, 0x15, 0x04, 0x00],
        _ => [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
    };
}
