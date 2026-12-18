using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Crm;

public enum LeadStatus { New, Qualified, Contacted, Converted, Lost }

public sealed class Lead : Entity
{
    private Lead() { }
    public Lead(Guid tenantId, Guid branchId, Guid assignedEmployeeId, string companyName,
        string contactName, string? email, string? phone, string source, string notes)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || assignedEmployeeId == Guid.Empty)
            throw new ArgumentException("Tenant, branch and assigned employee are required.");
        if (string.IsNullOrWhiteSpace(companyName) || companyName.Trim().Length > 180)
            throw new ArgumentException("Company name is required and must not exceed 180 characters.");
        if (string.IsNullOrWhiteSpace(contactName) || contactName.Trim().Length > 160)
            throw new ArgumentException("Contact name is required and must not exceed 160 characters.");
        if (!string.IsNullOrWhiteSpace(email) && email.Trim().Length > 254)
            throw new ArgumentException("Email must not exceed 254 characters.");
        if (!string.IsNullOrWhiteSpace(phone) && phone.Trim().Length > 32)
            throw new ArgumentException("Phone must not exceed 32 characters.");
        if (string.IsNullOrWhiteSpace(source) || source.Trim().Length > 80)
            throw new ArgumentException("Lead source is required and must not exceed 80 characters.");
        if ((notes ?? "").Length > 2000) throw new ArgumentException("Notes must not exceed 2000 characters.");
        TenantId=tenantId; BranchId=branchId; AssignedEmployeeId=assignedEmployeeId;
        CompanyName=companyName.Trim(); ContactName=contactName.Trim();
        Email=string.IsNullOrWhiteSpace(email)?null:email.Trim().ToLowerInvariant();
        Phone=string.IsNullOrWhiteSpace(phone)?null:phone.Trim();
        Source=source.Trim(); Notes=(notes??"").Trim(); Status=LeadStatus.New;
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid AssignedEmployeeId { get; private set; }
    public string CompanyName { get; private set; } = "";
    public string ContactName { get; private set; } = "";
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string Source { get; private set; } = "";
    public string Notes { get; private set; } = "";
    public LeadStatus Status { get; private set; }
    public bool MarketingConsent { get; private set; }
    public DateTimeOffset? MarketingConsentAt { get; private set; }
    public DateTimeOffset? MarketingConsentRevokedAt { get; private set; }
    public string? MarketingConsentSource { get; private set; }

    public void RecordMarketingConsent(bool granted, string source, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Trim().Length > 120)
            throw new ArgumentException("Consent source is required and must not exceed 120 characters.");
        MarketingConsent = granted;
        MarketingConsentSource = source.Trim();
        if (granted)
        {
            MarketingConsentAt = now;
            MarketingConsentRevokedAt = null;
        }
        else
        {
            MarketingConsentRevokedAt = now;
        }
        Touch();
    }

    public void ChangeStatus(LeadStatus status)
    {
        if (Status is LeadStatus.Converted or LeadStatus.Lost) throw new InvalidOperationException("Closed leads cannot be changed.");
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        Status=status; Touch();
    }
}
