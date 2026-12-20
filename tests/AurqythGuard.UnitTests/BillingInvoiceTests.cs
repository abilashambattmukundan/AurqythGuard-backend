using AurqythGuard.Domain.Organization;

namespace AurqythGuard.UnitTests;

public sealed class BillingInvoiceTests
{
    private static BillingInvoice CreateInvoice(DateTimeOffset? issuedAt = null)
    {
        var issued = issuedAt ?? DateTimeOffset.UtcNow;
        return new BillingInvoice(Guid.NewGuid(), Guid.NewGuid(), "AG-202612-TEST00001", "INR",
            "Growth monthly subscription", 1000m, 180m, new string('A', 64), issued, issued.AddDays(14));
    }

    [Fact]
    public void Invoice_SnapshotsTotalsAndStartsIssued()
    {
        var invoice = CreateInvoice();
        Assert.Equal(1180m, invoice.Total);
        Assert.Equal(0m, invoice.PaidAmount);
        Assert.Equal(1180m, invoice.OutstandingAmount);
        Assert.Equal(BillingInvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public void Invoice_RejectsInvalidAmountsAndDates()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentOutOfRangeException>(() => new BillingInvoice(Guid.NewGuid(), Guid.NewGuid(),
            "AG-1", "INR", "Plan", -1, 0, new string('A', 64), now, now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => new BillingInvoice(Guid.NewGuid(), Guid.NewGuid(),
            "AG-1", "INR", "Plan", 10, 0, "short", now, now.AddDays(1)));
        Assert.Throws<ArgumentException>(() => new BillingInvoice(Guid.NewGuid(), Guid.NewGuid(),
            "AG-1", "INR", "Plan", 10, 0, new string('A', 64), now, now));
    }

    [Fact]
    public void CapturedPayments_MoveInvoiceThroughPartialToPaid()
    {
        var invoice = CreateInvoice();
        invoice.RecordCapturedPayment(400m, DateTimeOffset.UtcNow);
        Assert.Equal(BillingInvoiceStatus.PartiallyPaid, invoice.Status);
        Assert.Equal(780m, invoice.OutstandingAmount);
        invoice.RecordCapturedPayment(780m, DateTimeOffset.UtcNow);
        Assert.Equal(BillingInvoiceStatus.Paid, invoice.Status);
        Assert.Equal(0m, invoice.OutstandingAmount);
        Assert.NotNull(invoice.PaidAt);
    }

    [Fact]
    public void Invoice_RejectsOverpaymentAndPaymentAfterVoid()
    {
        var invoice = CreateInvoice();
        Assert.Throws<ArgumentOutOfRangeException>(() => invoice.RecordCapturedPayment(1180.01m, DateTimeOffset.UtcNow));
        invoice.Void(DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => invoice.RecordCapturedPayment(1m, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Invoice_WithPaymentCannotBeVoided()
    {
        var invoice = CreateInvoice();
        invoice.RecordCapturedPayment(100m, DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => invoice.Void(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Invoice_OverdueTransitionPreservesPartialBalance()
    {
        var invoice = CreateInvoice(DateTimeOffset.UtcNow.AddDays(-30));
        invoice.RecordCapturedPayment(200m, DateTimeOffset.UtcNow);
        invoice.MarkOverdue(DateTimeOffset.UtcNow);
        Assert.Equal(BillingInvoiceStatus.Overdue, invoice.Status);
        Assert.Equal(980m, invoice.OutstandingAmount);
    }

    [Fact]
    public void Payment_OnlyPendingPaymentsCanBeCapturedOrFailed()
    {
        var payment = new BillingPayment(Guid.NewGuid(), "razorpay", "pay_test_123",
            500m, "INR", DateTimeOffset.UtcNow);
        payment.Capture(DateTimeOffset.UtcNow);
        Assert.Equal(BillingPaymentStatus.Captured, payment.Status);
        Assert.Throws<InvalidOperationException>(() => payment.Fail("declined", DateTimeOffset.UtcNow));
        payment.Refund();
        Assert.Equal(BillingPaymentStatus.Refunded, payment.Status);
    }

    [Fact]
    public void Payment_RejectsInvalidReferencesAndAmounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BillingPayment(Guid.NewGuid(),
            "razorpay", "pay_test", 0, "INR", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => new BillingPayment(Guid.NewGuid(),
            "razorpay", "", 1, "INR", DateTimeOffset.UtcNow));
    }
}
