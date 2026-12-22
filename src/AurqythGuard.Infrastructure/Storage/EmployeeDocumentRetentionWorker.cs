using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AurqythGuard.Infrastructure.Storage;

/// <summary>
/// Purges blob content and metadata only after the explicit retention deadline.
/// Blob deletion is idempotent so a database failure safely retries next cycle.
/// </summary>
public sealed class EmployeeDocumentRetentionWorker(
    IServiceScopeFactory scopes,
    ILogger<EmployeeDocumentRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PurgeExpiredBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Employee document retention batch failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Processes one bounded purge batch; exposed for deterministic acceptance tests.</summary>
    public async Task PurgeExpiredBatchAsync(CancellationToken cancellationToken = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationWorkerDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IEmployeeDocumentStorage>();
        var now = DateTimeOffset.UtcNow;
        var expired = await db.EmployeeDocuments
            .IgnoreQueryFilters()
            .Where(x => x.DeletedAt != null && x.RetentionUntil != null && x.RetentionUntil <= now)
            .OrderBy(x => x.RetentionUntil)
            .Take(50)
            .ToListAsync(cancellationToken);

        foreach (var document in expired)
        {
            try
            {
                await storage.DeleteAsync(document.StorageKey, cancellationToken);
                db.EmployeeDocuments.Remove(document);
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                db.ChangeTracker.Clear();
                logger.LogWarning(ex, "Could not purge expired employee document {DocumentId}.", document.Id);
            }
        }
    }
}
