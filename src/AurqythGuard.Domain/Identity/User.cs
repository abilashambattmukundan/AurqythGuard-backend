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
    public bool IsActive { get; private set; }
    public bool MfaEnabled { get; private set; }
    public string? MfaSecretProtected { get; private set; }
    public void SetMfaSecret(string protectedSecret) { MfaSecretProtected = protectedSecret; Touch(); }
    public void EnableMfa() { if (string.IsNullOrWhiteSpace(MfaSecretProtected)) throw new InvalidOperationException("MFA secret must be enrolled first."); MfaEnabled = true; Touch(); }
    public void DisableMfa() { MfaEnabled = false; MfaSecretProtected = null; Touch(); }
    public DateTimeOffset? LastLoginAt { get; private set; }
    public void ChangePasswordHash(string hash) { PasswordHash = hash; Touch(); }
    public void SetMfa(bool enabled) { MfaEnabled = enabled; Touch(); }
    public void RecordLogin() { LastLoginAt = DateTimeOffset.UtcNow; Touch(); }
    public void Deactivate() { IsActive = false; Touch(); }
}
