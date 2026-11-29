using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Belege;

/// <summary>
/// The first file of a multipart/form-data request, read straight from the request body: nothing
/// is collected in memory or on disk by the framework. The stream is valid until the next section
/// is read, so the caller consumes it before doing anything else with the request.
/// </summary>
internal sealed record MultipartFile(Stream Content, string? FileName)
{
    /// <summary>The longest boundary RFC 2046 allows.</summary>
    private const int MaxBoundaryLength = 70;

    /// <summary>Null when the request is no multipart form or carries no file.</summary>
    public static async Task<MultipartFile?> ReadFirstAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return null;
        }

        var reader = new MultipartReader(boundary, request.Body);
        while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
        {
            if (section.AsFileSection() is { } file)
            {
                return new MultipartFile(file.FileStream!, file.FileName);
            }
        }

        return null;
    }
}
