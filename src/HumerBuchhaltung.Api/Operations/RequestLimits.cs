using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Api.Operations;

internal static class RequestLimits
{
    /// <summary>Enough for every JSON request the application knows.</summary>
    public const long DefaultBodyBytes = 1 * 1024 * 1024;

    /// <summary>A seed file with several Mandanten and all their master data.</summary>
    public const long ImportBodyBytes = 5 * 1024 * 1024;

    /// <summary>
    /// A transfer file of the takeover with the assignments made for it. The file itself may have 5 MB, which the
    /// takeover checks with a German sentence; the body may be somewhat larger, so that it gets that far.
    /// </summary>
    public const long UebernahmeBodyBytes = 8 * 1024 * 1024;

    /// <summary>
    /// One Beleg of at most <see cref="BelegFiles.MaxBytes"/> as multipart/form-data. The frame
    /// around the file (boundaries, the name, the content type) takes a few hundred bytes; 64 KB
    /// leaves room for long file names. Larger files are refused by the service with the same 413.
    /// </summary>
    public const long BelegUploadBodyBytes = BelegFiles.MaxBytes + (64 * 1024);

    /// <summary>
    /// A bank statement of at most <see cref="Application.Bank.BankauszugDatei.MaxBytes"/> as multipart/form-data, with the
    /// confirmation of an import before it (the fingerprints of questionable lines taken). Larger files are refused by the
    /// service with a sentence.
    /// </summary>
    public const long BankauszugBodyBytes = Application.Bank.BankauszugDatei.MaxBytes + (512 * 1024);
}
