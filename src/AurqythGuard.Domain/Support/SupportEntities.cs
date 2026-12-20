using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Support;

public sealed class SupportTicket : Entity
{
    private SupportTicket() { }
    public SupportTicket(Guid tenantId, Guid branchId, Guid requesterUserId, Guid? requesterEmployeeId,
        string subject, string description, string category, string priority)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || requesterUserId == Guid.Empty)
            throw new ArgumentException("Tenant, branch and requester are required.");
        if (string.IsNullOrWhiteSpace(subject) || subject.Trim().Length > 180)
            throw new ArgumentException("A subject up to 180 characters is required.");
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 5000)
            throw new ArgumentException("A description up to 5000 characters is required.");
        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 64)
            throw new ArgumentException("A category up to 64 characters is required.");
        if (priority is not "Low" and not "Normal" and not "High" and not "Urgent")
            throw new ArgumentException("Priority must be Low, Normal, High or Urgent.");
        TenantId = tenantId; BranchId = branchId; RequesterUserId = requesterUserId;
        RequesterEmployeeId = requesterEmployeeId; Subject = subject.Trim(); Description = description.Trim();
        Category = category.Trim(); Priority = priority; Status = "Open";
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid RequesterUserId { get; private set; }
    public Guid? RequesterEmployeeId { get; private set; }
    public Guid? AssignedToUserId { get; private set; }
    public string Subject { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string Priority { get; private set; } = "Normal";
    public string Status { get; private set; } = "Open";
    public DateTimeOffset? ResolvedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public void Assign(Guid? userId) { AssignedToUserId = userId; Touch(); }
    public void ChangePriority(string priority)
    {
        if (priority is not "Low" and not "Normal" and not "High" and not "Urgent") throw new ArgumentException("Invalid priority.");
        Priority = priority; Touch();
    }
    public void Transition(string action)
    {
        switch (action)
        {
            case "start" when Status == "Open": Status = "InProgress"; break;
            case "resolve" when Status is "Open" or "InProgress": Status = "Resolved"; ResolvedAt = DateTimeOffset.UtcNow; break;
            case "reopen" when Status is "Resolved" or "Closed": Status = "Reopened"; ResolvedAt = null; ClosedAt = null; break;
            case "close" when Status == "Resolved": Status = "Closed"; ClosedAt = DateTimeOffset.UtcNow; break;
            default: throw new InvalidOperationException("The requested ticket transition is not allowed.");
        }
        Touch();
    }
}

public sealed class SupportTicketMessage : Entity
{
    private SupportTicketMessage() { }
    public SupportTicketMessage(Guid tenantId, Guid ticketId, Guid authorUserId, string body, bool isInternal)
    {
        if (tenantId == Guid.Empty || ticketId == Guid.Empty || authorUserId == Guid.Empty) throw new ArgumentException("Tenant, ticket and author are required.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 5000) throw new ArgumentException("Message is required and must not exceed 5000 characters.");
        TenantId = tenantId; TicketId = ticketId; AuthorUserId = authorUserId; Body = body.Trim(); IsInternal = isInternal;
    }
    public Guid TenantId { get; private set; }
    public Guid TicketId { get; private set; }
    public Guid AuthorUserId { get; private set; }
    public string Body { get; private set; } = "";
    public bool IsInternal { get; private set; }
}

public sealed class SupportInvestigation : Entity
{
    private SupportInvestigation() { }
    public SupportInvestigation(Guid tenantId, Guid branchId, Guid ticketId, Guid openedByUserId, string title, string summary)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || ticketId == Guid.Empty || openedByUserId == Guid.Empty) throw new ArgumentException("Investigation ownership fields are required.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 180) throw new ArgumentException("Title is required and must not exceed 180 characters.");
        if (string.IsNullOrWhiteSpace(summary) || summary.Trim().Length > 5000) throw new ArgumentException("Summary is required and must not exceed 5000 characters.");
        TenantId = tenantId; BranchId = branchId; TicketId = ticketId; OpenedByUserId = openedByUserId;
        Title = title.Trim(); Summary = summary.Trim(); Status = "Open";
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid TicketId { get; private set; }
    public Guid OpenedByUserId { get; private set; }
    public string Title { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string Status { get; private set; } = "Open";
    public DateTimeOffset? ClosedAt { get; private set; }
    public void Transition(string action)
    {
        switch (action)
        {
            case "start" when Status == "Open": Status = "InProgress"; break;
            case "close" when Status is "Open" or "InProgress": Status = "Closed"; ClosedAt = DateTimeOffset.UtcNow; break;
            case "reopen" when Status == "Closed": Status = "Open"; ClosedAt = null; break;
            default: throw new InvalidOperationException("The requested investigation transition is not allowed.");
        }
        Touch();
    }
}

public sealed class SupportInvestigationEntry : Entity
{
    private SupportInvestigationEntry() { }
    public SupportInvestigationEntry(Guid tenantId, Guid investigationId, Guid authorUserId, string entryType, string body, string? evidenceReference)
    {
        if (tenantId == Guid.Empty || investigationId == Guid.Empty || authorUserId == Guid.Empty) throw new ArgumentException("Investigation ownership fields are required.");
        if (entryType is not "Note" and not "Evidence" and not "Finding") throw new ArgumentException("Entry type must be Note, Evidence or Finding.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 5000) throw new ArgumentException("Entry body is required and must not exceed 5000 characters.");
        if (evidenceReference?.Length > 512) throw new ArgumentException("Evidence reference must not exceed 512 characters.");
        if (entryType == "Evidence" && string.IsNullOrWhiteSpace(evidenceReference)) throw new ArgumentException("Evidence entries require a secure storage reference.");
        TenantId = tenantId; InvestigationId = investigationId; AuthorUserId = authorUserId;
        EntryType = entryType; Body = body.Trim(); EvidenceReference = evidenceReference?.Trim();
    }
    public Guid TenantId { get; private set; }
    public Guid InvestigationId { get; private set; }
    public Guid AuthorUserId { get; private set; }
    public string EntryType { get; private set; } = "Note";
    public string Body { get; private set; } = "";
    public string? EvidenceReference { get; private set; }
}
