using AurqythGuard.Infrastructure.Persistence;

namespace AurqythGuard.UnitTests;

public sealed class TenantContextTests
{
    [Fact]
    public void New_scope_has_no_tenant()
    {
        var context = new TenantContext();

        Assert.Null(context.TenantId);
    }

    [Fact]
    public void SetTenant_stores_the_validated_tenant()
    {
        var context = new TenantContext();
        var tenantId = Guid.NewGuid();

        context.SetTenant(tenantId);

        Assert.Equal(tenantId, context.TenantId);
    }

    [Fact]
    public void Setting_the_same_tenant_more_than_once_is_idempotent()
    {
        var context = new TenantContext();
        var tenantId = Guid.NewGuid();

        context.SetTenant(tenantId);
        context.SetTenant(tenantId);

        Assert.Equal(tenantId, context.TenantId);
    }

    [Fact]
    public void Tenant_cannot_be_changed_within_a_scope()
    {
        var context = new TenantContext();
        context.SetTenant(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => context.SetTenant(Guid.NewGuid()));
    }

    [Fact]
    public void Empty_tenant_identifier_is_rejected()
    {
        var context = new TenantContext();

        Assert.Throws<ArgumentException>(() => context.SetTenant(Guid.Empty));
        Assert.Null(context.TenantId);
    }
}
