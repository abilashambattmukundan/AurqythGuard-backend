using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Scheduling;

public enum ScheduleExceptionType { DayOff, ShiftOverride, Unavailability }
public enum ScheduleExceptionStatus { Pending, Approved, Rejected, Cancelled }

public sealed class ScheduleException : Entity
{
    private ScheduleException() { }

    public ScheduleException(Guid tenantId, Guid branchId, Guid employeeId, DateOnly date,
        ScheduleExceptionType type, string reason, TimeOnly? startTime = null, TimeOnly? endTime = null)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, branch and employee scope are required.");
        ValidateDetails(type, reason, startTime, endTime);
        TenantId = tenantId;
        BranchId = branchId;
        EmployeeId = employeeId;
        Date = date;
        Type = type;
        Reason = reason.Trim();
        StartTime = startTime;
        EndTime = endTime;
        Status = ScheduleExceptionStatus.Pending;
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
    public ScheduleExceptionStatus Status { get; private set; } = ScheduleExceptionStatus.Pending;
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }

    public void SetCreatedBy(Guid userId)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Actor required.");
        CreatedBy = userId;
    }

    public void UpdateDetails(DateOnly date, ScheduleExceptionType type, string reason,
        TimeOnly? startTime = null, TimeOnly? endTime = null)
    {
        EnsurePending();
        ValidateDetails(type, reason, startTime, endTime);
        Date = date;
        Type = type;
        Reason = reason.Trim();
        StartTime = startTime;
        EndTime = endTime;
        Touch();
    }

    public void Review(Guid reviewerUserId, bool approve, string? note)
    {
        EnsurePending();
        if (reviewerUserId == Guid.Empty) throw new ArgumentException("Reviewer is required.");
        if (note?.Trim().Length > 1000) throw new ArgumentException("Review note cannot exceed 1000 characters.");
        Status = approve ? ScheduleExceptionStatus.Approved : ScheduleExceptionStatus.Rejected;
        ReviewedBy = reviewerUserId;
        ReviewedAt = DateTimeOffset.UtcNow;
        ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Touch();
    }

    public void Cancel(Guid actorUserId, string reason)
    {
        if (actorUserId == Guid.Empty) throw new ArgumentException("Actor is required.");
        if (Status is not (ScheduleExceptionStatus.Pending or ScheduleExceptionStatus.Approved))
            throw new InvalidOperationException("Only pending or approved schedule exceptions can be cancelled.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new ArgumentException("A cancellation reason of at most 1000 characters is required.");
        Status = ScheduleExceptionStatus.Cancelled;
        CancelledBy = actorUserId;
        CancelledAt = DateTimeOffset.UtcNow;
        CancellationReason = reason.Trim();
        Touch();
    }

    private void EnsurePending()
    {
        if (Status != ScheduleExceptionStatus.Pending)
            throw new InvalidOperationException("Only pending schedule exceptions can be edited or reviewed.");
    }

    private static void ValidateDetails(ScheduleExceptionType type, string reason, TimeOnly? startTime, TimeOnly? endTime)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000)
            throw new ArgumentException("A reason of at most 1000 characters is required.", nameof(reason));
        if (type == ScheduleExceptionType.ShiftOverride &&
            (startTime is null || endTime is null || endTime <= startTime))
            throw new ArgumentException("Shift overrides require an end time after the start time.");
        if (type != ScheduleExceptionType.ShiftOverride && (startTime is not null || endTime is not null))
            throw new ArgumentException("Only shift overrides may specify times.");
    }
}
