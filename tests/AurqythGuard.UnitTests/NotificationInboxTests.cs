using AurqythGuard.Domain.Notifications;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class NotificationInboxTests
{
    [Fact]
    public void Inbox_item_can_be_created_without_an_outbound_delivery()
    {
        var item = new NotificationInboxItem(Guid.NewGuid(), Guid.NewGuid(), null, "Support", "Ticket update", "A ticket was assigned to you.");
        Assert.Null(item.OutboxId);
    }

    [Fact]
    public void Inbox_item_records_read_state_idempotently()
    {
        var item = CreateInboxItem();
        var firstRead = DateTimeOffset.UtcNow;
        item.MarkRead(firstRead);
        item.MarkRead(firstRead.AddMinutes(1));
        Assert.Equal(firstRead, item.ReadAt);
        Assert.True(item.IsRead);
    }

    [Fact]
    public void Acknowledgement_is_idempotent_and_marks_notification_read()
    {
        var item = CreateInboxItem();
        var acknowledgedAt = DateTimeOffset.UtcNow;
        item.Acknowledge(acknowledgedAt);
        item.Acknowledge(acknowledgedAt.AddMinutes(1));
        Assert.Equal(acknowledgedAt, item.AcknowledgedAt);
        Assert.Equal(acknowledgedAt, item.ReadAt);
        Assert.True(item.IsRead);
    }

    [Fact]
    public void Archived_inbox_item_cannot_be_acknowledged()
    {
        var item = CreateInboxItem();
        item.Archive(DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => item.Acknowledge(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Archived_inbox_item_cannot_be_marked_read()
    {
        var item = CreateInboxItem();
        item.Archive(DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => item.MarkRead(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Suppressed_outbox_and_receipt_are_terminal_and_do_not_retry()
    {
        var outbox = new NotificationOutbox(Guid.NewGuid(), Guid.NewGuid(), "email", "payroll-update", "{}");
        outbox.MarkProcessing();
        outbox.MarkSuppressed("Suppressed by user preference.");
        Assert.Equal(OutboxState.Suppressed, outbox.State);
        Assert.Equal("Suppressed by user preference.", outbox.LastError);

        var receipt = new NotificationDeliveryReceipt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "email");
        receipt.MarkSuppressed("Suppressed by user preference.");
        Assert.Equal("Suppressed", receipt.Status);
        receipt.MarkFailed("A late failure callback");
        Assert.Equal("Suppressed", receipt.Status);
    }

    [Fact]
    public void Delivery_receipt_tracks_attempts_and_success()
    {
        var receipt = new NotificationDeliveryReceipt(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "email");
        receipt.BeginAttempt(DateTimeOffset.UtcNow);
        receipt.MarkFailed("Temporary provider error");
        Assert.Equal("Failed", receipt.Status);
        Assert.Equal(1, receipt.AttemptCount);
        Assert.Equal("Temporary provider error", receipt.LastError);
        receipt.BeginAttempt(DateTimeOffset.UtcNow.AddMinutes(1));
        receipt.MarkAccepted(DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal("Accepted", receipt.Status);
        receipt.MarkDelivered(DateTimeOffset.UtcNow.AddMinutes(2));
        Assert.Equal("Delivered", receipt.Status);
        Assert.Equal(2, receipt.AttemptCount);
        Assert.NotNull(receipt.DeliveredAt);
        Assert.Null(receipt.LastError);
    }

    [Fact]
    public void Delivered_receipt_cannot_regress_to_failed()
    {
        var receipt = new NotificationDeliveryReceipt(Guid.NewGuid(), Guid.NewGuid(), null, "sms");
        receipt.BeginAttempt(DateTimeOffset.UtcNow);
        receipt.MarkAccepted(DateTimeOffset.UtcNow);
        receipt.MarkDelivered(DateTimeOffset.UtcNow);
        receipt.MarkFailed("Late failure callback");
        Assert.Equal("Delivered", receipt.Status);
        Assert.Null(receipt.LastError);
    }

    [Fact]
    public void Delivery_receipt_validates_required_identifiers_and_channel()
    {
        Assert.Throws<ArgumentException>(() => new NotificationDeliveryReceipt(Guid.Empty, Guid.NewGuid(), null, "email"));
        Assert.Throws<ArgumentException>(() => new NotificationDeliveryReceipt(Guid.NewGuid(), Guid.NewGuid(), null, ""));
    }

    private static NotificationInboxItem CreateInboxItem() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "General", "Account update", "Your account was updated.");
}
