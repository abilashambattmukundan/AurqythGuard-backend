namespace AurqythGuard.Api;

/// <summary>
/// Resolves the effective branch filter for tenant-scoped reports.
/// Tenant-wide access must be granted explicitly by the branch.manage permission.
/// </summary>
public static class BranchScopePolicy
{
    public static bool TryResolve(Guid? requestedBranchId, Guid? homeBranchId, bool tenantWideAccess,
        out Guid? effectiveBranchId)
    {
        effectiveBranchId = null;
        if (tenantWideAccess)
        {
            effectiveBranchId = requestedBranchId;
            return true;
        }

        if (homeBranchId is null ||
            (requestedBranchId is not null && requestedBranchId.Value != homeBranchId.Value))
            return false;

        effectiveBranchId = homeBranchId;
        return true;
    }
}
