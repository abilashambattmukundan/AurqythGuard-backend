using AurqythGuard.Domain.Organization;

namespace AurqythGuard.UnitTests;

public sealed class SubscriptionDomainTests
{
    [Fact]
    public void NewSubscription_WithTrialEnd_StartsInTrial()
    {
        var now = DateTimeOffset.UtcNow;
        var subscription = new TenantSubscription(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionBillingCycle.Monthly, now, now.AddDays(14), now.AddDays(14));
        Assert.Equal(TenantSubscriptionStatus.Trial, subscription.Status);
    }

    [Fact]
    public void Activate_ClearsTrialAndGraceState()
    {
        var now = DateTimeOffset.UtcNow;
        var subscription = new TenantSubscription(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionBillingCycle.Monthly, now, now.AddDays(14), now.AddDays(14));
        subscription.MarkPastDue(now.AddDays(21));
        subscription.Activate(now.AddMonths(1));
        Assert.Equal(TenantSubscriptionStatus.Active, subscription.Status);
        Assert.Null(subscription.TrialEndsAt);
        Assert.Null(subscription.GracePeriodEndsAt);
    }

    [Fact]
    public void PastDue_RemainsPastDueUntilGracePeriodExpires()
    {
        var now = DateTimeOffset.UtcNow;
        var subscription = new TenantSubscription(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionBillingCycle.Monthly, now.AddDays(-40), now.AddDays(-10), null);
        subscription.MarkPastDue(now.AddDays(5));
        subscription.Expire(now);
        Assert.Equal(TenantSubscriptionStatus.PastDue, subscription.Status);
        subscription.Expire(now.AddDays(6));
        Assert.Equal(TenantSubscriptionStatus.Expired, subscription.Status);
    }

    [Fact]
    public void CancelAtPeriodEnd_ExpiresAsCancelledAfterPeriod()
    {
        var now = DateTimeOffset.UtcNow;
        var subscription = new TenantSubscription(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionBillingCycle.Monthly, now, now.AddDays(30), null);
        subscription.Cancel(now, true);
        subscription.Expire(now.AddDays(31));
        Assert.Equal(TenantSubscriptionStatus.Cancelled, subscription.Status);
    }

    [Fact]
    public void ImmediateCancellation_IsTerminal()
    {
        var now = DateTimeOffset.UtcNow;
        var subscription = new TenantSubscription(Guid.NewGuid(), Guid.NewGuid(),
            SubscriptionBillingCycle.Monthly, now, now.AddDays(30), null);
        subscription.Cancel(now, false);
        Assert.Equal(TenantSubscriptionStatus.Cancelled, subscription.Status);
        Assert.Throws<InvalidOperationException>(() => subscription.Suspend());
    }

    [Fact]
    public void Plan_RejectsInvalidLimitsAndPrices()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SubscriptionPlan("BAD", "Bad", "", "INR", -1, 0, 10, 1, 0, "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SubscriptionPlan("BAD", "Bad", "", "INR", 0, 0, 0, 1, 0, "{}"));
    }
}
