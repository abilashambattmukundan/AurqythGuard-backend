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

            var preferences = message.UserId is null || IsSensitiveTemplate(message.Template)
                ? null
                : await LoadPreferencesAsync(db, message, ct);
            var category = ReadCategory(message.Payload);
            var categorySuppression = GetCategorySuppressionReason(category, preferences);
            var channelSuppression = GetChannelSuppressionReason(message.Channel, preferences);
            if (categorySuppression is not null || (channelSuppression is not null && preferences?.InAppEnabled != true))
            {
                var reason = categorySuppression ?? channelSuppression!;
                message.MarkSuppressed(reason);
                receipt.MarkSuppressed(reason);
                await db.SaveChangesAsync(ct);
                continue;
            }
            if (channelSuppression is not null)
            {
                // The selected external channel is disabled, but the user's in-app
                // preference is still enabled. Preserve the inbox notification.
                message.MarkSuppressed(channelSuppression);
                receipt.MarkSuppressed(channelSuppression);
                if (message.UserId is not null && TryCreateInboxItem(message, out var suppressedInboxItem))
                {
                    var exists = await db.NotificationInbox.AnyAsync(x => x.OutboxId == message.Id, ct);
                    if (!exists) db.NotificationInbox.Add(suppressedInboxItem!);
                }
                await db.SaveChangesAsync(ct);
                continue;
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
                if (message.UserId is not null && preferences?.InAppEnabled != false && TryCreateInboxItem(message, out var inboxItem))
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

    private async Task<NotificationPreferenceSnapshot?> LoadPreferencesAsync(
        NotificationWorkerDbContext db, NotificationOutbox message, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('app.tenant_id', {message.TenantId.ToString()}, true)", ct);
        var json = await db.Users.AsNoTracking()
            .Where(x => x.Id == message.UserId && x.TenantId == message.TenantId)
            .Select(x => x.NotificationPreferencesJson)
            .SingleOrDefaultAsync(ct);
        await transaction.CommitAsync(ct);
        if (string.IsNullOrWhiteSpace(json) || json == "{}") return new NotificationPreferenceSnapshot();
        try
        {
            return JsonSerializer.Deserialize<NotificationPreferenceSnapshot>(
                json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new NotificationPreferenceSnapshot();
        }
        catch (JsonException)
        {
            logger.LogWarning("Invalid notification preferences JSON for tenant {TenantId} user {UserId}; defaults are used.",
                message.TenantId, message.UserId);
            return new NotificationPreferenceSnapshot();
        }
    }

    private static bool IsSensitiveTemplate(string template)
    {
        var normalized = template.Trim().ToLowerInvariant();
        return new[] { "otp", "password", "reset", "invitation", "token", "verification" }
            .Any(value => normalized.Contains(value, StringComparison.Ordinal));
    }

    private static string ReadCategory(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("category", out var category)
                && category.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(category.GetString()))
                return category.GetString()!;
        }
        catch (JsonException) { }
        return "General";
    }

    private static string? GetCategorySuppressionReason(string category, NotificationPreferenceSnapshot? preferences)
    {
        if (preferences?.Categories is null) return null;
        var setting = preferences.Categories.FirstOrDefault(x =>
            string.Equals(x.Key, category, StringComparison.OrdinalIgnoreCase));
        return !string.IsNullOrEmpty(setting.Key) && !setting.Value
            ? "Suppressed by the user's notification category preference."
            : null;
    }

    private static string? GetChannelSuppressionReason(string channel, NotificationPreferenceSnapshot? preferences)
    {
        if (preferences is null) return null;
        var normalized = channel.Trim().ToLowerInvariant();
        if (normalized == "email" && !preferences.EmailEnabled)
            return "Suppressed by the user's email notification preference.";
        if (normalized == "push" && !preferences.PushEnabled)
            return "Suppressed by the user's push notification preference.";
        if ((normalized == "inapp" || normalized == "in-app") && !preferences.InAppEnabled)
            return "Suppressed by the user's in-app notification preference.";
        return null;
    }

    private sealed record NotificationPreferenceSnapshot(
        bool EmailEnabled = true,
        bool PushEnabled = true,
        bool InAppEnabled = true,
        Dictionary<string, bool>? Categories = null);

    private static bool TryCreateInboxItem(NotificationOutbox message, out NotificationInboxItem? item)
    {
        item = null;
        var template = message.Template.Trim().ToLowerInvariant();
        if (IsSensitiveTemplate(template))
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
