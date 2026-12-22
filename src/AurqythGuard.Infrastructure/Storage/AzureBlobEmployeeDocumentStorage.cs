using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Infrastructure.Storage;

public sealed class AzureBlobEmployeeDocumentStorage : IEmployeeDocumentStorageBackend
{
    private readonly BlobContainerClient _container;

    public AzureBlobEmployeeDocumentStorage(BlobServiceClient serviceClient, IConfiguration configuration)
    {
        var name = configuration["Documents:Azure:Container"];
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Documents:Azure:Container is required.");
        _container = serviceClient.GetBlobContainerClient(name);
    }

    public async Task<string> SaveAsync(Stream content, long length, CancellationToken cancellationToken)
    {
        if (length is <= 0 or > 25 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(length));
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        var key = Guid.NewGuid().ToString("N") + ".bin";
        var blob = _container.GetBlobClient(key);
        await blob.UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/octet-stream", CacheControl = "private, no-store" },
            Metadata = new Dictionary<string, string>
            {
                ["uploadedUtc"] = DateTimeOffset.UtcNow.ToString("O"),
                ["contentLength"] = length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        }, cancellationToken);
        return key;
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var blob = GetBlob(key);
        try
        {
            var response = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken);
            return response.Value.Content;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        await GetBlob(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots,
            cancellationToken: cancellationToken);
    }

    private BlobClient GetBlob(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || Path.GetFileName(key) != key ||
            !key.EndsWith(".bin", StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid document storage key.");
        return _container.GetBlobClient(key);
    }
}
