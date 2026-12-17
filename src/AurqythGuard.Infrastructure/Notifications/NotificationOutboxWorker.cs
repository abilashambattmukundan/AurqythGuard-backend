using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace AurqythGuard.Infrastructure.Notifications;
public sealed class NotificationOutboxWorker(IServiceScopeFactory scopes, ILogger<NotificationOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessBatch(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Notification outbox batch failed."); }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task ProcessBatch(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<INotificationSender>();
        var now = DateTimeOffset.UtcNow;
        var batch = await db.NotificationOutbox
            .Where(x => (x.State == OutboxState.Pending || x.State == OutboxState.Failed) && x.NextAttemptAt <= now)
            .OrderBy(x => x.CreatedAt).Take(25).ToListAsync(ct);
        foreach (var message in batch)
        {
            try
            {
                message.MarkProcessing();
                await db.SaveChangesAsync(ct);
                await sender.SendAsync(message.Channel, message.Template, message.Payload, ct);
                message.MarkDelivered();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                message.MarkFailed(ex.Message.Length > 1900 ? ex.Message[..1900] : ex.Message);
                logger.LogWarning(ex, "Notification delivery failed for outbox {OutboxId}", message.Id);
            }
            await db.SaveChangesAsync(ct);
        }
    }
}
