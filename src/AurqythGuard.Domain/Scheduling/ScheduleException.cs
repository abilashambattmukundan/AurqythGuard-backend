using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Scheduling;

public enum ScheduleExceptionType { DayOff, ShiftOverride, Unavailability }

public sealed class ScheduleException : Entity
{
    private ScheduleException() { }

    public ScheduleException(Guid tenantId, Guid branchId, Guid employeeId, DateOnly date,
        ScheduleExceptionType type, string reason, TimeOnly? startTime = null, TimeOnly? endTime = null)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, branch and employee scope are required.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new ArgumentException("A reason of at most 1000 characters is required.", nameof(reason));
        if (type == ScheduleExceptionType.ShiftOverride &&
            (startTime is null || endTime is null || endTime <= startTime))
            throw new ArgumentException("Shift overrides require an end time after the start time.");
        if (type != ScheduleExceptionType.ShiftOverride && (startTime is not null || endTime is not null))
            throw new ArgumentException("Only shift overrides may specify times.");

        TenantId = tenantId;
        BranchId = branchId;
        EmployeeId = employeeId;
        Date = date;
        Type = type;
        Reason = reason.Trim();
        StartTime = startTime;
        EndTime = endTime;
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DateOnly Date { get; private set; }
    public ScheduleExceptionType Type { get; private set; }
    public string Reason { get; private set; } = "";
    public TimeOnly? StartTime { get; private set; }
    public TimeOnly? EndTime { get; private set; }
    public Guid CreatedBy { get; private set; }
    public void SetCreatedBy(Guid userId) { if (userId == Guid.Empty) throw new ArgumentException("Actor required."); CreatedBy = userId; }
}
