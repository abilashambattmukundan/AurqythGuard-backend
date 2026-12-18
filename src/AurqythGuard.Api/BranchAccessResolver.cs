using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record BranchAccessScope(bool Allowed, Guid? SelectedBranchId, Guid[]? AllowedBranchIds);

public static class BranchAccessResolver
{
    /// <summary>Null AllowedBranchIds means explicit tenant-wide access.</summary>
    public static async Task<BranchAccessScope> ResolveAsync(AppDbContext db, ICurrentActor actor,
        HttpContext http, Guid tenantId, Guid? requestedBranchId, CancellationToken ct)
    {
        if (http.User.HasClaim("permission", "branch.access.all"))
        {
            var valid = requestedBranchId is null || await db.Branches.AsNoTracking()
                .AnyAsync(x => x.Id == requestedBranchId && x.TenantId == tenantId && x.IsActive, ct);
            return new BranchAccessScope(valid, requestedBranchId, null);
        }

        if (actor.UserId is null || actor.EmployeeId is null)
            return new BranchAccessScope(false, null, Array.Empty<Guid>());

        var homeBranchId = await (from employee in db.Employees.AsNoTracking()
            join branch in db.Branches.AsNoTracking() on new { employee.TenantId, BranchId = employee.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
            where employee.Id == actor.EmployeeId && employee.TenantId == tenantId && branch.IsActive
            select (Guid?)branch.Id).FirstOrDefaultAsync(ct);
        if (homeBranchId is null)
            return new BranchAccessScope(false, null, Array.Empty<Guid>());

        var assignedBranchIds = await (from access in db.UserBranchAccesses.AsNoTracking()
            join branch in db.Branches.AsNoTracking() on new { access.TenantId, access.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
            where access.TenantId == tenantId && access.UserId == actor.UserId && access.RevokedAt == null && branch.IsActive
            select access.BranchId).ToListAsync(ct);
        if (!BranchScopePolicy.TryResolve(requestedBranchId, homeBranchId.Value, assignedBranchIds,
            tenantWideAccess: false, out var allowedBranchIds))
            return new BranchAccessScope(false, null, Array.Empty<Guid>());

        return new BranchAccessScope(true, requestedBranchId, allowedBranchIds);
    }
}
