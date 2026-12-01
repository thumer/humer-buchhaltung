using System.Runtime.CompilerServices;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using HumerBuchhaltung.Application.Backup;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Backup;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Endpoint of the storage account, for example <c>https://name.blob.core.windows.net/</c>. Set in Azure.</summary>
    public string? BlobEndpoint { get; set; }

    /// <summary>Folder for files when no storage account is configured: development, demo and tests.</summary>
    public string? LocalPath { get; set; }

    public const string DocumentContainer = "belege";
}

/// <summary>Keeps files in a folder. For development, the demo mode and tests.</summary>
internal sealed class FileSystemDocumentStore : IDocumentStore
{
    private readonly string _root;
    private readonly string _incoming;

    public FileSystemDocumentStore(IOptions<StorageOptions> options)
    {
        _root = Path.GetFullPath(options.Value.LocalPath ?? Path.Combine(AppContext.BaseDirectory, "App_Data", StorageOptions.DocumentContainer));

        // Files are written here first. It is a folder of its own, so that a file being written is
        // never listed or handed out under a temporary name; on the same drive, so that moving it is one step.
        _incoming = Path.Combine(_root, ".incoming");
        Directory.CreateDirectory(_incoming);
    }

    public async IAsyncEnumerable<StoredDocument> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var file in new DirectoryInfo(_root).EnumerateFiles().OrderBy(file => file.Name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DocumentNames.IsValid(file.Name))
            {
                yield return new StoredDocument(file.Name, file.Length);
            }
        }

        await Task.CompletedTask;
    }

    public Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken)
    {
        var path = PathOf(name);
        Stream? stream = path is not null && File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken cancellationToken)
    {
        var path = PathOf(name) ?? throw new ArgumentException("Not a valid name for a stored file.", nameof(name));

        // Written elsewhere first, so that a file never appears half finished.
        var temporary = Path.Combine(_incoming, $"{Guid.NewGuid():N}.part");
        await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await content.CopyToAsync(target, cancellationToken);
        }

        File.Move(temporary, path, overwrite: false);
    }

    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        var path = PathOf(name) ?? throw new ArgumentException("Not a valid name for a stored file.", nameof(name));
        File.Delete(path);
        return Task.CompletedTask;
    }

    private string? PathOf(string name) => DocumentNames.IsValid(name) ? Path.Combine(_root, name) : null;
}

/// <summary>Keeps files in the blob storage of the application; signs in with the managed identity.</summary>
internal sealed class BlobDocumentStore(IOptions<StorageOptions> options) : IDocumentStore
{
    private readonly BlobContainerClient _container = new BlobServiceClient(
            new Uri(options.Value.BlobEndpoint!),
            new DefaultAzureCredential())
        .GetBlobContainerClient(StorageOptions.DocumentContainer);

    public async IAsyncEnumerable<StoredDocument> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var blob in _container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (DocumentNames.IsValid(blob.Name))
            {
                yield return new StoredDocument(blob.Name, blob.Properties.ContentLength ?? 0);
            }
        }
    }

    public async Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken)
    {
        if (!DocumentNames.IsValid(name))
        {
            return null;
        }

        try
        {
            return await _container.GetBlobClient(name).OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task WriteAsync(string name, Stream content, CancellationToken cancellationToken)
    {
        if (!DocumentNames.IsValid(name))
        {
            throw new ArgumentException("Not a valid name for a stored file.", nameof(name));
        }

        // "overwrite: false": a stored file is never replaced.
        await _container.GetBlobClient(name).UploadAsync(content, overwrite: false, cancellationToken);
    }

    /// <remarks>The account keeps deleted blobs and versions for its restore period (soft delete, see <c>infra/modules/storage.bicep</c>).</remarks>
    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        if (!DocumentNames.IsValid(name))
        {
            throw new ArgumentException("Not a valid name for a stored file.", nameof(name));
        }

        await _container.GetBlobClient(name).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
    }
}
