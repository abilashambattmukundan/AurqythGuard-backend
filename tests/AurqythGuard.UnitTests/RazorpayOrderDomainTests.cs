using AurqythGuard.Domain.Organization;

namespace AurqythGuard.UnitTests;

public sealed class RazorpayOrderDomainTests
{
    [Fact]
    public void RazorpayOrder_TransitionsToPaidAndAllowsExactReplay()
    {
        var order = new RazorpayPaymentOrder(Guid.NewGuid(), "order_test_123", 12500, "INR", new string('A', 64));
        var paidAt = DateTimeOffset.UtcNow;
        order.MarkPaid("pay_test_456", paidAt);
        order.MarkPaid("pay_test_456", paidAt.AddSeconds(2));

        Assert.Equal(RazorpayOrderStatus.Paid, order.Status);
        Assert.Equal("pay_test_456", order.RazorpayPaymentId);
        Assert.Equal(paidAt, order.PaidAt);
    }

    [Fact]
    public void RazorpayOrder_RejectsDifferentPaymentForAlreadyPaidOrder()
    {
        var order = new RazorpayPaymentOrder(Guid.NewGuid(), "order_test_123", 12500, "INR", new string('A', 64));
        order.MarkPaid("pay_test_456", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => order.MarkPaid("pay_other", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void WebhookEvent_TracksProcessingAndPayloadDigest()
    {
        var webhook = new RazorpayWebhookEvent("evt_123", "payment.captured", new string('B', 64), DateTimeOffset.UtcNow);
        Assert.Null(webhook.ProcessedAt);
        webhook.MarkProcessed(DateTimeOffset.UtcNow);
        Assert.NotNull(webhook.ProcessedAt);
        Assert.Null(webhook.ProcessingError);
    }
}
