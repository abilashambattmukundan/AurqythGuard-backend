using AurqythGuard.Application.Abstractions;
using AurqythGuard.Api.Api;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class HrLifecycleEndpoints
{
    public static IEndpointRouteBuilder MapHrLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/hr").RequireAuthorization();
        api.MapGet("/employees/{employeeId:guid}", GetEmployee).RequireAuthorization("permission:hr.read");
        api.MapGet("/employees/{employeeId:guid}/employment-history", GetEmploymentHistory).RequireAuthorization("permission:hr.read");
        api.MapPost("/employees/{employeeId:guid}/employment-events", RecordEmploymentEvent).RequireAuthorization("permission:hr.manage");
        return app;
    }

    private static async Task<IResult> GetEmployee(Guid employeeId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var employee = await (from item in db.Employees.AsNoTracking()
                              join branch in db.Branches.AsNoTracking()
                                on new { item.TenantId, item.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                              where item.Id == employeeId && item.TenantId == actor.TenantId
                              select new
                              {
                                  item.Id,
                                  item.EmployeeCode,
                                  item.FirstName,
                                  item.LastName,
                                  item.Email,
                                  item.Phone,
                                  item.JoiningDate,
                                  status = item.Status.ToString(),
                                  item.BranchId,
                                  branchName = branch.Name,
                                  item.CreatedAt,
                                  item.UpdatedAt
                              }).FirstOrDefaultAsync(ct);
        if (employee is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct)).Allowed)
            return Results.NotFound();
        return Results.Ok(employee);
    }

    private static async Task<IResult> GetEmploymentHistory(Guid employeeId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var employeeBranchId = await db.Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (employeeBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct)).Allowed)
            return Results.NotFound();

        var events = await db.EmployeeEmploymentEvents.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == employeeId)
            .OrderByDescending(x => x.EffectiveDate)
            .ThenByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id,
                eventType = x.EventType.ToString(),
                x.EffectiveDate,
                x.Reason,
                x.PerformedByUserId,
                x.CreatedAt
            }).ToListAsync(ct);
        return Results.Ok(new { items = events });
    }

    private static async Task<IResult> RecordEmploymentEvent(
        Guid employeeId,
        RecordEmploymentEventRequest request,
        AppDbContext db,
        ICurrentActor actor,
        AuditWriter audit,
        HttpContext http,
        CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Action))
            return Results.BadRequest(new ApiError("invalid_action", "Action is required.", null));

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var employee = await db.Employees.FirstOrDefaultAsync(
            x => x.Id == employeeId && x.TenantId == actor.TenantId, ct);
        if (employee is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct)).Allowed)
            return Results.NotFound();

        var action = request.Action.Trim().ToLowerInvariant();
        var effectiveDate = request.EffectiveDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        EmploymentEventType eventType;
        try
        {
            switch (action)
            {
                case "activate":
                case "reinstate":
                    if (employee.Status == EmploymentStatus.Terminated || employee.Status == EmploymentStatus.Active)
                        return Results.Conflict(new ApiError("invalid_employment_transition", "Only invited or suspended employees can be activated or reinstated.", null));
                    if (employee.Status == EmploymentStatus.Suspended)
                    {
                        eventType = EmploymentEventType.Reinstated;
                        employee.Reinstate();
                    }
                    else
                    {
                        eventType = EmploymentEventType.Hired;
                        employee.Activate(effectiveDate);
                    }
                    break;
                case "suspend":
                    if (employee.Status != EmploymentStatus.Active)
                        return Results.Conflict(new ApiError("invalid_employment_transition", "Only active employees can be suspended.", null));
                    eventType = EmploymentEventType.Suspended;
                    employee.Suspend();
                    break;
                case "terminate":
                    if (employee.Status == EmploymentStatus.Terminated)
                        return Results.Conflict(new ApiError("invalid_employment_transition", "Employee is already terminated.", null));
                    eventType = EmploymentEventType.Terminated;
                    employee.Terminate();
                    break;
                default:
                    return Results.BadRequest(new ApiError("invalid_action", "Action must be activate, reinstate, suspend or terminate.", null));
            }

            var employmentEvent = new EmployeeEmploymentEvent(
                actor.TenantId.Value, employee.Id, eventType, effectiveDate, request.Reason ?? string.Empty, actor.UserId.Value);
            db.EmployeeEmploymentEvents.Add(employmentEvent);

            var linkedUser = await db.Users.FirstOrDefaultAsync(
                x => x.TenantId == actor.TenantId && x.EmployeeId == employee.Id, ct);

            if (eventType == EmploymentEventType.Reinstated && linkedUser is not null)
                linkedUser.Activate();

            // Deactivate the account and revoke all refresh sessions when employment is suspended or terminated.
            if ((employee.Status is EmploymentStatus.Suspended or EmploymentStatus.Terminated) && linkedUser is not null)
            {
                linkedUser.Deactivate();
                var sessions = await db.RefreshTokens.Where(
                    x => x.TenantId == actor.TenantId && x.UserId == linkedUser.Id && x.RevokedAt == null).ToListAsync(ct);
                foreach (var session in sessions) session.Revoke(null, DateTimeOffset.UtcNow);
            }

            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "hr.employment." + action,
                "employee", employee.Id.ToString(), http.TraceIdentifier, ct);
            await transaction.CommitAsync(ct);
            return Results.Created($"/api/v1/hr/employees/{employee.Id}/employment-history/{employmentEvent.Id}",
                new
                {
                    employmentEvent.Id,
                    employeeId = employee.Id,
                    eventType = employmentEvent.EventType.ToString(),
                    employmentEvent.EffectiveDate,
                    employmentEvent.Reason,
                    status = employee.Status.ToString()
                });
        }
        catch (ArgumentException ex)
        {
            await transaction.RollbackAsync(ct);
            return Results.BadRequest(new ApiError("invalid_employment_event", ex.Message, null));
        }
        catch (InvalidOperationException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("invalid_employment_transition", "Employment transition is not allowed.", null));
        }
    }
}

public sealed record RecordEmploymentEventRequest(string Action, DateOnly? EffectiveDate, string? Reason);
