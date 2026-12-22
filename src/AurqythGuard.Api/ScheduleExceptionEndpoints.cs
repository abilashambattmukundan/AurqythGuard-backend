using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Audit;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateScheduleExceptionRequest(Guid BranchId, Guid EmployeeId, DateOnly Date,
    string Type, string Reason, TimeOnly? StartTime = null, TimeOnly? EndTime = null);
public sealed record UpdateScheduleExceptionRequest(DateOnly Date, string Type, string Reason,
    TimeOnly? StartTime = null, TimeOnly? EndTime = null);
public sealed record ReviewScheduleExceptionRequest(bool Approve, string? Note = null);
public sealed record CancelScheduleExceptionRequest(string Reason);

public static class ScheduleExceptionEndpoints
{
    public static IEndpointRouteBuilder MapScheduleExceptionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/schedule-exceptions");
        group.MapGet("/", List).RequireAuthorization("permission:schedule.manage");
        group.MapPost("/", Create).RequireAuthorization("permission:schedule.manage");
        group.MapPut("/{exceptionId:guid}", Update).RequireAuthorization("permission:schedule.manage");
        group.MapPost("/{exceptionId:guid}/review", Review).RequireAuthorization("permission:schedule.review");
        group.MapPost("/{exceptionId:guid}/cancel", Cancel).RequireAuthorization("permission:schedule.manage");
        return app;
    }

    private static async Task<IResult> List(AppDbContext db, ICurrentActor actor, HttpContext http,
        DateOnly? from, DateOnly? to, Guid? employeeId, string? status, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        if (from is not null && to is not null && to < from)
            return Results.BadRequest(new { code = "invalid_range", message = "The end date must not precede the start date." });
        ScheduleExceptionStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ScheduleExceptionStatus>(status, true, out var parsed))
                return Results.BadRequest(new { code = "invalid_status", message = "Status must be Pending, Approved, Rejected or Cancelled." });
            parsedStatus = parsed;
        }

        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query = db.ScheduleExceptions.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (from is not null) query = query.Where(x => x.Date >= from.Value);
        if (to is not null) query = query.Where(x => x.Date <= to.Value);
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId.Value);
        if (parsedStatus is not null) query = query.Where(x => x.Status == parsedStatus.Value);

        var items = await (from exception in query
            join employee in db.Employees.AsNoTracking()
                on new { exception.TenantId, exception.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
            join branch in db.Branches.AsNoTracking()
                on new { exception.TenantId, exception.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
            orderby exception.Date descending
            select new { exception.Id, exception.EmployeeId, employeeName = employee.FirstName + " " + employee.LastName,
                exception.BranchId, branchName = branch.Name, exception.Date, type = exception.Type.ToString(),
                exception.Reason, exception.StartTime, exception.EndTime, status = exception.Status.ToString(),
                exception.CreatedBy, exception.ReviewedBy, exception.ReviewedAt, exception.ReviewNote,
                exception.CancelledBy, exception.CancelledAt, exception.CancellationReason, exception.CreatedAt, exception.UpdatedAt })
            .Take(500).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> Create(CreateScheduleExceptionRequest request, AppDbContext db,
        ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (!Enum.TryParse<ScheduleExceptionType>(request.Type, true, out var type))
            return Results.BadRequest(new { code = "invalid_type", message = "Type must be DayOff, ShiftOverride or Unavailability." });
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, request.BranchId, ct)).Allowed)
            return Results.NotFound();
        var employeeExists = await db.Employees.AnyAsync(x => x.Id == request.EmployeeId &&
            x.TenantId == tenantId && x.BranchId == request.BranchId && x.Status == AurqythGuard.Domain.Employees.EmploymentStatus.Active, ct);
        if (!employeeExists) return Results.NotFound();

        try
        {
            var item = new ScheduleException(tenantId, request.BranchId, request.EmployeeId,
                request.Date, type, request.Reason, request.StartTime, request.EndTime);
            item.SetCreatedBy(userId);
            db.ScheduleExceptions.Add(item);
            AddAudit(db, tenantId, userId, "schedule_exception.created", item.Id, http);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/schedule-exceptions/{item.Id}", ToResponse(item));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }
    }

    private static async Task<IResult> Update(Guid exceptionId, UpdateScheduleExceptionRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var item = await FindScoped(exceptionId, db, actor, http, tenantId, ct);
        if (item is null) return Results.NotFound();
        if (!Enum.TryParse<ScheduleExceptionType>(request.Type, true, out var type))
            return Results.BadRequest(new { code = "invalid_type", message = "Type must be DayOff, ShiftOverride or Unavailability." });
        try
        {
            item.UpdateDetails(request.Date, type, request.Reason, request.StartTime, request.EndTime);
            AddAudit(db, tenantId, userId, "schedule_exception.updated", item.Id, http);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(item));
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_state", message = ex.Message }); }
    }

    private static async Task<IResult> Review(Guid exceptionId, ReviewScheduleExceptionRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var item = await FindScoped(exceptionId, db, actor, http, tenantId, ct);
        if (item is null) return Results.NotFound();
        try
        {
            item.Review(userId, request.Approve, request.Note);
            AddAudit(db, tenantId, userId, request.Approve ? "schedule_exception.approved" : "schedule_exception.rejected", item.Id, http);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(item));
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_state", message = ex.Message }); }
    }

    private static async Task<IResult> Cancel(Guid exceptionId, CancelScheduleExceptionRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var item = await FindScoped(exceptionId, db, actor, http, tenantId, ct);
        if (item is null) return Results.NotFound();
        try
        {
            item.Cancel(userId, request.Reason);
            AddAudit(db, tenantId, userId, "schedule_exception.cancelled", item.Id, http);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToResponse(item));
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_state", message = ex.Message }); }
    }

    private static async Task<ScheduleException?> FindScoped(Guid exceptionId, AppDbContext db,
        ICurrentActor actor, HttpContext http, Guid tenantId, CancellationToken ct)
    {
        var item = await db.ScheduleExceptions.SingleOrDefaultAsync(x => x.Id == exceptionId && x.TenantId == tenantId, ct);
        if (item is null) return null;
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, item.BranchId, ct);
        return scope.Allowed ? item : null;
    }

    private static object ToResponse(ScheduleException item) => new {
        item.Id, item.EmployeeId, item.BranchId, item.Date, type = item.Type.ToString(),
        item.Reason, item.StartTime, item.EndTime, status = item.Status.ToString(),
        item.CreatedBy, item.ReviewedBy, item.ReviewedAt, item.ReviewNote,
        item.CancelledBy, item.CancelledAt, item.CancellationReason
    };

    private static void AddAudit(AppDbContext db, Guid tenantId, Guid userId, string action, Guid resourceId, HttpContext http) =>
        db.AuditEntries.Add(new AuditEntry(tenantId, userId, action, "ScheduleException",
            resourceId.ToString(), http.TraceIdentifier));
}
