using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Attendance;

public enum GeofenceAlertStatus { Open, Acknowledged, Resolved }

public sealed class GeofenceAlert : Entity
{
    private GeofenceAlert() { }

    public GeofenceAlert(Guid tenantId, Guid branchId, Guid geofenceId, Guid employeeId,
        string deduplicationKey, DateTimeOffset observedAt, double distanceOutsideMeters)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || geofenceId == Guid.Empty || employeeId == Guid.Empty)
            throw new ArgumentException("Tenant, branch, geofence and employee are required.");
        if (string.IsNullOrWhiteSpace(deduplicationKey) || deduplicationKey.Length > 64)
            throw new ArgumentException("A bounded deduplication key is required.", nameof(deduplicationKey));
        if (!double.IsFinite(distanceOutsideMeters) || distanceOutsideMeters < 0 || distanceOutsideMeters > 100000)
            throw new ArgumentOutOfRangeException(nameof(distanceOutsideMeters));
        TenantId = tenantId;
        BranchId = branchId;
        GeofenceId = geofenceId;
        EmployeeId = employeeId;
        DeduplicationKey = deduplicationKey;
        ObservedAt = observedAt;
        DistanceOutsideMeters = distanceOutsideMeters;
        Status = GeofenceAlertStatus.Open;
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid GeofenceId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public string DeduplicationKey { get; private set; } = "";
    public DateTimeOffset ObservedAt { get; private set; }
    public double DistanceOutsideMeters { get; private set; }
    public GeofenceAlertStatus Status { get; private set; }
    public Guid? AcknowledgedByUserId { get; private set; }
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public Guid? ResolvedByUserId { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string? ResolutionNote { get; private set; }

    public void Acknowledge(Guid userId)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Actor is required.", nameof(userId));
        if (Status == GeofenceAlertStatus.Resolved) throw new InvalidOperationException("A resolved alert cannot be acknowledged.");
        if (Status == GeofenceAlertStatus.Acknowledged) return;
        Status = GeofenceAlertStatus.Acknowledged;
        AcknowledgedByUserId = userId;
        AcknowledgedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    public void Resolve(Guid userId, string note)
    {
        if (userId == Guid.Empty) throw new ArgumentException("Actor is required.", nameof(userId));
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 1000)
            throw new ArgumentException("A resolution note between 1 and 1000 characters is required.", nameof(note));
        if (Status == GeofenceAlertStatus.Resolved) throw new InvalidOperationException("Alert is already resolved.");
        Status = GeofenceAlertStatus.Resolved;
        ResolvedByUserId = userId;
        ResolvedAt = DateTimeOffset.UtcNow;
        ResolutionNote = note.Trim();
        Touch();
    }
}
