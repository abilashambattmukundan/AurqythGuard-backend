namespace AurqythGuard.Api;

/// <summary>Pure policy for resolving a user's effective branch filter.</summary>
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

    /// <summary>Home branch is always included; explicit grants add branches but never imply tenant-wide access.</summary>
    public static bool TryResolve(Guid? requestedBranchId, Guid homeBranchId,
        IEnumerable<Guid> additionalBranchIds, bool tenantWideAccess, out Guid[]? effectiveBranchIds)
    {
        effectiveBranchIds = null;
        if (tenantWideAccess) return true;
        var allowed = additionalBranchIds.Append(homeBranchId).Distinct().ToArray();
        if (requestedBranchId is not null && !allowed.Contains(requestedBranchId.Value))
        {
            effectiveBranchIds = Array.Empty<Guid>();
            return false;
        }
        effectiveBranchIds = requestedBranchId is null ? allowed : new[] { requestedBranchId.Value };
        return true;
    }
}
