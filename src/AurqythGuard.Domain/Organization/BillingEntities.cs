using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Organization;

public enum BillingInvoiceStatus { Draft, Issued, PartiallyPaid, Paid, Overdue, Void }
public enum BillingPaymentStatus { Pending, Captured, Failed, Refunded }

public sealed class BillingInvoice : Entity
{
    private BillingInvoice() { }

    public BillingInvoice(Guid tenantId, Guid subscriptionId, string invoiceNumber, string currency,
        string description, decimal subtotal, decimal taxAmount, string idempotencyKeyHash, DateTimeOffset issuedAt, DateTimeOffset dueAt)
    {
        if (tenantId == Guid.Empty || subscriptionId == Guid.Empty) throw new ArgumentException("Tenant and subscription are required.");
        if (string.IsNullOrWhiteSpace(invoiceNumber) || invoiceNumber.Trim().Length > 48) throw new ArgumentException("Invoice number is required.");
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) throw new ArgumentException("Currency must be a three-letter code.");
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 500) throw new ArgumentException("Invoice description is required.");
        if (subtotal < 0 || taxAmount < 0) throw new ArgumentOutOfRangeException(nameof(subtotal));
        if (string.IsNullOrWhiteSpace(idempotencyKeyHash) || idempotencyKeyHash.Length != 64) throw new ArgumentException("A SHA-256 idempotency key hash is required.");
        if (dueAt <= issuedAt) throw new ArgumentException("Invoice due date must be after issue date.");
        TenantId = tenantId; SubscriptionId = subscriptionId; InvoiceNumber = invoiceNumber.Trim();
        Currency = currency.Trim().ToUpperInvariant(); Description = description.Trim();
        Subtotal = decimal.Round(subtotal, 2, MidpointRounding.AwayFromZero);
        TaxAmount = decimal.Round(taxAmount, 2, MidpointRounding.AwayFromZero);
        Total = Subtotal + TaxAmount; IdempotencyKeyHash = idempotencyKeyHash; IssuedAt = issuedAt; DueAt = dueAt;
        Status = BillingInvoiceStatus.Issued;
    }

    public Guid TenantId { get; private set; }
    public Guid SubscriptionId { get; private set; }
    public string InvoiceNumber { get; private set; } = "";
    public string Currency { get; private set; } = "INR";
    public string Description { get; private set; } = "";
    public decimal Subtotal { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal Total { get; private set; }
    public string IdempotencyKeyHash { get; private set; } = "";
    public decimal PaidAmount { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset DueAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? VoidedAt { get; private set; }
    public BillingInvoiceStatus Status { get; private set; }

    public decimal OutstandingAmount => Total - PaidAmount;

    public void RecordCapturedPayment(decimal amount, DateTimeOffset capturedAt)
    {
        if (Status is BillingInvoiceStatus.Void or BillingInvoiceStatus.Paid)
            throw new InvalidOperationException("A void or fully paid invoice cannot accept another payment.");
        if (amount <= 0 || amount > OutstandingAmount)
            throw new ArgumentOutOfRangeException(nameof(amount), "Payment must be positive and cannot exceed the outstanding invoice balance.");
        PaidAmount = decimal.Round(PaidAmount + amount, 2, MidpointRounding.AwayFromZero);
        if (PaidAmount == Total) { Status = BillingInvoiceStatus.Paid; PaidAt = capturedAt; }
        else Status = BillingInvoiceStatus.PartiallyPaid;
        Touch();
    }

    public void MarkOverdue(DateTimeOffset now)
    {
        if ((Status is BillingInvoiceStatus.Issued or BillingInvoiceStatus.PartiallyPaid) && DueAt < now)
        { Status = BillingInvoiceStatus.Overdue; Touch(); }
    }

    public void Void(DateTimeOffset now)
    {
        if (PaidAmount != 0) throw new InvalidOperationException("An invoice with captured payments cannot be voided; issue a credit note/refund workflow.");
        if (Status == BillingInvoiceStatus.Paid) throw new InvalidOperationException("A paid invoice cannot be voided.");
        if (Status == BillingInvoiceStatus.Void) return;
        Status = BillingInvoiceStatus.Void; VoidedAt = now; Touch();
    }
}

public sealed class BillingPayment : Entity
{
    private BillingPayment() { }

    public BillingPayment(Guid invoiceId, string provider, string providerPaymentReference,
        decimal amount, string currency, DateTimeOffset createdAt, string? providerOrderReference = null)
    {
        if (invoiceId == Guid.Empty) throw new ArgumentException("Invoice is required.");
        if (string.IsNullOrWhiteSpace(provider) || provider.Trim().Length > 40) throw new ArgumentException("Payment provider is required.");
        if (string.IsNullOrWhiteSpace(providerPaymentReference) || providerPaymentReference.Trim().Length > 200)
            throw new ArgumentException("Provider payment reference is required.");
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) throw new ArgumentException("Currency must be a three-letter code.");
        InvoiceId = invoiceId; Provider = provider.Trim().ToLowerInvariant();
        ProviderPaymentReference = providerPaymentReference.Trim();
        Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        Currency = currency.Trim().ToUpperInvariant(); CreatedAtProvider = createdAt;
        ProviderOrderReference = string.IsNullOrWhiteSpace(providerOrderReference) ? null : providerOrderReference.Trim();
        Status = BillingPaymentStatus.Pending;
    }

    public Guid InvoiceId { get; private set; }
    public string Provider { get; private set; } = "";
    public string ProviderPaymentReference { get; private set; } = "";
    public string? ProviderOrderReference { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "INR";
    public BillingPaymentStatus Status { get; private set; }
    public DateTimeOffset CreatedAtProvider { get; private set; }
    public DateTimeOffset? CapturedAt { get; private set; }
    public DateTimeOffset? FailedAt { get; private set; }
    public string? FailureCode { get; private set; }

    public void Capture(DateTimeOffset capturedAt)
    {
        if (Status == BillingPaymentStatus.Captured) return;
        if (Status != BillingPaymentStatus.Pending) throw new InvalidOperationException("Only pending payments can be captured.");
        Status = BillingPaymentStatus.Captured; CapturedAt = capturedAt; Touch();
    }

    public void Fail(string? failureCode, DateTimeOffset failedAt)
    {
        if (Status != BillingPaymentStatus.Pending) throw new InvalidOperationException("Only pending payments can fail.");
        Status = BillingPaymentStatus.Failed; FailureCode = string.IsNullOrWhiteSpace(failureCode) ? null : failureCode.Trim()[..Math.Min(failureCode.Trim().Length, 100)];
        FailedAt = failedAt; Touch();
    }

    public void Refund()
    {
        if (Status != BillingPaymentStatus.Captured) throw new InvalidOperationException("Only captured payments can be refunded.");
        Status = BillingPaymentStatus.Refunded; Touch();
    }
}
