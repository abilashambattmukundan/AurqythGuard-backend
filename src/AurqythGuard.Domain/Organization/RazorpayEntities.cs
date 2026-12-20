using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Organization;

public enum RazorpayOrderStatus { Created, Paid, Failed }

public sealed class RazorpayPaymentOrder : Entity
{
    private RazorpayPaymentOrder() { }

    public RazorpayPaymentOrder(Guid invoiceId, string razorpayOrderId, long amountMinor,
        string currency, string idempotencyKeyHash)
    {
        if (invoiceId == Guid.Empty) throw new ArgumentException("Invoice is required.");
        if (string.IsNullOrWhiteSpace(razorpayOrderId) || razorpayOrderId.Length > 64) throw new ArgumentException("Razorpay order ID is required.");
        if (amountMinor <= 0) throw new ArgumentOutOfRangeException(nameof(amountMinor));
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) throw new ArgumentException("Currency must be a three-letter code.");
        if (string.IsNullOrWhiteSpace(idempotencyKeyHash) || idempotencyKeyHash.Length != 64) throw new ArgumentException("A SHA-256 idempotency hash is required.");
        InvoiceId = invoiceId; RazorpayOrderId = razorpayOrderId.Trim();
        AmountMinor = amountMinor; Currency = currency.Trim().ToUpperInvariant();
        IdempotencyKeyHash = idempotencyKeyHash; Status = RazorpayOrderStatus.Created;
    }

    public Guid InvoiceId { get; private set; }
    public string RazorpayOrderId { get; private set; } = "";
    public long AmountMinor { get; private set; }
    public string Currency { get; private set; } = "INR";
    public string IdempotencyKeyHash { get; private set; } = "";
    public RazorpayOrderStatus Status { get; private set; }
    public string? RazorpayPaymentId { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }

    public void MarkPaid(string paymentId, DateTimeOffset at)
    {
        if (Status == RazorpayOrderStatus.Paid)
        {
            if (!string.Equals(RazorpayPaymentId, paymentId, StringComparison.Ordinal))
                throw new InvalidOperationException("The Razorpay order was already settled by a different payment.");
            return;
        }
        if (Status == RazorpayOrderStatus.Failed) throw new InvalidOperationException("A failed Razorpay order cannot be marked paid.");
        if (string.IsNullOrWhiteSpace(paymentId) || paymentId.Length > 64) throw new ArgumentException("Razorpay payment ID is invalid.");
        Status = RazorpayOrderStatus.Paid; RazorpayPaymentId = paymentId; PaidAt = at; Touch();
    }

    public void MarkFailed()
    {
        if (Status == RazorpayOrderStatus.Paid) return;
        if (Status != RazorpayOrderStatus.Failed) { Status = RazorpayOrderStatus.Failed; Touch(); }
    }
}

public sealed class RazorpayWebhookEvent : Entity
{
    private RazorpayWebhookEvent() { }

    public RazorpayWebhookEvent(string eventId, string eventType, string payloadSha256, DateTimeOffset receivedAt)
    {
        if (string.IsNullOrWhiteSpace(eventId) || eventId.Length > 128) throw new ArgumentException("Webhook event ID is required.");
        if (string.IsNullOrWhiteSpace(eventType) || eventType.Length > 100) throw new ArgumentException("Webhook event type is required.");
        if (string.IsNullOrWhiteSpace(payloadSha256) || payloadSha256.Length != 64) throw new ArgumentException("Payload digest is invalid.");
        EventId = eventId; EventType = eventType; PayloadSha256 = payloadSha256;
        ReceivedAt = receivedAt;
    }

    public string EventId { get; private set; } = "";
    public string EventType { get; private set; } = "";
    public string PayloadSha256 { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public string? ProcessingError { get; private set; }
    public void MarkProcessed(DateTimeOffset at) { ProcessedAt = at; ProcessingError = null; Touch(); }
    public void MarkFailed(string code) { ProcessingError = code.Length > 100 ? code[..100] : code; Touch(); }
}
