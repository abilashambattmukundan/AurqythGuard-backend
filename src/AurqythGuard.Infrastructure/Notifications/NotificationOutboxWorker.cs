using System.Text.Json;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AurqythGuard.Infrastructure.Notifications;

public sealed class NotificationOutboxWorker(IServiceScopeFactory scopes, INotificationPayloadProtector payloadProtector, ILogger<NotificationOutboxWorker> logger) : BackgroundService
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
        var db = scope.ServiceProvider.GetRequiredService<NotificationWorkerDbContext>();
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
            var receipt = await db.NotificationDeliveryReceipts.FirstOrDefaultAsync(x => x.OutboxId == message.Id, ct);
            if (receipt?.Status == "Delivered")
            {
                message.MarkDelivered();
                await db.SaveChangesAsync(ct);
                continue;
            }
            if (receipt is null)
            {
                receipt = new NotificationDeliveryReceipt(message.TenantId, message.Id, message.UserId, message.Channel);
                db.NotificationDeliveryReceipts.Add(receipt);
            }
            receipt.BeginAttempt(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);

            try
            {
                var payload = message.Template == "customer-verification-otp"
                    ? payloadProtector.Unprotect(message.Payload)
                    : message.Payload;
                await sender.SendAsync(message.Id, message.Channel, message.Template, payload, ct);
                var deliveredAt = DateTimeOffset.UtcNow;
                message.MarkDelivered();
                receipt.MarkAccepted(deliveredAt);
                if (message.UserId is not null && TryCreateInboxItem(message, out var inboxItem))
                {
                    var exists = await db.NotificationInbox.AnyAsync(x => x.OutboxId == message.Id, ct);
                    if (!exists) db.NotificationInbox.Add(inboxItem!);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var safeError = ex.Message.Length > 1900 ? ex.Message[..1900] : ex.Message;
                message.MarkFailed(safeError);
                receipt.MarkFailed(safeError);
                logger.LogWarning(ex, "Notification delivery failed for outbox {OutboxId}", message.Id);
            }
            await db.SaveChangesAsync(ct);
        }
    }

    private static bool TryCreateInboxItem(NotificationOutbox message, out NotificationInboxItem? item)
    {
        item = null;
        var template = message.Template.Trim().ToLowerInvariant();
        if (new[] { "otp", "password", "reset", "invitation", "token", "verification" }.Any(x => template.Contains(x, StringComparison.Ordinal)))
            return false;

        var title = template.Replace('-', ' ').Replace('_', ' ');
        var body = "A notification was delivered to your account.";
        var category = "General";
        try
        {
            using var document = JsonDocument.Parse(message.Payload);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (document.RootElement.TryGetProperty("title", out var titleValue) && titleValue.ValueKind == JsonValueKind.String)
                    title = titleValue.GetString() ?? title;
                if (document.RootElement.TryGetProperty("message", out var bodyValue) && bodyValue.ValueKind == JsonValueKind.String)
                    body = bodyValue.GetString() ?? body;
                if (document.RootElement.TryGetProperty("category", out var categoryValue) && categoryValue.ValueKind == JsonValueKind.String)
                    category = categoryValue.GetString() ?? category;
            }
        }
        catch (JsonException) { }
        if (string.IsNullOrWhiteSpace(title) || title.Length > 160 || string.IsNullOrWhiteSpace(body) || body.Length > 1000 || string.IsNullOrWhiteSpace(category) || category.Length > 64)
            return false;
        item = new NotificationInboxItem(message.TenantId, message.UserId!.Value, message.Id, category, title, body);
        return true;
    }
}
