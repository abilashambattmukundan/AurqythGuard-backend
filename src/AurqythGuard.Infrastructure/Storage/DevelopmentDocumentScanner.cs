namespace AurqythGuard.Infrastructure.Storage;

/// <summary>
/// Explicit non-production convenience scanner. Production startup refuses to
/// register this implementation; uploads in production require ClamAV.
/// </summary>
public sealed class DevelopmentDocumentScanner : IEmployeeDocumentScanner
{
    public Task<bool> IsCleanAsync(Stream content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(true);
    }
}
