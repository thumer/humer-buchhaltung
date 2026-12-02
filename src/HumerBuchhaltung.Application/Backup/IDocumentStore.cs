namespace HumerBuchhaltung.Application.Backup;

/// <summary>A stored file (a Beleg or another document) as the storage knows it.</summary>
public sealed record StoredDocument(string Name, long Length);

/// <summary>
/// Where files are kept: in Azure the blob storage, on a development machine a folder.
/// Files are written once and never changed, so a name always stands for the same content. The one
/// way out is <see cref="DeleteAsync"/>, for the file of a Beleg that is deleted for good because it
/// never documented the books (see <c>IBelegService.DeleteAsync</c>), and for the files of a Unterlage
/// deleted for good with all its versions (see <c>ISteuerwissenService.LoeschenAsync</c>).
/// </summary>
public interface IDocumentStore
{
    IAsyncEnumerable<StoredDocument> ListAsync(CancellationToken cancellationToken);

    /// <summary>Returns null when there is no file of that name.</summary>
    Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken);

    Task WriteAsync(string name, Stream content, CancellationToken cancellationToken);

    /// <summary>Removes the file; a file that is not there is no error. In Azure the storage keeps it a while for recovery (soft delete).</summary>
    Task DeleteAsync(string name, CancellationToken cancellationToken);
}
