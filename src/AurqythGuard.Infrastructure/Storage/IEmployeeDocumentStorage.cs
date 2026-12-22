namespace AurqythGuard.Infrastructure.Storage;

public interface IEmployeeDocumentStorage
{
    Task<string> SaveAsync(Stream content, long length, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Unscanned storage provider. Public callers should use the scanning decorator.</summary>
public interface IEmployeeDocumentStorageBackend : IEmployeeDocumentStorage
{
}

public interface IEmployeeDocumentScanner
{
    Task<bool> IsCleanAsync(Stream content, CancellationToken cancellationToken);
}

public sealed class DocumentMalwareDetectedException()
    : InvalidDataException("The uploaded document was rejected by malware scanning.")
{
}

public sealed class DocumentScannerUnavailableException(string message, Exception? inner = null)
    : Exception(message, inner)
{
}
