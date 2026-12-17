using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Identity;

public sealed class User : Entity
{
    private User() { }

    public User(Guid tenantId, Guid employeeId, string email, string normalizedEmail, string passwordHash, string displayName)
    {
        if (tenantId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Tenant and employee are required.");
        if (string.IsNullOrWhiteSpace(email)) throw new ArgumentException("Email is required.");
        TenantId = tenantId;
        EmployeeId = employeeId;
        Email = email.Trim();
        NormalizedEmail = normalizedEmail.Trim().ToUpperInvariant();
        PasswordHash = passwordHash;
        DisplayName = displayName.Trim();
        IsActive = true;
    }

    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Email { get; private set; } = "";
    public string NormalizedEmail { get; private set; } = "";
    public string PasswordHash { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public bool IsActive { get; private set; }
    public bool MfaEnabled { get; private set; }
    public DateTimeOffset? LastLoginAt { get; private set; }

    public void ChangePasswordHash(string hash) { PasswordHash = hash; Touch(); }
    public void SetMfa(bool enabled) { MfaEnabled = enabled; Touch(); }
    public void RecordLogin() { LastLoginAt = DateTimeOffset.UtcNow; Touch(); }
    public void Deactivate() { IsActive = false; Touch(); }
}
