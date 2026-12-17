using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Attendance;

public enum AttendanceEventType { CheckIn, CheckOut, BreakStart, BreakEnd }
public enum AttendanceSource { Qr, Gps, Pin, Manager, OfflineSync }
public enum AttendanceStatus { Accepted, PendingReview, Rejected }

public sealed class AttendanceRecord : Entity
{
    private AttendanceRecord() { }
    public AttendanceRecord(Guid tenantId, Guid branchId, Guid employeeId, AttendanceEventType eventType,
        DateTimeOffset occurredAt, AttendanceSource source, string idempotencyKey, double? latitude,
        double? longitude, double? accuracyMeters, string? evidenceReference)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Scope is required.");
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw new ArgumentException("Idempotency key is required.");
        if ((latitude is null) != (longitude is null)) throw new ArgumentException("Both coordinates must be supplied.");
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (accuracyMeters is < 0) throw new ArgumentOutOfRangeException(nameof(accuracyMeters));
        TenantId = tenantId;
        BranchId = branchId;
        EmployeeId = employeeId;
        EventType = eventType;
        OccurredAt = occurredAt;
        ReceivedAt = DateTimeOffset.UtcNow;
        Source = source;
        IdempotencyKey = idempotencyKey.Trim();
        Latitude = latitude;
        Longitude = longitude;
        AccuracyMeters = accuracyMeters;
        EvidenceReference = evidenceReference;
        Status = AttendanceStatus.Accepted;
    }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public AttendanceEventType EventType { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public AttendanceSource Source { get; private set; }
    public string IdempotencyKey { get; private set; } = "";
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }
    public double? AccuracyMeters { get; private set; }
    public string? EvidenceReference { get; private set; }
    public AttendanceStatus Status { get; private set; }
    public string? ReviewReason { get; private set; }
    public void FlagForReview(string reason) { Status = AttendanceStatus.PendingReview; ReviewReason = reason; Touch(); }
    public void Reject(string reason) { Status = AttendanceStatus.Rejected; ReviewReason = reason; Touch(); }
    public void Accept() { Status = AttendanceStatus.Accepted; ReviewReason = null; Touch(); }
}
