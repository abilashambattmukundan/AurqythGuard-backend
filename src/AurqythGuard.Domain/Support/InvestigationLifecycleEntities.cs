using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Support;

public enum InvestigationRiskSignalStatus { Open, Acknowledged, Dismissed, Resolved }
public enum InvestigationRequestStatus { Pending, Responded, Expired, Cancelled }
public enum InvestigationAppealStatus { Submitted, Accepted, Rejected }

public sealed class InvestigationRiskSignal : Entity
{
    private InvestigationRiskSignal() { }
    public InvestigationRiskSignal(Guid tenantId, Guid investigationId, Guid branchId,
        string category, string severity, string description, string source)
    {
        if (tenantId == Guid.Empty || investigationId == Guid.Empty || branchId == Guid.Empty)
            throw new ArgumentException("Tenant, investigation and branch are required.");
        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 80)
            throw new ArgumentException("A risk-signal category up to 80 characters is required.");
        if (severity is not "Low" and not "Medium" and not "High" and not "Critical")
            throw new ArgumentException("Severity must be Low, Medium, High or Critical.");
        if (string.IsNullOrWhiteSpace(description) || description.Trim().Length > 2000)
            throw new ArgumentException("A factual risk-signal description up to 2000 characters is required.");
        if (string.IsNullOrWhiteSpace(source) || source.Trim().Length > 120)
            throw new ArgumentException("A risk-signal source up to 120 characters is required.");
        TenantId=tenantId; InvestigationId=investigationId; BranchId=branchId;
        Category=category.Trim(); Severity=severity; Description=description.Trim(); Source=source.Trim();
        Status=InvestigationRiskSignalStatus.Open;
    }
    public Guid TenantId { get; private set; }
    public Guid InvestigationId { get; private set; }
    public Guid BranchId { get; private set; }
    public string Category { get; private set; } = "";
    public string Severity { get; private set; } = "Low";
    public string Description { get; private set; } = "";
    public string Source { get; private set; } = "";
    public InvestigationRiskSignalStatus Status { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public void Review(Guid actorId, string action, string note)
    {
        if (actorId == Guid.Empty) throw new ArgumentException("Reviewer is required.");
        if (action is not "acknowledge" and not "dismiss" and not "resolve")
            throw new ArgumentException("Action must be acknowledge, dismiss or resolve.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 1000)
            throw new ArgumentException("A review note up to 1000 characters is required.");
        if (Status != InvestigationRiskSignalStatus.Open)
            throw new InvalidOperationException("Only open risk signals can be reviewed.");
        Status = action switch { "acknowledge" => InvestigationRiskSignalStatus.Acknowledged, "dismiss" => InvestigationRiskSignalStatus.Dismissed, _ => InvestigationRiskSignalStatus.Resolved };
        ReviewedByUserId=actorId; ReviewedAt=DateTimeOffset.UtcNow; ReviewNote=note.Trim(); Touch();
    }
}

public sealed class InvestigationExplanationRequest : Entity
{
    private InvestigationExplanationRequest() { }
    public InvestigationExplanationRequest(Guid tenantId, Guid investigationId, Guid employeeId,
        Guid requestedByUserId, string question, DateTimeOffset dueAt)
    {
        if (tenantId == Guid.Empty || investigationId == Guid.Empty || employeeId == Guid.Empty || requestedByUserId == Guid.Empty)
            throw new ArgumentException("Tenant, investigation, employee and requester are required.");
        if (string.IsNullOrWhiteSpace(question) || question.Trim().Length > 2000)
            throw new ArgumentException("An explanation request up to 2000 characters is required.");
        if (dueAt <= DateTimeOffset.UtcNow || dueAt > DateTimeOffset.UtcNow.AddDays(90))
            throw new ArgumentOutOfRangeException(nameof(dueAt), "Due date must be within the next 90 days.");
        TenantId=tenantId; InvestigationId=investigationId; EmployeeId=employeeId;
        RequestedByUserId=requestedByUserId; Question=question.Trim(); DueAt=dueAt;
        Status=InvestigationRequestStatus.Pending;
    }
    public Guid TenantId { get; private set; }
    public Guid InvestigationId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public string Question { get; private set; } = "";
    public DateTimeOffset DueAt { get; private set; }
    public InvestigationRequestStatus Status { get; private set; }
    public string? Response { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }
    public bool Cancel(Guid actorUserId, string reason)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("A cancelling manager is required.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new ArgumentException("A cancellation reason up to 1000 characters is required.");
        if (Status != InvestigationRequestStatus.Pending)
            throw new InvalidOperationException("Only a pending request can be cancelled.");
        Status = InvestigationRequestStatus.Cancelled; CancelledByUserId = actorUserId;
        CancelledAt = DateTimeOffset.UtcNow; CancellationReason = reason.Trim(); Touch(); return true;
    }
    public bool ExpireIfDue(DateTimeOffset now)
    {
        if (Status != InvestigationRequestStatus.Pending || DueAt > now) return false;
        Status = InvestigationRequestStatus.Expired;
        Touch();
        return true;
    }
    public void Respond(Guid employeeId, string response)
    {
        if (employeeId != EmployeeId) throw new InvalidOperationException("Only the requested employee can respond.");
        if (Status != InvestigationRequestStatus.Pending)
            throw new InvalidOperationException("This explanation request is no longer open.");
        if (ExpireIfDue(DateTimeOffset.UtcNow)) throw new InvalidOperationException("This explanation request has expired.");
        if (string.IsNullOrWhiteSpace(response) || response.Trim().Length > 5000)
            throw new ArgumentException("An explanation up to 5000 characters is required.");
        Response=response.Trim(); RespondedAt=DateTimeOffset.UtcNow; Status=InvestigationRequestStatus.Responded; Touch();
    }
}

public sealed class InvestigationCustomerConfirmation : Entity
{
    private InvestigationCustomerConfirmation() { }
    public InvestigationCustomerConfirmation(Guid tenantId, Guid investigationId, Guid customerId,
        Guid requestedByUserId, string question, DateTimeOffset dueAt)
    {
        if (tenantId == Guid.Empty || investigationId == Guid.Empty || customerId == Guid.Empty || requestedByUserId == Guid.Empty)
            throw new ArgumentException("Tenant, investigation, customer and requester are required.");
        if (string.IsNullOrWhiteSpace(question) || question.Trim().Length > 2000)
            throw new ArgumentException("A confirmation request up to 2000 characters is required.");
        if (dueAt <= DateTimeOffset.UtcNow || dueAt > DateTimeOffset.UtcNow.AddDays(90))
            throw new ArgumentOutOfRangeException(nameof(dueAt));
        TenantId=tenantId; InvestigationId=investigationId; CustomerId=customerId;
        RequestedByUserId=requestedByUserId; Question=question.Trim(); DueAt=dueAt;
        Status=InvestigationRequestStatus.Pending;
    }
    public Guid TenantId { get; private set; }
    public Guid InvestigationId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public string Question { get; private set; } = "";
    public DateTimeOffset DueAt { get; private set; }
    public InvestigationRequestStatus Status { get; private set; }
    public bool? Confirmed { get; private set; }
    public string? Response { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }
    public bool Cancel(Guid actorUserId, string reason)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("A cancelling manager is required.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new ArgumentException("A cancellation reason up to 1000 characters is required.");
        if (Status != InvestigationRequestStatus.Pending)
            throw new InvalidOperationException("Only a pending request can be cancelled.");
        Status = InvestigationRequestStatus.Cancelled; CancelledByUserId = actorUserId;
        CancelledAt = DateTimeOffset.UtcNow; CancellationReason = reason.Trim(); Touch(); return true;
    }
    public bool ExpireIfDue(DateTimeOffset now)
    {
        if (Status != InvestigationRequestStatus.Pending || DueAt > now) return false;
        Status = InvestigationRequestStatus.Expired;
        Touch();
        return true;
    }
    public void Respond(Guid customerId, bool confirmed, string? response)
    {
        if (customerId != CustomerId) throw new InvalidOperationException("Only the requested customer can respond.");
        if (Status != InvestigationRequestStatus.Pending)
            throw new InvalidOperationException("This confirmation request is no longer open.");
        if (ExpireIfDue(DateTimeOffset.UtcNow)) throw new InvalidOperationException("This confirmation request has expired.");
        if (response?.Trim().Length > 2000) throw new ArgumentException("Response must not exceed 2000 characters.");
        Confirmed=confirmed; Response=string.IsNullOrWhiteSpace(response)?null:response.Trim();
        RespondedAt=DateTimeOffset.UtcNow; Status=InvestigationRequestStatus.Responded; Touch();
    }
}

public sealed class InvestigationAppeal : Entity
{
    private InvestigationAppeal() { }
    public InvestigationAppeal(Guid tenantId, Guid investigationId, Guid findingEntryId,
        Guid employeeId, string grounds)
    {
        if (tenantId == Guid.Empty || investigationId == Guid.Empty || findingEntryId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, investigation, finding and employee are required.");
        if (string.IsNullOrWhiteSpace(grounds) || grounds.Trim().Length > 5000)
            throw new ArgumentException("Appeal grounds up to 5000 characters are required.");
        TenantId=tenantId; InvestigationId=investigationId; FindingEntryId=findingEntryId;
        EmployeeId=employeeId; Grounds=grounds.Trim(); Status=InvestigationAppealStatus.Submitted;
    }
    public Guid TenantId { get; private set; }
    public Guid InvestigationId { get; private set; }
    public Guid FindingEntryId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Grounds { get; private set; } = "";
    public InvestigationAppealStatus Status { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public void Review(Guid reviewerId, string decision, string note)
    {
        if (reviewerId == Guid.Empty) throw new ArgumentException("Reviewer is required.");
        if (decision is not "accept" and not "reject") throw new ArgumentException("Decision must be accept or reject.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 2000) throw new ArgumentException("A review note is required.");
        if (Status != InvestigationAppealStatus.Submitted) throw new InvalidOperationException("Only submitted appeals can be reviewed.");
        Status=decision=="accept"?InvestigationAppealStatus.Accepted:InvestigationAppealStatus.Rejected;
        ReviewedByUserId=reviewerId; ReviewedAt=DateTimeOffset.UtcNow; ReviewNote=note.Trim(); Touch();
    }
}
