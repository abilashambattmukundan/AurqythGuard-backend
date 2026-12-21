using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Notifications;

public sealed class NotificationInboxItem : Entity
{
    private NotificationInboxItem() { }
    public NotificationInboxItem(Guid tenantId, Guid userId, Guid? outboxId, string category, string title, string body)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty || outboxId == Guid.Empty) throw new ArgumentException("Tenant and user are required; an optional outbox identifier must not be empty.");
        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 64) throw new ArgumentException("A notification category up to 64 characters is required.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 160) throw new ArgumentException("A notification title up to 160 characters is required.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 1000) throw new ArgumentException("A notification body up to 1000 characters is required.");
        TenantId = tenantId; UserId = userId; OutboxId = outboxId; Category = category.Trim();
        Title = title.Trim(); Body = body.Trim();
    }
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? OutboxId { get; private set; }
    public string Category { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Body { get; private set; } = "";
    public DateTimeOffset? ReadAt { get; private set; }
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public bool IsRead => ReadAt is not null;
    public void MarkRead(DateTimeOffset now) { if (ArchivedAt is not null) throw new InvalidOperationException("Archived notifications cannot be changed."); ReadAt ??= now; Touch(); }
    public void Acknowledge(DateTimeOffset now) { if (ArchivedAt is not null) throw new InvalidOperationException("Archived notifications cannot be acknowledged."); AcknowledgedAt ??= now; ReadAt ??= now; Touch(); }
    public void Archive(DateTimeOffset now) { ArchivedAt ??= now; Touch(); }
}

public sealed class NotificationDeliveryReceipt : Entity
{
    private NotificationDeliveryReceipt() { }
    public NotificationDeliveryReceipt(Guid tenantId, Guid outboxId, Guid? userId, string channel)
    {
        if (tenantId == Guid.Empty || outboxId == Guid.Empty) throw new ArgumentException("Tenant and outbox identifiers are required.");
        if (string.IsNullOrWhiteSpace(channel) || channel.Trim().Length > 40) throw new ArgumentException("A valid delivery channel is required.");
        TenantId = tenantId; OutboxId = outboxId; UserId = userId; Channel = channel.Trim(); Status = "Pending";
    }
    public Guid TenantId { get; private set; }
    public Guid OutboxId { get; private set; }
    public Guid? UserId { get; private set; }
    public string Channel { get; private set; } = "";
    public string Status { get; private set; } = "Pending";
    public int AttemptCount { get; private set; }
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }
    public string? LastError { get; private set; }
    public void BeginAttempt(DateTimeOffset now) { Status = "Processing"; AttemptCount++; LastAttemptAt = now; LastError = null; Touch(); }
    public void MarkAccepted(DateTimeOffset now) { Status = "Accepted"; LastAttemptAt = now; LastError = null; Touch(); }
    public void MarkDelivered(DateTimeOffset now) { if (Status == "Delivered") return; Status = "Delivered"; DeliveredAt = now; LastError = null; Touch(); }
    public void MarkSuppressed(string reason) { if (Status == "Delivered") return; Status = "Suppressed"; LastError = string.IsNullOrWhiteSpace(reason) ? "Suppressed by user preference." : reason[..Math.Min(reason.Length, 1900)]; Touch(); }
    public void MarkFailed(string error) { if (Status == "Delivered" || Status == "Suppressed") return; Status = "Failed"; LastError = string.IsNullOrWhiteSpace(error) ? "Delivery failed." : error[..Math.Min(error.Length, 1900)]; Touch(); }
}
