using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateScheduleExceptionRequest(Guid BranchId, Guid EmployeeId, DateOnly Date,
    string Type, string Reason, TimeOnly? StartTime = null, TimeOnly? EndTime = null);

public static class ScheduleExceptionEndpoints
{
    public static IEndpointRouteBuilder MapScheduleExceptionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/schedule-exceptions").RequireAuthorization("permission:schedule.manage");
        group.MapGet("/", List);
        group.MapPost("/", Create);
        return app;
    }

    private static async Task<IResult> List(AppDbContext db, ICurrentActor actor, HttpContext http,
        DateOnly? from, DateOnly? to, Guid? employeeId, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        if (from is not null && to is not null && to < from)
            return Results.BadRequest(new { code = "invalid_range", message = "The end date must not precede the start date." });

        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query = db.ScheduleExceptions.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (from is not null) query = query.Where(x => x.Date >= from.Value);
        if (to is not null) query = query.Where(x => x.Date <= to.Value);
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId.Value);

        var items = await (from exception in query
            join employee in db.Employees.AsNoTracking()
                on new { exception.TenantId, exception.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
            join branch in db.Branches.AsNoTracking()
                on new { exception.TenantId, exception.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
            orderby exception.Date descending
            select new { exception.Id, exception.EmployeeId, employeeName = employee.FirstName + " " + employee.LastName,
                exception.BranchId, branchName = branch.Name, exception.Date, type = exception.Type.ToString(),
                exception.Reason, exception.StartTime, exception.EndTime, exception.CreatedAt })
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
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/schedule-exceptions/{item.Id}", new {
                item.Id, item.EmployeeId, item.BranchId, item.Date, type = item.Type.ToString(),
                item.Reason, item.StartTime, item.EndTime
            });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }
    }
}
