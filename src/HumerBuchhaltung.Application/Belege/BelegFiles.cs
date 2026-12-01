using HumerBuchhaltung.Application.Uploads;

namespace HumerBuchhaltung.Application.Belege;

/// <summary>
/// Which files the application keeps as a Beleg: what <see cref="UploadCheck"/> recognises by its
/// content and every browser can show inside the application. PDF, JPEG, PNG and WebP qualify.
/// HEIC is recognised but refused: only Safari can show it, so a Beleg in it could not be checked
/// on the desktop. An iPhone sends a JPEG instead when the page asks for one, which it does.
/// </summary>
public static class BelegFiles
{
    /// <summary>
    /// 25 MB, the limit of <see cref="UploadCheck"/>: a phone photo has 2 to 8 MB, a scanned
    /// invoice of several pages rarely more than 10; still small enough that one upload cannot fill the storage.
    /// </summary>
    public const long MaxBytes = UploadCheck.MaxBytes;

    public static bool IsAccepted(UploadKind kind) => MediaType(kind) is not null;

    /// <summary>The content type the file is stored and served with; null for kinds that are not kept.</summary>
    public static string? MediaType(UploadKind kind) => kind switch
    {
        UploadKind.Pdf => "application/pdf",
        UploadKind.Jpeg => "image/jpeg",
        UploadKind.Png => "image/png",
        UploadKind.Webp => "image/webp",
        _ => null,
    };

    /// <summary>Ending of the name in the document store, so that a restored folder opens with the right program.</summary>
    public static string Extension(UploadKind kind) => kind switch
    {
        UploadKind.Pdf => ".pdf",
        UploadKind.Jpeg => ".jpg",
        UploadKind.Png => ".png",
        UploadKind.Webp => ".webp",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of file kept as a Beleg."),
    };

    /// <summary>
    /// The name as chosen when uploading, only for showing it: without folders some browsers
    /// send along, without control characters, at most <paramref name="maxLength"/> characters
    /// with the ending kept. Null when nothing is left.
    /// </summary>
    public static string? CleanFileName(string? fileName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];
        name = new string([.. name.Where(character => !char.IsControl(character))]).Trim();
        if (name.Length == 0)
        {
            return null;
        }

        if (name.Length <= maxLength)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        return extension.Length is > 0 and <= 10
            ? string.Concat(name.AsSpan(0, maxLength - extension.Length), extension)
            : name[..maxLength];
    }
}
