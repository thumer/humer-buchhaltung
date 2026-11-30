using HumerBuchhaltung.Application.Belege;

namespace HumerBuchhaltung.Api.Operations;

internal static class RequestLimits
{
    /// <summary>Enough for every JSON request the application knows.</summary>
    public const long DefaultBodyBytes = 1 * 1024 * 1024;

    /// <summary>A seed file with several Mandanten and all their master data.</summary>
    public const long ImportBodyBytes = 5 * 1024 * 1024;

    /// <summary>A transfer file of the takeover (at most 5 MB) with the assignments made for it.</summary>
    public const long UebernahmeBodyBytes = (5 * 1024 * 1024) + (256 * 1024);

    /// <summary>
    /// One Beleg of at most <see cref="BelegFiles.MaxBytes"/> as multipart/form-data. The frame
    /// around the file (boundaries, the name, the content type) takes a few hundred bytes; 64 KB
    /// leaves room for long file names. Larger files are refused by the service with the same 413.
    /// </summary>
    public const long BelegUploadBodyBytes = BelegFiles.MaxBytes + (64 * 1024);
}
