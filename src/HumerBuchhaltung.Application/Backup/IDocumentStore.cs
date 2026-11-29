namespace HumerBuchhaltung.Application.Backup;

/// <summary>A stored file (a Beleg or another document) as the storage knows it.</summary>
public sealed record StoredDocument(string Name, long Length);

/// <summary>
/// Where files are kept: in Azure the blob storage, on a development machine a folder.
/// Files are written once and never changed, so a name always stands for the same content.
/// </summary>
public interface IDocumentStore
{
    IAsyncEnumerable<StoredDocument> ListAsync(CancellationToken cancellationToken);

    /// <summary>Returns null when there is no file of that name.</summary>
    Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken);

    Task WriteAsync(string name, Stream content, CancellationToken cancellationToken);
}
