using System.IO.Compression;
using System.Text;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// The smallest real files of each kind a Beleg can be, built here in code with nothing but a
/// marker inside. Different markers give different contents and so different fingerprints.
/// </summary>
internal static class TestFiles
{
    /// <summary>A one-page PDF that a viewer opens, with the marker as its only text.</summary>
    public static byte[] Pdf(string marker = "Beispiel")
    {
        var text = $"BT /F1 12 Tf 72 720 Td ({marker}) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        offsets.ForEach(offset => pdf.Append($"{offset:D10} 00000 n \n"));
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    /// <summary>A 2×2 greyscale PNG whose pixels are taken from the marker.</summary>
    public static byte[] Png(string marker = "Beispiel")
    {
        var shade = (byte)(Encoding.UTF8.GetBytes(marker).Aggregate(17, (sum, value) => (sum * 31) + value) & 0xFF);
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write([0, shade, 255, 0, 255, shade]);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", [0, 0, 0, 2, 0, 0, 0, 2, 8, 0, 0, 0, 0]);
        Chunk(png, "tEXt", Encoding.Latin1.GetBytes($"Comment\0{marker}"));
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>
    /// Start of image, the marker in a comment segment, then tables, frame and scan of a 1×1 grey
    /// picture. The check by content reads only the beginning; the browser test uses a picture drawn by the browser.
    /// </summary>
    public static byte[] Jpeg(string marker = "Beispiel")
    {
        var comment = Encoding.ASCII.GetBytes(marker);
        var length = comment.Length + 2;
        byte[] withComment = [0xFF, 0xD8, 0xFF, 0xFE, (byte)(length >> 8), (byte)length, .. comment];
        return [.. withComment, .. Convert.FromHexString(JpegBody)];
    }

    /// <summary>A 1×1 lossless WebP; the marker follows in a chunk of its own, which readers skip.</summary>
    public static byte[] Webp(string marker = "Beispiel")
    {
        var extra = Encoding.ASCII.GetBytes(marker.Length % 2 == 0 ? marker : marker + " ");
        byte[] image = [0x56, 0x50, 0x38, 0x4C, 0x0D, 0x00, 0x00, 0x00, 0x2F, 0x00, 0x00, 0x00, 0x10, 0x07, 0x10, 0x11, 0x11, 0x88, 0x88, 0xFE, 0x07, 0x00];
        byte[] chunk = [.. "XTRA"u8, (byte)extra.Length, 0, 0, 0, .. extra];
        var size = 4 + image.Length + chunk.Length;
        return [.. "RIFF"u8, (byte)size, (byte)(size >> 8), 0, 0, .. "WEBP"u8, .. image, .. chunk];
    }

    /// <summary>The start of a HEIC photo as an iPhone writes it: recognisable, but no browser beyond Safari shows it.</summary>
    public static byte[] Heic() =>
        [0x00, 0x00, 0x00, 0x18, .. "ftypheic"u8, 0x00, 0x00, 0x00, 0x00, .. "mif1heic"u8, .. new byte[64]];

    /// <summary>A Windows program: what a disguised file most likely is.</summary>
    public static byte[] Program() => [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, .. new byte[100]];

    // Quantisation and Huffman tables, frame, scan and end of a 1×1 grey JPEG, after the comment segment.
    private const string JpegBody =
        "FFDB004300080606070605080707070909080A0C140D0C0B0B0C1912130F141D1A1F1E1D1A1C1C20242E2720222C231C1C2837292C30313434341F27393D38323C2E333432" +
        "FFC0000B080001000101011100" +
        "FFC4001F0000010501010101010100000000000000000102030405060708090A0B" +
        "FFC400B5100002010303020403050504040000017D01020300041105122131410613516107227114328191A1082342B1C11552D1F02433627282090A161718191A25262728292A3435363738393A434445464748494A535455565758595A636465666768696A737475767778797A838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE1E2E3E4E5E6E7E8E9EAF1F2F3F4F5F6F7F8F9FA" +
        "FFDA0008010100003F00D2CF20FFD9";

    private static void Chunk(Stream png, string type, byte[] data)
    {
        png.Write([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        png.Write(typed);
        var crc = 0xFFFFFFFFu;
        foreach (var value in typed)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        crc = ~crc;
        png.Write([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
    }
}
