using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Identity;

/// <summary>Explicit additional branch access granted to a tenant user.</summary>
public sealed class UserBranchAccess : Entity
{
    private UserBranchAccess() { }

    public UserBranchAccess(Guid tenantId, Guid userId, Guid branchId, Guid grantedByUserId)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty || branchId == Guid.Empty || grantedByUserId == Guid.Empty)
            throw new ArgumentException("Tenant, user, branch and granting user are required.");
        TenantId = tenantId;
        UserId = userId;
        BranchId = branchId;
        GrantedByUserId = grantedByUserId;
    }

    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid GrantedByUserId { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public bool IsActive => RevokedAt is null;

    public void Revoke(Guid revokedByUserId, DateTimeOffset revokedAt)
    {
        if (revokedByUserId == Guid.Empty) throw new ArgumentException("Revoking user is required.");
        if (RevokedAt is not null) throw new InvalidOperationException("Branch access has already been revoked.");
        RevokedAt = revokedAt;
        RevokedByUserId = revokedByUserId;
        Touch();
    }
}
