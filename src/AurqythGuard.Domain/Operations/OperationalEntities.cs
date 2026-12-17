using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

public enum WorkflowState { Draft, Submitted, Approved, Rejected, Cancelled }
public enum VisitState { Planned, Started, Completed, Cancelled }

public sealed class Visit : Entity
{
    private Visit() { }
    public Visit(Guid tenantId, Guid employeeId, string title, DateTimeOffset plannedAt)
    { TenantId = tenantId; EmployeeId = employeeId; Title = title.Trim(); PlannedAt = plannedAt; State = VisitState.Planned; }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Title { get; private set; } = "";
    public DateTimeOffset PlannedAt { get; private set; }
    public VisitState State { get; private set; }
    public void Start() { if (State != VisitState.Planned) throw new InvalidOperationException("Visit cannot start from current state."); State = VisitState.Started; Touch(); }
    public void Complete() { if (State != VisitState.Started) throw new InvalidOperationException("Only started visits can complete."); State = VisitState.Completed; Touch(); }
}

public sealed class EmployeeRequest : Entity
{
    private EmployeeRequest() { }
    public EmployeeRequest(Guid tenantId, Guid employeeId, string category, string description)
    { TenantId = tenantId; EmployeeId = employeeId; Category = category.Trim(); Description = description.Trim(); State = WorkflowState.Submitted; }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string Category { get; private set; } = "";
    public string Description { get; private set; } = "";
    public WorkflowState State { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public string? ResolutionNote { get; private set; }
    public void Resolve(Guid actorId, bool approve, string? note)
    {
        if (State != WorkflowState.Submitted) throw new InvalidOperationException("Only submitted requests can be resolved.");
        ResolvedBy = actorId; ResolutionNote = note;
        State = approve ? WorkflowState.Approved : WorkflowState.Rejected;
        Touch();
    }
}

public sealed class ExpenseClaim : Entity
{
    private ExpenseClaim() { }
    public ExpenseClaim(Guid tenantId, Guid employeeId, decimal amount, string currency, string description)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        TenantId = tenantId; EmployeeId = employeeId; Amount = amount; Currency = currency.ToUpperInvariant();
        Description = description.Trim(); State = WorkflowState.Submitted;
    }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "INR";
    public string Description { get; private set; } = "";
    public WorkflowState State { get; private set; }
}
