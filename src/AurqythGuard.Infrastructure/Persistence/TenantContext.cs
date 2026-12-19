using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Carries the validated application tenant for the lifetime of one dependency-injection scope.
/// It is deliberately mutable only so authentication middleware can populate it after JWT
/// validation and before the first tenant-owned database query.
/// </summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    void SetTenant(Guid tenantId);
    Task ApplyAsync(AppDbContext db, Guid tenantId, CancellationToken cancellationToken);
}

public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public async Task ApplyAsync(AppDbContext db, Guid tenantId, CancellationToken cancellationToken)
    {
        SetTenant(tenantId);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('app.tenant_id', {tenantId.ToString("D")}, false)", cancellationToken);
    }

    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("A non-empty tenant identifier is required.", nameof(tenantId));

        if (TenantId is Guid current && current != tenantId)
            throw new InvalidOperationException("The tenant context cannot be changed within a request scope.");

        TenantId = tenantId;
    }
}
