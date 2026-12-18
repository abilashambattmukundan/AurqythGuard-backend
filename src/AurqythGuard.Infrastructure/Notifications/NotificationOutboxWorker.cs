using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AurqythGuard.Infrastructure.Notifications;

public sealed class NotificationOutboxWorker(IServiceScopeFactory scopes, IDataProtectionProvider dataProtection, ILogger<NotificationOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessBatch(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Notification outbox batch failed."); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private async Task ProcessBatch(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<INotificationSender>();
        List<NotificationOutbox> batch;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var now = DateTimeOffset.UtcNow;
            var staleBefore = now.AddMinutes(-5);
            batch = await db.NotificationOutbox
                .FromSqlInterpolated($@"SELECT * FROM notification_outbox
                    WHERE ((state IN ('Pending','Failed') AND next_attempt_at <= {now})
                       OR (state = 'Processing' AND updated_at < {staleBefore}))
                    ORDER BY created_at
                    LIMIT 25
                    FOR UPDATE SKIP LOCKED")
                .ToListAsync(ct);
            foreach (var message in batch) message.MarkProcessing();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        foreach (var message in batch)
        {
            try
            {
                var payload = message.Template == "customer-verification-otp"
                    ? dataProtection.CreateProtector("AurqythGuard.CustomerVerificationOtp.v1").Unprotect(message.Payload)
                    : message.Payload;
                await sender.SendAsync(message.Id, message.Channel, message.Template, payload, ct);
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
