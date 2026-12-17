using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Attendance;

public sealed class QrChallenge : Entity
{
    private QrChallenge() { }
    public QrChallenge(Guid tenantId, Guid branchId, string tokenHash, DateTimeOffset expiresAt)
    {
        TenantId = tenantId;
        BranchId = branchId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        if (expiresAt <= DateTimeOffset.UtcNow) throw new ArgumentException("Expiry must be in the future.");
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RedeemedAt { get; private set; }
    public Guid? RedeemedByEmployeeId { get; private set; }
    public bool IsRedeemed => RedeemedAt.HasValue;
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;
    public bool TryRedeem(Guid employeeId, DateTimeOffset now)
    {
        if (employeeId == Guid.Empty || IsRedeemed || IsExpired(now)) return false;
        RedeemedAt = now;
        RedeemedByEmployeeId = employeeId;
        Touch();
        return true;
    }
}
