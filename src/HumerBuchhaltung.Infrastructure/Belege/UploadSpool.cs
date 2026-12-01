using System.Security.Cryptography;
using HumerBuchhaltung.Application.Uploads;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>
/// An uploaded file read once from the request into a temporary file, hashed with SHA-256 and
/// counted on the way. Only after that is it decided whether the file is kept: until then nothing
/// lies in the document store. The temporary file disappears with the spool, also after an error.
/// </summary>
internal sealed class UploadSpool : IAsyncDisposable
{
    private const int BufferSize = 81920;

    private readonly FileStream _file;

    private UploadSpool(FileStream file, long length, bool tooLarge, byte[] header, string sha256)
    {
        _file = file;
        Length = length;
        IsTooLarge = tooLarge;
        Header = header;
        Sha256 = sha256;
    }

    /// <summary>Bytes read; when <see cref="IsTooLarge"/>, only up to just above the limit.</summary>
    public long Length { get; }

    /// <summary>The content went on beyond the limit; reading stopped there.</summary>
    public bool IsTooLarge { get; }

    /// <summary>The first bytes, as many as <see cref="UploadCheck.Inspect"/> needs.</summary>
    public byte[] Header { get; }

    /// <summary>SHA-256 of the content, 64 lowercase hexadecimal digits.</summary>
    public string Sha256 { get; }

    /// <summary>Reads <paramref name="content"/> to its end, or until it is longer than <paramref name="maxBytes"/>.</summary>
    public static async Task<UploadSpool> ReadAsync(Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var file = new FileStream(
            Path.Combine(Path.GetTempPath(), $"hb-upload-{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var header = new byte[UploadCheck.HeaderLength];
            var headerLength = 0;
            long length = 0;
            var buffer = new byte[BufferSize];
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (headerLength < header.Length)
                {
                    var take = Math.Min(read, header.Length - headerLength);
                    buffer.AsSpan(0, take).CopyTo(header.AsSpan(headerLength));
                    headerLength += take;
                }

                length += read;
                if (length > maxBytes)
                {
                    return new UploadSpool(file, length, tooLarge: true, header[..headerLength], string.Empty);
                }

                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            await file.FlushAsync(cancellationToken);
            return new UploadSpool(file, length, tooLarge: false, header[..headerLength], Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }

    /// <summary>The content from its start, to be copied into the document store.</summary>
    public Stream OpenContent()
    {
        _file.Position = 0;
        return _file;
    }

    public ValueTask DisposeAsync() => _file.DisposeAsync();
}
