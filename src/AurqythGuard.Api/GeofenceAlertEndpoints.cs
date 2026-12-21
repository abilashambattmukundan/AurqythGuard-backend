using AurqythGuard.Application.Abstractions;
using AurqythGuard.Api.Api;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class GeofenceAlertEndpoints
{
    public static IEndpointRouteBuilder MapGeofenceAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/geofences/alerts", ListAlerts).RequireAuthorization("permission:attendance.review");
        api.MapPatch("/branches/{branchId:guid}/geofence/alert-policy", ConfigurePolicy).RequireAuthorization("permission:branch.manage");
        api.MapPost("/geofences/alerts/{alertId:guid}/acknowledge", Acknowledge).RequireAuthorization("permission:attendance.review");
        api.MapPost("/geofences/alerts/{alertId:guid}/resolve", Resolve).RequireAuthorization("permission:attendance.review");
        return app;
    }

    private static async Task<IResult> ListAlerts(AppDbContext db, ICurrentActor actor, HttpContext http,
        Guid? branchId, string? status, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.GeofenceAlerts.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (scope.SelectedBranchId is not null) query = query.Where(x => x.BranchId == scope.SelectedBranchId);
        else if (scope.AllowedBranchIds is not null) query = query.Where(x => scope.AllowedBranchIds.Contains(x.BranchId));
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<GeofenceAlertStatus>(status, true, out var parsed))
                return Results.BadRequest(new ApiError("invalid_status", "Status must be Open, Acknowledged or Resolved.", null));
            query = query.Where(x => x.Status == parsed);
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.ObservedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.BranchId, x.GeofenceId, x.EmployeeId, x.ObservedAt,
                x.DistanceOutsideMeters, status = x.Status.ToString(), x.AcknowledgedAt, x.ResolvedAt, x.ResolutionNote })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> ConfigurePolicy(Guid branchId, ConfigureGeofenceAlertPolicyRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        var fence = await db.Geofences.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.BranchId == branchId, ct);
        if (fence is null) return Results.NotFound();
        try { fence.ConfigureAlerts(request.Enabled, request.MinimumOutsideMeters, request.CooldownMinutes); }
        catch (ArgumentOutOfRangeException ex) { return Results.BadRequest(new ApiError("invalid_alert_policy", ex.Message, null)); }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "geofence.alert-policy.updated", "geofence", fence.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { fence.Id, fence.BranchId, fence.AlertEnabled, fence.AlertMinimumOutsideMeters, fence.AlertCooldownMinutes });
    }

    private static async Task<IResult> Acknowledge(Guid alertId, AppDbContext db, ICurrentActor actor,
        HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var alert = await db.GeofenceAlerts.FirstOrDefaultAsync(x => x.Id == alertId && x.TenantId == actor.TenantId, ct);
        if (alert is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, alert.BranchId, ct)).Allowed) return Results.NotFound();
        try { alert.Acknowledge(actor.UserId.Value); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_alert_transition", ex.Message, null)); }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "geofence.alert.acknowledged", "geofence_alert", alert.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { alert.Id, status = alert.Status.ToString(), alert.AcknowledgedAt });
    }

    private static async Task<IResult> Resolve(Guid alertId, ResolveGeofenceAlertRequest request, AppDbContext db,
        ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var alert = await db.GeofenceAlerts.FirstOrDefaultAsync(x => x.Id == alertId && x.TenantId == actor.TenantId, ct);
        if (alert is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, alert.BranchId, ct)).Allowed) return Results.NotFound();
        try { alert.Resolve(actor.UserId.Value, request.Note); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_resolution", ex.Message, null)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_alert_transition", ex.Message, null)); }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "geofence.alert.resolved", "geofence_alert", alert.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { alert.Id, status = alert.Status.ToString(), alert.ResolvedAt });
    }
}

public sealed record ConfigureGeofenceAlertPolicyRequest(bool Enabled, double MinimumOutsideMeters, int CooldownMinutes);
public sealed record ResolveGeofenceAlertRequest(string Note);
