using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace HumerBuchhaltung.Api.Bank;

/// <summary>
/// A statement file sent as multipart/form-data, read straight from the request body, and the small form fields sent before
/// it (the confirmation of an import). The file must come last: its stream is valid until the next section is read, so the
/// caller consumes it before doing anything else with the request.
/// </summary>
internal sealed record BankUpload(Stream Inhalt, string? Dateiname, IReadOnlyDictionary<string, string> Felder)
{
    /// <summary>The longest boundary RFC 2046 allows.</summary>
    private const int MaxBoundaryLength = 70;

    /// <summary>A field (the confirmation with the fingerprints of questionable lines) is small; this is plenty.</summary>
    private const int MaxFeldBytes = 256 * 1024;

    /// <summary>Null when the request is no multipart form, carries no file, or a field before the file is too large.</summary>
    public static async Task<BankUpload?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return null;
        }

        var felder = new Dictionary<string, string>(StringComparer.Ordinal);
        var reader = new MultipartReader(boundary, request.Body);
        while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
        {
            if (section.AsFileSection() is { } file)
            {
                return new BankUpload(file.FileStream!, file.FileName, felder);
            }

            if (section.AsFormDataSection() is { } feld)
            {
                using var puffer = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await feld.Section.Body.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (puffer.Length + read > MaxFeldBytes)
                    {
                        return null;
                    }

                    puffer.Write(buffer, 0, read);
                }

                felder[feld.Name] = Encoding.UTF8.GetString(puffer.ToArray());
            }
        }

        return null;
    }
}
