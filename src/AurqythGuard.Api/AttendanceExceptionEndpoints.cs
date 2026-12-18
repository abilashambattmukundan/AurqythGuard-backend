using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class AttendanceExceptionEndpoints
{
    public static IEndpointRouteBuilder MapAttendanceExceptionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/attendance/exceptions", ListExceptions)
            .RequireAuthorization("permission:attendance.review");
        return app;
    }

    private static async Task<IResult> ListExceptions(
        AppDbContext db,
        ICurrentActor actor,
        HttpContext http,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, cancellationToken);
        if (!branchScope.Allowed) return Results.NotFound();

        var take = Math.Clamp(limit ?? 200, 1, 500);
        var items = await (
            from record in db.AttendanceRecords.AsNoTracking()
            join employee in db.Employees.AsNoTracking()
                on new { record.TenantId, record.EmployeeId }
                equals new { employee.TenantId, EmployeeId = employee.Id }
            join branch in db.Branches.AsNoTracking()
                on new { record.TenantId, record.BranchId }
                equals new { branch.TenantId, BranchId = branch.Id }
            where record.TenantId == tenantId &&
                  (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(record.BranchId)) &&
                  (record.Status == AurqythGuard.Domain.Attendance.AttendanceStatus.PendingReview ||
                   record.Status == AurqythGuard.Domain.Attendance.AttendanceStatus.Rejected)
            orderby record.OccurredAt descending
            select new
            {
                id = record.Id,
                attendanceRecordId = record.Id,
                employeeId = employee.Id,
                employeeName = employee.FirstName + " " + employee.LastName,
                branchId = branch.Id,
                branchName = branch.Name,
                eventType = record.EventType.ToString(),
                source = record.Source.ToString(),
                occurredAt = record.OccurredAt,
                receivedAt = record.ReceivedAt,
                status = record.Status.ToString(),
                reason = record.ReviewReason
            })
            .Take(take)
            .ToListAsync(cancellationToken);

        return Results.Ok(new { items, count = items.Count });
    }
}
