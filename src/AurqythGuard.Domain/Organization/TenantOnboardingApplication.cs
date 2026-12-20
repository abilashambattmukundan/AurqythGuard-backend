using System.Text.Json.Serialization;
using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Organization;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TenantOnboardingStatus
{
    Pending,
    Approved,
    Rejected
}

/// <summary>
/// A public request to create a tenant. It deliberately contains no password or
/// caller-supplied Entra identifiers; identity binding happens during a separately
/// authenticated platform approval workflow.
/// </summary>
public sealed class TenantOnboardingApplication : Entity
{
    private TenantOnboardingApplication() { }

    public TenantOnboardingApplication(
        string companyName,
        string industry,
        string? website,
        string ownerName,
        string ownerEmail,
        string? ownerPhone,
        Guid planId,
        SubscriptionBillingCycle billingCycle,
        string idempotencyKeyHash)
    {
        CompanyName = Required(companyName, 160, nameof(companyName));
        Industry = Required(industry, 100, nameof(industry));
        Website = Optional(website, 512, nameof(website));
        OwnerName = Required(ownerName, 160, nameof(ownerName));
        OwnerEmail = Required(ownerEmail, 254, nameof(ownerEmail)).ToLowerInvariant();
        OwnerPhone = Optional(ownerPhone, 32, nameof(ownerPhone));
        if (planId == Guid.Empty) throw new ArgumentException("An active subscription plan is required.", nameof(planId));
        if (string.IsNullOrWhiteSpace(idempotencyKeyHash) || idempotencyKeyHash.Length != 64 ||
            idempotencyKeyHash.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 idempotency key hash is required.", nameof(idempotencyKeyHash));

        PlanId = planId;
        BillingCycle = billingCycle;
        IdempotencyKeyHash = idempotencyKeyHash.ToLowerInvariant();
        Status = TenantOnboardingStatus.Pending;
    }

    public string CompanyName { get; private set; } = "";
    public string Industry { get; private set; } = "";
    public string? Website { get; private set; }
    public string OwnerName { get; private set; } = "";
    public string OwnerEmail { get; private set; } = "";
    public string? OwnerPhone { get; private set; }
    public Guid PlanId { get; private set; }
    public SubscriptionBillingCycle BillingCycle { get; private set; }
    public TenantOnboardingStatus Status { get; private set; }
    public string IdempotencyKeyHash { get; private set; } = "";
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewedByEntraTenantId { get; private set; }
    public string? ReviewedByEntraObjectId { get; private set; }
    public string? ReviewReason { get; private set; }
    public Guid? ProvisionedTenantId { get; private set; }

    public string? VerifiedOwnerEntraTenantId { get; private set; }
    public string? VerifiedOwnerEntraObjectId { get; private set; }
    public DateTimeOffset? OwnerVerifiedAt { get; private set; }

    public void VerifyOwner(string entraTenantId, string entraObjectId)
    {
        if (Status != TenantOnboardingStatus.Pending) throw new InvalidOperationException("Only pending applications can be verified.");
        if (!Guid.TryParse(entraTenantId, out _) || !Guid.TryParse(entraObjectId, out _))
            throw new ArgumentException("A verified Entra identity is required.");
        var tenantId = Guid.Parse(entraTenantId).ToString("D");
        var objectId = Guid.Parse(entraObjectId).ToString("D");
        if (VerifiedOwnerEntraObjectId is not null &&
            (!string.Equals(VerifiedOwnerEntraTenantId, tenantId, StringComparison.OrdinalIgnoreCase) ||
             !string.Equals(VerifiedOwnerEntraObjectId, objectId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("This application is already bound to a different owner identity.");
        VerifiedOwnerEntraTenantId = tenantId;
        VerifiedOwnerEntraObjectId = objectId;
        OwnerVerifiedAt = DateTimeOffset.UtcNow;
        Touch();
    }


    public void Approve(Guid tenantId, string reviewerTenantId, string reviewerObjectId)
    {
        if (Status != TenantOnboardingStatus.Pending) throw new InvalidOperationException("Only pending applications can be approved.");
        if (tenantId == Guid.Empty || !Guid.TryParse(reviewerTenantId, out _) || !Guid.TryParse(reviewerObjectId, out _))
            throw new ArgumentException("A provisioned tenant and verified reviewer identity are required.");
        Status = TenantOnboardingStatus.Approved;
        ProvisionedTenantId = tenantId;
        ReviewedAt = DateTimeOffset.UtcNow;
        ReviewedByEntraTenantId = Guid.Parse(reviewerTenantId).ToString("D");
        ReviewedByEntraObjectId = Guid.Parse(reviewerObjectId).ToString("D");
        ReviewReason = null;
        Touch();
    }

    public void Reject(string reviewerTenantId, string reviewerObjectId, string reason)
    {
        if (Status != TenantOnboardingStatus.Pending) throw new InvalidOperationException("Only pending applications can be rejected.");
        if (!Guid.TryParse(reviewerTenantId, out _) || !Guid.TryParse(reviewerObjectId, out _))
            throw new ArgumentException("A verified reviewer identity is required.");
        var validatedReason = Required(reason, 1000, nameof(reason));
        Status = TenantOnboardingStatus.Rejected;
        ReviewedAt = DateTimeOffset.UtcNow;
        ReviewedByEntraTenantId = Guid.Parse(reviewerTenantId).ToString("D");
        ReviewedByEntraObjectId = Guid.Parse(reviewerObjectId).ToString("D");
        ReviewReason = validatedReason;
        Touch();
    }

    private static string Required(string value, int maxLength, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > maxLength)
            throw new ArgumentException($"A value of 1 to {maxLength} characters is required.", parameter);
        return value.Trim();
    }

    private static string? Optional(string? value, int maxLength, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Trim().Length > maxLength) throw new ArgumentException($"Value must be at most {maxLength} characters.", parameter);
        return value.Trim();
    }
}
