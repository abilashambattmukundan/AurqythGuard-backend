namespace AurqythGuard.Infrastructure.Storage;

/// <summary>Scans the complete bounded upload before it reaches persistent storage.</summary>
public sealed class ScanningEmployeeDocumentStorage(
    IEmployeeDocumentStorageBackend backend,
    IEmployeeDocumentScanner scanner) : IEmployeeDocumentStorage
{
    public async Task<string> SaveAsync(Stream content, long length, CancellationToken cancellationToken)
    {
        if (length is <= 0 or > 25 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(length));

        await using var buffer = new MemoryStream((int)length);
        await content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length != length)
            throw new InvalidDataException("Uploaded document length mismatch.");

        buffer.Position = 0;
        if (!await scanner.IsCleanAsync(buffer, cancellationToken))
            throw new DocumentMalwareDetectedException();

        buffer.Position = 0;
        return await backend.SaveAsync(buffer, length, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        backend.OpenReadAsync(key, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        backend.DeleteAsync(key, cancellationToken);
}
