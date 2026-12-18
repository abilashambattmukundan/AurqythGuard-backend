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
        if (http.User.HasClaim("permission", "branch.manage"))
        {
            var valid = requestedBranchId is null || await db.Branches.AsNoTracking()
                .AnyAsync(x => x.Id == requestedBranchId && x.TenantId == tenantId, ct);
            return new BranchAccessScope(valid, requestedBranchId, null);
        }

        if (actor.UserId is null || actor.EmployeeId is null)
            return new BranchAccessScope(false, null, Array.Empty<Guid>());

        var homeBranchId = await db.Employees.AsNoTracking()
            .Where(x => x.Id == actor.EmployeeId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.BranchId)
            .FirstOrDefaultAsync(ct);
        if (homeBranchId is null)
            return new BranchAccessScope(false, null, Array.Empty<Guid>());

        var assignedBranchIds = await db.UserBranchAccesses.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.UserId == actor.UserId && x.RevokedAt == null)
            .Select(x => x.BranchId)
            .ToListAsync(ct);
        var allowed = assignedBranchIds.Append(homeBranchId.Value).Distinct().ToArray();

        if (requestedBranchId is not null)
        {
            var permitted = allowed.Contains(requestedBranchId.Value);
            return new BranchAccessScope(permitted, requestedBranchId, permitted ? new[] { requestedBranchId.Value } : Array.Empty<Guid>());
        }

        return new BranchAccessScope(true, null, allowed);
    }
}
