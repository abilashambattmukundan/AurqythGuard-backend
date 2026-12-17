namespace AurqythGuard.Infrastructure.Storage;

public interface IEmployeeDocumentStorage
{
    Task<string> SaveAsync(Stream content, long length, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
