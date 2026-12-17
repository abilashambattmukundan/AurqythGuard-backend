using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Scheduling;

public sealed class WorkSchedule : Entity
{
    private WorkSchedule() { }
    public WorkSchedule(Guid tenantId, Guid branchId, Guid employeeId, DayOfWeek dayOfWeek,
        TimeOnly startTime, TimeOnly endTime, string timeZoneId, bool crossesMidnight = false)
    {
        TenantId = tenantId;
        BranchId = branchId;
        EmployeeId = employeeId;
        DayOfWeek = dayOfWeek;
        StartTime = startTime;
        EndTime = endTime;
        TimeZoneId = timeZoneId;
        CrossesMidnight = crossesMidnight;
        if (!crossesMidnight && endTime <= startTime) throw new ArgumentException("End must be after start unless shift crosses midnight.");
        if (crossesMidnight && endTime >= startTime) throw new ArgumentException("Cross-midnight shift must end on the next day.");
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public string TimeZoneId { get; private set; } = "UTC";
    public bool CrossesMidnight { get; private set; }
}
