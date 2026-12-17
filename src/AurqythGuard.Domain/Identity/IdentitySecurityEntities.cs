using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Identity;

public sealed class PasswordResetToken : Entity
{
    private PasswordResetToken() { }
    public PasswordResetToken(Guid tenantId, Guid userId, string tokenHash, DateTimeOffset expiresAt)
    { TenantId=tenantId; UserId=userId; TokenHash=tokenHash; ExpiresAt=expiresAt; }
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public bool IsUsable(DateTimeOffset now) => UsedAt is null && ExpiresAt > now;
    public bool Consume(DateTimeOffset now) { if(!IsUsable(now)) return false; UsedAt=now; Touch(); return true; }
    public void Invalidate(DateTimeOffset now) { if(UsedAt is null){UsedAt=now;Touch();} }
}

public sealed class EmployeeInvitation : Entity
{
    private EmployeeInvitation() { }
    public EmployeeInvitation(Guid tenantId, Guid employeeId, string email, string tokenHash, DateTimeOffset expiresAt, Guid invitedBy)
    { TenantId=tenantId; EmployeeId=employeeId; Email=email.Trim(); TokenHash=tokenHash; ExpiresAt=expiresAt; InvitedBy=invitedBy; }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Email { get; private set; } = "";
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid InvitedBy { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public bool IsUsable(DateTimeOffset now) => AcceptedAt is null && ExpiresAt > now;
    public bool Accept(DateTimeOffset now) { if(!IsUsable(now)) return false; AcceptedAt=now; Touch(); return true; }
}

public sealed class MfaRecoveryCode : Entity
{
    private MfaRecoveryCode() { }
    public MfaRecoveryCode(Guid tenantId, Guid userId, string codeHash) { TenantId=tenantId; UserId=userId; CodeHash=codeHash; }
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string CodeHash { get; private set; } = "";
    public DateTimeOffset? UsedAt { get; private set; }
    public bool Consume(DateTimeOffset now) { if(UsedAt is not null) return false; UsedAt=now; Touch(); return true; }
}
