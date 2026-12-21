using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Identity;
public sealed class User : Entity
{
    private User() { }
    public User(Guid tenantId, Guid employeeId, string email, string passwordHash, string displayName)
    {
        if (tenantId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Tenant and employee are required.");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(passwordHash)) throw new ArgumentException("Email and password hash are required.");
        TenantId = tenantId; EmployeeId = employeeId; Email = email.Trim();
        NormalizedEmail = email.Trim().ToUpperInvariant(); PasswordHash = passwordHash; DisplayName = displayName.Trim(); IsActive = true;
    }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Email { get; private set; } = "";
    public string NormalizedEmail { get; private set; } = "";
    public string PasswordHash { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public string NotificationPreferencesJson { get; private set; } = "{}";
    public void SetNotificationPreferencesJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 4096) throw new ArgumentException("Notification preferences JSON is required and must not exceed 4096 characters.", nameof(json));
        NotificationPreferencesJson = json;
        Touch();
    }
    public string SecurityStamp { get; private set; } = Guid.NewGuid().ToString("N");
    public string? EntraObjectId { get; private set; }
    public string? EntraTenantId { get; private set; }
    public void LinkEntraIdentity(string objectId, string entraTenantId)
    {
        if (string.IsNullOrWhiteSpace(objectId) || string.IsNullOrWhiteSpace(entraTenantId)) throw new ArgumentException("Entra object and tenant identifiers are required.");
        if (EntraObjectId is not null && (!string.Equals(EntraObjectId, objectId, StringComparison.Ordinal) || !string.Equals(EntraTenantId, entraTenantId, StringComparison.Ordinal)))
            throw new InvalidOperationException("An Entra identity is already linked to this user.");
        EntraObjectId = objectId.Trim(); EntraTenantId = entraTenantId.Trim(); RotateSecurityStamp(); Touch();
    }
    public bool IsActive { get; private set; }
    public bool MfaEnabled { get; private set; }
    public string? MfaSecretProtected { get; private set; }
    public void SetMfaSecret(string protectedSecret) { if (string.IsNullOrWhiteSpace(protectedSecret)) throw new ArgumentException("Protected MFA secret is required.", nameof(protectedSecret)); MfaSecretProtected = protectedSecret; Touch(); }
    public void EnableMfa() { if (string.IsNullOrWhiteSpace(MfaSecretProtected)) throw new InvalidOperationException("MFA secret must be enrolled first."); MfaEnabled = true; RotateSecurityStamp(); Touch(); }
    public void DisableMfa() { MfaEnabled = false; MfaSecretProtected = null; RotateSecurityStamp(); Touch(); }
    public DateTimeOffset? LastLoginAt { get; private set; }
    public int FailedLoginAttempts { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public bool IsLocked(DateTimeOffset now) => LockedUntil is not null && LockedUntil > now;
    public void RecordFailedLogin(DateTimeOffset now) { FailedLoginAttempts=Math.Min(FailedLoginAttempts+1,5); if(FailedLoginAttempts>=5) LockedUntil=now.AddMinutes(15); Touch(); }
    public void ClearLoginFailures() { FailedLoginAttempts=0; LockedUntil=null; Touch(); }
    public void ChangePasswordHash(string hash) { if (string.IsNullOrWhiteSpace(hash)) throw new ArgumentException("Password hash is required.", nameof(hash)); PasswordHash = hash; FailedLoginAttempts=0; LockedUntil=null; RotateSecurityStamp(); Touch(); }
    public void SetMfa(bool enabled) { MfaEnabled = enabled; RotateSecurityStamp(); Touch(); }
    public void RecordLogin() { LastLoginAt = DateTimeOffset.UtcNow; FailedLoginAttempts=0; LockedUntil=null; Touch(); }
    public void Deactivate() { if (!IsActive) return; IsActive = false; RotateSecurityStamp(); Touch(); }
    public void Activate() { if (IsActive) return; IsActive = true; RotateSecurityStamp(); Touch(); }
    private void RotateSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");
}
