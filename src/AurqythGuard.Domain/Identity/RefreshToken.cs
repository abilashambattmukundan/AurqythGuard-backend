using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Identity;
public sealed class RefreshToken : Entity
{
    private RefreshToken() { }
    public RefreshToken(Guid tenantId, Guid userId, string tokenHash, DateTimeOffset expiresAt, string? deviceId, string? userAgent, string? ipAddress)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty) throw new ArgumentException("Tenant and user are required.");
        if (string.IsNullOrWhiteSpace(tokenHash) || expiresAt <= DateTimeOffset.UtcNow) throw new ArgumentException("Token hash and future expiry required.");
        TenantId=tenantId; UserId=userId; TokenHash=tokenHash; ExpiresAt=expiresAt; DeviceId=deviceId; UserAgent=userAgent; IpAddress=ipAddress;
    }
    public Guid TenantId { get; private set; } public Guid UserId { get; private set; } public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; } public DateTimeOffset? RevokedAt { get; private set; }
    public string? ReplacedByTokenHash { get; private set; } public string? DeviceId { get; private set; } public string? UserAgent { get; private set; } public string? IpAddress { get; private set; }
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
    public bool Revoke(string? replacementHash, DateTimeOffset now) { if (!IsActive(now)) return false; RevokedAt=now; ReplacedByTokenHash=replacementHash; Touch(); return true; }
}
