using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class GeofenceAlertRecorder
{
    public static async Task RecordAsync(AppDbContext db, Geofence geofence, Guid employeeId,
        double latitude, double longitude, double accuracyMeters, DateTimeOffset occurredAt,
        CancellationToken ct)
    {
        if (!geofence.AlertEnabled || accuracyMeters > geofence.MaxAccuracyMeters) return;
        var distance = Geofence.DistanceMeters(geofence.Latitude, geofence.Longitude, latitude, longitude);
        var outsideMeters = Math.Max(0, distance - geofence.RadiusMeters - accuracyMeters);
        if (outsideMeters < geofence.AlertMinimumOutsideMeters) return;

        var bucketTicks = TimeSpan.FromMinutes(geofence.AlertCooldownMinutes).Ticks;
        var bucket = occurredAt.UtcDateTime.Ticks / bucketTicks;
        var rawKey = $"{geofence.TenantId:N}:{geofence.BranchId:N}:{employeeId:N}:{bucket}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey)));
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        // The unique tenant/key constraint makes concurrent attempts in the same cooldown
        // window idempotent without relying on an application-level read-before-write.
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO geofence_alerts
                (id, tenant_id, branch_id, geofence_id, employee_id, deduplication_key,
                 observed_at, distance_outside_meters, status, created_at, updated_at, version)
            VALUES
                ({id}, {geofence.TenantId}, {geofence.BranchId}, {geofence.Id}, {employeeId},
                 {key}, {occurredAt}, {outsideMeters}, 'Open', {now}, {now}, 1)
            ON CONFLICT (tenant_id, deduplication_key) DO NOTHING", ct);
    }
}
