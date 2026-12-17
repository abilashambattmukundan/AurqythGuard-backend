using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Crm;

public sealed class LeadFollowUp : Entity
{
    private LeadFollowUp() { }
    public LeadFollowUp(Guid tenantId, Guid leadId, Guid employeeId, DateTimeOffset scheduledAt,
        string notes, string? outcome = null)
    {
        if (tenantId == Guid.Empty || leadId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, lead and assigned employee are required.");
        if (string.IsNullOrWhiteSpace(notes) || notes.Trim().Length > 2000)
            throw new ArgumentException("Follow-up notes are required and must not exceed 2000 characters.");
        if ((outcome ?? "").Length > 1000) throw new ArgumentException("Outcome must not exceed 1000 characters.");
        TenantId=tenantId; LeadId=leadId; EmployeeId=employeeId; ScheduledAt=scheduledAt;
        Notes=notes.Trim(); Outcome=string.IsNullOrWhiteSpace(outcome)?null:outcome.Trim();
    }
    public Guid TenantId { get; private set; }
    public Guid LeadId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateTimeOffset ScheduledAt { get; private set; }
    public string Notes { get; private set; } = "";
    public string? Outcome { get; private set; }
}
