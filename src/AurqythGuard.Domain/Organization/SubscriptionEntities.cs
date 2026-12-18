using AurqythGuard.Domain.Common;
using System.Text.Json.Serialization;

namespace AurqythGuard.Domain.Organization;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SubscriptionBillingCycle { Monthly, Annual }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TenantSubscriptionStatus { Trial, Active, PastDue, Suspended, Cancelled, Expired }

public sealed class SubscriptionPlan : Entity
{
    private SubscriptionPlan() { }

    public SubscriptionPlan(string code, string name, string description, string currency,
        decimal monthlyPrice, decimal annualPrice, int maxEmployees, int maxBranches,
        int trialDays, string featuresJson)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 32) throw new ArgumentException("Plan code is required and must be at most 32 characters.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120) throw new ArgumentException("Plan name is required and must be at most 120 characters.");
        if (monthlyPrice < 0 || annualPrice < 0) throw new ArgumentOutOfRangeException(nameof(monthlyPrice));
        if (maxEmployees < 1 || maxBranches < 1) throw new ArgumentOutOfRangeException(nameof(maxEmployees));
        if (trialDays < 0 || trialDays > 90) throw new ArgumentOutOfRangeException(nameof(trialDays));
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3) throw new ArgumentException("Currency must be a three-letter code.");
        Code = code.Trim().ToUpperInvariant();
        Name = name.Trim();
        Description = description?.Trim() ?? string.Empty;
        Currency = currency.Trim().ToUpperInvariant();
        MonthlyPrice = decimal.Round(monthlyPrice, 2, MidpointRounding.AwayFromZero);
        AnnualPrice = decimal.Round(annualPrice, 2, MidpointRounding.AwayFromZero);
        MaxEmployees = maxEmployees;
        MaxBranches = maxBranches;
        TrialDays = trialDays;
        FeaturesJson = string.IsNullOrWhiteSpace(featuresJson) ? "{}" : featuresJson;
        IsActive = true;
    }

    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Currency { get; private set; } = "INR";
    public decimal MonthlyPrice { get; private set; }
    public decimal AnnualPrice { get; private set; }
    public int MaxEmployees { get; private set; }
    public int MaxBranches { get; private set; }
    public int TrialDays { get; private set; }
    public string FeaturesJson { get; private set; } = "{}";
    public bool IsActive { get; private set; }

    public void Update(string name, string description, decimal monthlyPrice, decimal annualPrice,
        int maxEmployees, int maxBranches, int trialDays, string featuresJson)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120) throw new ArgumentException("Plan name is required and must be at most 120 characters.");
        if (monthlyPrice < 0 || annualPrice < 0 || maxEmployees < 1 || maxBranches < 1 || trialDays < 0 || trialDays > 90)
            throw new ArgumentOutOfRangeException(nameof(monthlyPrice));
        Name = name.Trim(); Description = description?.Trim() ?? string.Empty;
        MonthlyPrice = decimal.Round(monthlyPrice, 2, MidpointRounding.AwayFromZero);
        AnnualPrice = decimal.Round(annualPrice, 2, MidpointRounding.AwayFromZero);
        MaxEmployees = maxEmployees; MaxBranches = maxBranches; TrialDays = trialDays;
        FeaturesJson = string.IsNullOrWhiteSpace(featuresJson) ? "{}" : featuresJson;
        Touch();
    }

    public void Deactivate() { IsActive = false; Touch(); }
    public void Activate() { IsActive = true; Touch(); }
}

public sealed class TenantSubscription : Entity
{
    private TenantSubscription() { }

    public TenantSubscription(Guid tenantId, Guid planId, SubscriptionBillingCycle billingCycle,
        DateTimeOffset startsAt, DateTimeOffset currentPeriodEndsAt, DateTimeOffset? trialEndsAt)
    {
        if (tenantId == Guid.Empty || planId == Guid.Empty) throw new ArgumentException("Tenant and plan are required.");
        if (currentPeriodEndsAt <= startsAt) throw new ArgumentException("Subscription period end must be after start.");
        if (trialEndsAt is not null && (trialEndsAt <= startsAt || trialEndsAt > currentPeriodEndsAt))
            throw new ArgumentException("Trial end must fall within the subscription period.");
        TenantId = tenantId; PlanId = planId; BillingCycle = billingCycle;
        StartsAt = startsAt; CurrentPeriodEndsAt = currentPeriodEndsAt; TrialEndsAt = trialEndsAt;
        Status = trialEndsAt is not null ? TenantSubscriptionStatus.Trial : TenantSubscriptionStatus.Active;
    }

    public Guid TenantId { get; private set; }
    public Guid PlanId { get; private set; }
    public SubscriptionBillingCycle BillingCycle { get; private set; }
    public TenantSubscriptionStatus Status { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset CurrentPeriodEndsAt { get; private set; }
    public DateTimeOffset? TrialEndsAt { get; private set; }
    public DateTimeOffset? GracePeriodEndsAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public bool CancelAtPeriodEnd { get; private set; }
    public string? ExternalCustomerReference { get; private set; }
    public string? ExternalSubscriptionReference { get; private set; }

    public void ChangePlan(Guid planId, SubscriptionBillingCycle cycle, DateTimeOffset periodEnd)
    {
        if (planId == Guid.Empty || periodEnd <= DateTimeOffset.UtcNow) throw new ArgumentException("A valid plan and future period end are required.");
        if (Status is TenantSubscriptionStatus.Cancelled or TenantSubscriptionStatus.Expired) throw new InvalidOperationException("A cancelled or expired subscription must be renewed before changing plan.");
        PlanId = planId; BillingCycle = cycle; CurrentPeriodEndsAt = periodEnd; TrialEndsAt = null;
        if (Status == TenantSubscriptionStatus.Trial) Status = TenantSubscriptionStatus.Active;
        Touch();
    }

    public void MarkPastDue(DateTimeOffset gracePeriodEndsAt)
    {
        if (Status is TenantSubscriptionStatus.Cancelled or TenantSubscriptionStatus.Expired or TenantSubscriptionStatus.Suspended)
            throw new InvalidOperationException("This subscription cannot become past due from its current state.");
        if (gracePeriodEndsAt <= DateTimeOffset.UtcNow) throw new ArgumentException("Grace period must end in the future.");
        Status = TenantSubscriptionStatus.PastDue; GracePeriodEndsAt = gracePeriodEndsAt; Touch();
    }

    public void Suspend()
    {
        if (Status is TenantSubscriptionStatus.Cancelled or TenantSubscriptionStatus.Expired) throw new InvalidOperationException("Cancelled or expired subscriptions cannot be suspended.");
        Status = TenantSubscriptionStatus.Suspended; Touch();
    }

    public void Activate(DateTimeOffset periodEnd)
    {
        if (periodEnd <= DateTimeOffset.UtcNow) throw new ArgumentException("Period end must be in the future.");
        Status = TenantSubscriptionStatus.Active; CurrentPeriodEndsAt = periodEnd;
        TrialEndsAt = null; GracePeriodEndsAt = null; CancelledAt = null; CancelAtPeriodEnd = false; Touch();
    }

    public void Cancel(DateTimeOffset now, bool atPeriodEnd)
    {
        if (Status == TenantSubscriptionStatus.Cancelled) return;
        if (Status == TenantSubscriptionStatus.Expired) throw new InvalidOperationException("Expired subscription cannot be cancelled.");
        CancelAtPeriodEnd = atPeriodEnd;
        if (!atPeriodEnd) { Status = TenantSubscriptionStatus.Cancelled; CancelledAt = now; }
        Touch();
    }

    public void Expire(DateTimeOffset now)
    {
        if (Status is TenantSubscriptionStatus.Cancelled or TenantSubscriptionStatus.Expired) return;
        var accessWindowEndsAt = GracePeriodEndsAt is { } grace && grace > CurrentPeriodEndsAt ? grace : CurrentPeriodEndsAt;
        if (accessWindowEndsAt > now) return;
        if (CancelAtPeriodEnd)
        {
            Status = TenantSubscriptionStatus.Cancelled;
            CancelledAt = now;
        }
        else
        {
            Status = TenantSubscriptionStatus.Expired;
            CancelledAt ??= now;
        }
        Touch();
    }

    public void SetExternalReferences(string? customerReference, string? subscriptionReference)
    {
        ExternalCustomerReference = string.IsNullOrWhiteSpace(customerReference) ? null : customerReference.Trim();
        ExternalSubscriptionReference = string.IsNullOrWhiteSpace(subscriptionReference) ? null : subscriptionReference.Trim();
        Touch();
    }
}

public sealed class PlatformAuditEntry : Entity
{
    private PlatformAuditEntry() { }
    public PlatformAuditEntry(string actorEntraTenantId, string actorEntraObjectId, string action,
        string resourceType, string resourceId, string? detailsJson, string? correlationId)
    {
        if (string.IsNullOrWhiteSpace(actorEntraTenantId) || string.IsNullOrWhiteSpace(actorEntraObjectId))
            throw new ArgumentException("Platform administrator identity is required.");
        ActorEntraTenantId = actorEntraTenantId.Trim(); ActorEntraObjectId = actorEntraObjectId.Trim();
        Action = action.Trim(); ResourceType = resourceType.Trim(); ResourceId = resourceId.Trim();
        DetailsJson = string.IsNullOrWhiteSpace(detailsJson) ? "{}" : detailsJson;
        CorrelationId = correlationId;
    }
    public string ActorEntraTenantId { get; private set; } = "";
    public string ActorEntraObjectId { get; private set; } = "";
    public string Action { get; private set; } = "";
    public string ResourceType { get; private set; } = "";
    public string ResourceId { get; private set; } = "";
    public string DetailsJson { get; private set; } = "{}";
    public string? CorrelationId { get; private set; }
}