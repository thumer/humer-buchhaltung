namespace HumerBuchhaltung.Application.Uploads;

/// <summary>The kinds of files the application accepts as a Beleg or other document.</summary>
public enum UploadKind
{
    Pdf,
    Jpeg,
    Png,
    Heic,
    Webp,
}

public enum UploadProblem
{
    Empty,
    TooLarge,

    /// <summary>The content is none of the accepted kinds, whatever the file is called.</summary>
    UnknownContent,

    /// <summary>The name claims another kind than the content is, for example "rechnung.pdf" with a program inside.</summary>
    NameDoesNotMatchContent,
}

public sealed record UploadCheckResult(UploadKind? Kind, UploadProblem? Problem)
{
    public bool IsAccepted => Problem is null;
}

/// <summary>
/// Decides whether an uploaded file is accepted. The decision looks at the first bytes of the
/// content, never at the name or at what the browser claims: both are chosen by the sender.
/// </summary>
public static class UploadCheck
{
    /// <summary>Generous for a scanned multi-page PDF, small enough to keep one upload from filling the storage.</summary>
    public const long MaxBytes = 25 * 1024 * 1024;

    /// <summary>How many bytes from the start of the file <see cref="Inspect"/> needs.</summary>
    public const int HeaderLength = 16;

    /// <param name="header">The first bytes of the file, at least <see cref="HeaderLength"/> if the file is that long.</param>
    public static UploadCheckResult Inspect(string? fileName, long length, ReadOnlySpan<byte> header)
    {
        if (length <= 0 || header.IsEmpty)
        {
            return new UploadCheckResult(null, UploadProblem.Empty);
        }

        if (length > MaxBytes)
        {
            return new UploadCheckResult(null, UploadProblem.TooLarge);
        }

        if (Detect(header) is not { } kind)
        {
            return new UploadCheckResult(null, UploadProblem.UnknownContent);
        }

        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return extension.Length > 0 && !Extensions(kind).Contains(extension)
            ? new UploadCheckResult(kind, UploadProblem.NameDoesNotMatchContent)
            : new UploadCheckResult(kind, null);
    }

    /// <summary>Recognises the kind of file by its signature, or returns null.</summary>
    public static UploadKind? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith("%PDF-"u8))
        {
            return UploadKind.Pdf;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return UploadKind.Jpeg;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return UploadKind.Png;
        }

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return UploadKind.Webp;
        }

        // Photos from an iPhone: an ISO media file whose brand names the HEIC family.
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = header[8..12];
            if (brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8))
            {
                return UploadKind.Heic;
            }
        }

        return null;
    }

    private static string[] Extensions(UploadKind kind) => kind switch
    {
        UploadKind.Pdf => [".pdf"],
        UploadKind.Jpeg => [".jpg", ".jpeg"],
        UploadKind.Png => [".png"],
        UploadKind.Heic => [".heic", ".heif"],
        UploadKind.Webp => [".webp"],
        _ => [],
    };
}
