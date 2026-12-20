using AurqythGuard.Domain.Organization;

namespace AurqythGuard.UnitTests;

public sealed class TenantOnboardingApplicationTests
{
    private static TenantOnboardingApplication Create() => new(
        "Example Company", "Technology", "https://example.com",
        "Owner Person", "owner@example.com", "+91 9876543210",
        Guid.NewGuid(), SubscriptionBillingCycle.Monthly, new string('a', 64));

    [Fact]
    public void New_application_is_pending_and_normalizes_owner_email()
    {
        var application = Create();

        Assert.Equal(TenantOnboardingStatus.Pending, application.Status);
        Assert.Equal("owner@example.com", application.OwnerEmail);
        Assert.Null(application.ReviewedAt);
        Assert.Null(application.ProvisionedTenantId);
    }


    [Fact]
    public void Owner_verification_is_bound_to_one_pending_application_identity()
    {
        var application = Create();
        var tenantId = Guid.NewGuid().ToString();
        var objectId = Guid.NewGuid().ToString();

        application.VerifyOwner(tenantId, objectId);
        Assert.Equal(tenantId, application.VerifiedOwnerEntraTenantId);
        Assert.Equal(objectId, application.VerifiedOwnerEntraObjectId);
        Assert.NotNull(application.OwnerVerifiedAt);

        Assert.Throws<InvalidOperationException>(() =>
            application.VerifyOwner(Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
    }

    [Fact]
    public void Approval_requires_verified_reviewer_identity_and_tenant()
    {
        var application = Create();

        Assert.Throws<ArgumentException>(() => application.Approve(Guid.NewGuid(), "not-a-guid", Guid.NewGuid().ToString()));
        Assert.Equal(TenantOnboardingStatus.Pending, application.Status);
    }

    [Fact]
    public void Approval_is_terminal_and_records_provisioned_tenant()
    {
        var application = Create();
        var tenantId = Guid.NewGuid();

        application.Approve(tenantId, Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        Assert.Equal(TenantOnboardingStatus.Approved, application.Status);
        Assert.Equal(tenantId, application.ProvisionedTenantId);
        Assert.NotNull(application.ReviewedAt);
        Assert.Throws<InvalidOperationException>(() =>
            application.Reject(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), "duplicate"));
    }

    [Fact]
    public void Rejection_requires_reason_and_is_terminal()
    {
        var application = Create();

        Assert.Throws<ArgumentException>(() =>
            application.Reject(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), " "));
        Assert.Equal(TenantOnboardingStatus.Pending, application.Status);

        application.Reject(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), "Unable to verify company.");

        Assert.Equal(TenantOnboardingStatus.Rejected, application.Status);
        Assert.Equal("Unable to verify company.", application.ReviewReason);
        Assert.Throws<InvalidOperationException>(() =>
            application.Approve(Guid.NewGuid(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString()));
    }

    [Fact]
    public void Constructor_rejects_empty_plan_and_invalid_idempotency_hash()
    {
        Assert.Throws<ArgumentException>(() => new TenantOnboardingApplication(
            "Example Company", "Technology", null, "Owner Person", "owner@example.com", null,
            Guid.Empty, SubscriptionBillingCycle.Monthly, new string('a', 64)));

        Assert.Throws<ArgumentException>(() => new TenantOnboardingApplication(
            "Example Company", "Technology", null, "Owner Person", "owner@example.com", null,
            Guid.NewGuid(), SubscriptionBillingCycle.Monthly, "not-a-hash"));
    }
}
