using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Customers;

public sealed class CustomerRefreshToken : Entity
{
    private CustomerRefreshToken() { }

    public CustomerRefreshToken(Guid tenantId, Guid customerId, string tokenHash, DateTimeOffset expiresAt,
        string? deviceId, string? userAgent, string? ipAddress)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty || string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != 64)
            throw new ArgumentException("A tenant, customer and SHA-256 token hash are required.");
        if (expiresAt <= DateTimeOffset.UtcNow) throw new ArgumentException("Refresh token expiry must be in the future.");
        TenantId = tenantId; CustomerId = customerId; TokenHash = tokenHash; ExpiresAt = expiresAt;
        DeviceId = deviceId; UserAgent = userAgent; IpAddress = ipAddress;
    }

    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? ReplacedByTokenHash { get; private set; }
    public string? DeviceId { get; private set; }
    public string? UserAgent { get; private set; }
    public string? IpAddress { get; private set; }
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
    public bool Revoke(string? replacementHash, DateTimeOffset now)
    {
        if (!IsActive(now)) return false;
        RevokedAt = now; ReplacedByTokenHash = replacementHash; Touch(); return true;
    }
}