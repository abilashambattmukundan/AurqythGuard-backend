using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

public enum RoutePlanStatus { Draft, Published, InProgress, Completed, Cancelled }
public enum RouteStopStatus { Pending, Arrived, Completed, Skipped }

public sealed class Territory : Entity
{
    private Territory() { }
    public Territory(Guid tenantId, Guid branchId, string name, string code, string? description)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty) throw new ArgumentException("Tenant and branch are required.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120) throw new ArgumentException("Territory name is required and must not exceed 120 characters.");
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 32) throw new ArgumentException("Territory code is required and must not exceed 32 characters.");
        if ((description ?? "").Length > 1000) throw new ArgumentException("Description must not exceed 1000 characters.");
        TenantId = tenantId; BranchId = branchId; Name = name.Trim(); Code = code.Trim().ToUpperInvariant();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(); IsActive = true;
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string Name { get; private set; } = "";
    public string Code { get; private set; } = "";
    public string? Description { get; private set; }
    public bool IsActive { get; private set; }
    public void Deactivate() { IsActive = false; Touch(); }
}

public sealed class RoutePlan : Entity
{
    private RoutePlan() { }
    public RoutePlan(Guid tenantId, Guid branchId, Guid employeeId, Guid? territoryId,
        string name, DateOnly plannedDate)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, branch and employee are required.");
        if (territoryId == Guid.Empty) throw new ArgumentException("Territory identifier is invalid.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 160)
            throw new ArgumentException("Route name is required and must not exceed 160 characters.");
        TenantId = tenantId; BranchId = branchId; EmployeeId = employeeId; TerritoryId = territoryId;
        Name = name.Trim(); PlannedDate = plannedDate; Status = RoutePlanStatus.Draft;
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public Guid? TerritoryId { get; private set; }
    public string Name { get; private set; } = "";
    public DateOnly PlannedDate { get; private set; }
    public RoutePlanStatus Status { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public void Publish(DateTimeOffset now)
    {
        if (Status != RoutePlanStatus.Draft) throw new InvalidOperationException("Only draft routes can be published.");
        Status = RoutePlanStatus.Published; PublishedAt = now; Touch();
    }
    public void Start(DateTimeOffset now)
    {
        if (Status != RoutePlanStatus.Published) throw new InvalidOperationException("Only published routes can start.");
        Status = RoutePlanStatus.InProgress; StartedAt = now; Touch();
    }
    public void Complete(DateTimeOffset now)
    {
        if (Status != RoutePlanStatus.InProgress) throw new InvalidOperationException("Only in-progress routes can complete.");
        Status = RoutePlanStatus.Completed; CompletedAt = now; Touch();
    }
    public void Cancel()
    {
        if (Status is RoutePlanStatus.Completed or RoutePlanStatus.Cancelled)
            throw new InvalidOperationException("Closed routes cannot be cancelled.");
        Status = RoutePlanStatus.Cancelled; Touch();
    }
}

public sealed class RouteStop : Entity
{
    private RouteStop() { }
    public RouteStop(Guid tenantId, Guid routePlanId, int sequence, string title,
        string address, double latitude, double longitude, Guid? customerId, Guid? leadId,
        DateTimeOffset? plannedArrival)
    {
        if (tenantId == Guid.Empty || routePlanId == Guid.Empty) throw new ArgumentException("Tenant and route are required.");
        if (sequence < 1 || sequence > 500) throw new ArgumentOutOfRangeException(nameof(sequence));
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 160) throw new ArgumentException("Stop title is required and must not exceed 160 characters.");
        if (string.IsNullOrWhiteSpace(address) || address.Trim().Length > 500) throw new ArgumentException("Stop address is required and must not exceed 500 characters.");
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (customerId == Guid.Empty || leadId == Guid.Empty || (customerId is not null && leadId is not null))
            throw new ArgumentException("A stop may reference one customer or one lead, not both.");
        TenantId = tenantId; RoutePlanId = routePlanId; Sequence = sequence; Title = title.Trim();
        Address = address.Trim(); Latitude = latitude; Longitude = longitude; CustomerId = customerId;
        LeadId = leadId; PlannedArrival = plannedArrival; Status = RouteStopStatus.Pending;
    }
    public Guid TenantId { get; private set; }
    public Guid RoutePlanId { get; private set; }
    public int Sequence { get; private set; }
    public string Title { get; private set; } = "";
    public string Address { get; private set; } = "";
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public Guid? CustomerId { get; private set; }
    public Guid? LeadId { get; private set; }
    public DateTimeOffset? PlannedArrival { get; private set; }
    public DateTimeOffset? ArrivedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public RouteStopStatus Status { get; private set; }
    public void Arrive(DateTimeOffset now)
    {
        if (Status != RouteStopStatus.Pending) throw new InvalidOperationException("Only pending stops can be marked arrived.");
        Status = RouteStopStatus.Arrived; ArrivedAt = now; Touch();
    }
    public void Complete(DateTimeOffset now)
    {
        if (Status != RouteStopStatus.Arrived) throw new InvalidOperationException("A stop must be arrived before completion.");
        Status = RouteStopStatus.Completed; CompletedAt = now; Touch();
    }
    public void Skip()
    {
        if (Status is RouteStopStatus.Completed or RouteStopStatus.Skipped)
            throw new InvalidOperationException("Closed stops cannot be skipped.");
        Status = RouteStopStatus.Skipped; Touch();
    }
}
