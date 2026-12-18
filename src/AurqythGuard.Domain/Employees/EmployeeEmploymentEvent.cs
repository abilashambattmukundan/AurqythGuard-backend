using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Employees;

public enum EmploymentEventType
{
    Hired,
    Reinstated,
    Suspended,
    Terminated
}

public sealed class EmployeeEmploymentEvent : Entity
{
    private EmployeeEmploymentEvent() { }

    public EmployeeEmploymentEvent(
        Guid tenantId,
        Guid employeeId,
        EmploymentEventType eventType,
        DateOnly effectiveDate,
        string reason,
        Guid performedByUserId)
    {
        if (tenantId == Guid.Empty || employeeId == Guid.Empty || performedByUserId == Guid.Empty)
            throw new ArgumentException("Tenant, employee and actor are required.");
        if (effectiveDate == default || effectiveDate > DateOnly.FromDateTime(DateTime.UtcNow))
            throw new ArgumentException("Effective date must be today or in the past.");
        var normalizedReason = (reason ?? string.Empty).Trim();
        if (!Enum.IsDefined(eventType))
            throw new ArgumentException("Unknown employment event type.");
        if ((eventType is EmploymentEventType.Suspended or EmploymentEventType.Terminated) &&
            string.IsNullOrWhiteSpace(normalizedReason))
            throw new ArgumentException("A reason is required for suspension or termination.");
        if (normalizedReason.Length > 1000)
            throw new ArgumentException("Reason cannot exceed 1000 characters.");

        TenantId = tenantId;
        EmployeeId = employeeId;
        EventType = eventType;
        EffectiveDate = effectiveDate;
        Reason = normalizedReason;
        PerformedByUserId = performedByUserId;
    }

    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public EmploymentEventType EventType { get; private set; }
    public DateOnly EffectiveDate { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public Guid PerformedByUserId { get; private set; }
}
