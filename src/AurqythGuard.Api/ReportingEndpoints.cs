using System.Globalization;
using System.Text;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Crm;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class ReportingEndpoints
{
    private const int MaxExportRows = 50000;

    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/reports/overview", Overview).RequireAuthorization("permission:reports.read");
        api.MapGet("/reports/attendance", AttendanceReport).RequireAuthorization("permission:reports.read");
        api.MapGet("/reports/crm", CrmReport).RequireAuthorization("permission:reports.read");
        api.MapGet("/reports/visits", VisitReport).RequireAuthorization("permission:reports.read");
        api.MapGet("/reports/performance", PerformanceReport).RequireAuthorization("permission:reports.read");
        api.MapGet("/reports/territories", TerritoryReport).RequireAuthorization("permission:reports.read");

        api.MapGet("/exports/attendance.csv", ExportAttendance).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/employees.csv", ExportEmployees).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/crm-leads.csv", ExportLeads).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/visits.csv", ExportVisits).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/expenses.csv", ExportExpenses).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/attendance.xlsx", ExportAttendance).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/employees.xlsx", ExportEmployees).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/crm-leads.xlsx", ExportLeads).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/visits.xlsx", ExportVisits).RequireAuthorization("permission:reports.export");
        api.MapGet("/exports/expenses.xlsx", ExportExpenses).RequireAuthorization("permission:reports.export");
        return app;
    }

    private static (DateOnly From, DateOnly To)? ResolveRange(DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end || end.DayNumber - start.DayNumber > 365) return null;
        return (start, end);
    }

    private static DateTimeOffset StartUtc(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static DateTimeOffset EndExclusiveUtc(DateOnly date) =>
        new(date.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static Task<BranchAccessScope> ResolveBranchScope(
        AppDbContext db, ICurrentActor actor, HttpContext http, Guid tenantId, Guid? requestedBranchId, CancellationToken ct) =>
        BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, requestedBranchId, ct);

    private static IResult InvalidRange() =>
        Results.BadRequest(new ApiError("invalid_date_range", "Date range must be valid and cannot exceed 366 calendar days.", null));

    private static async Task<IResult> Overview(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var (start, end) = range.Value;
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;

        var employees = db.Employees.AsNoTracking().Where(x => x.TenantId == tenantId && x.Status == EmploymentStatus.Active);
        if (branchScope.AllowedBranchIds is not null) employees = employees.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var employeeCount = await employees.CountAsync(ct);

        var attendance = db.AttendanceRecords.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.OccurredAt >= StartUtc(start) && x.OccurredAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null) attendance = attendance.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var attendanceEvents = await attendance.CountAsync(ct);
        var attendanceReview = await attendance.CountAsync(x => x.Status == AttendanceStatus.PendingReview, ct);

        var leads = db.Leads.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.CreatedAt >= StartUtc(start) && x.CreatedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null) leads = leads.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var leadCounts = await leads.GroupBy(x => x.Status).Select(g => new { status = g.Key.ToString(), count = g.Count() }).ToListAsync(ct);

        var visits = db.Visits.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.PlannedAt >= StartUtc(start) && x.PlannedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null)
            visits = from visit in visits
                     join employee in db.Employees.AsNoTracking() on new { visit.TenantId, visit.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                     where branchScope.AllowedBranchIds.Contains(employee.BranchId)
                     select visit;
        var visitCounts = await visits.GroupBy(x => x.State).Select(g => new { status = g.Key.ToString(), count = g.Count() }).ToListAsync(ct);

        var expenses = db.ExpenseClaims.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.CreatedAt >= StartUtc(start) && x.CreatedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null)
            expenses = from expense in expenses
                       join employee in db.Employees.AsNoTracking() on new { expense.TenantId, expense.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                       where branchScope.AllowedBranchIds.Contains(employee.BranchId)
                       select expense;
        var pendingExpenses = await expenses.CountAsync(x => x.State == WorkflowState.Submitted, ct);

        return Results.Ok(new
        {
            period = new { from = start, to = end },
            branchId,
            activeEmployees = employeeCount,
            attendanceEvents,
            attendanceAwaitingReview = attendanceReview,
            leads = leadCounts,
            visits = visitCounts,
            expensesAwaitingReview = pendingExpenses
        });
    }

    private static async Task<IResult> AttendanceReport(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var query = db.AttendanceRecords.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.OccurredAt >= StartUtc(start) && x.OccurredAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var totals = await query.GroupBy(x => new { x.EventType, x.Status })
            .Select(g => new { eventType = g.Key.EventType.ToString(), status = g.Key.Status.ToString(), count = g.Count() })
            .OrderBy(x => x.eventType).ThenBy(x => x.status).ToListAsync(ct);
        var daily = await query.GroupBy(x => x.OccurredAt.Date)
            .Select(g => new { date = g.Key, total = g.Count(), accepted = g.Count(x => x.Status == AttendanceStatus.Accepted),
                pendingReview = g.Count(x => x.Status == AttendanceStatus.PendingReview), rejected = g.Count(x => x.Status == AttendanceStatus.Rejected) })
            .OrderBy(x => x.date).ToListAsync(ct);
        return Results.Ok(new { period = new { from = start, to = end }, branchId, totals, daily });
    }

    private static async Task<IResult> CrmReport(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var query = db.Leads.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.CreatedAt >= StartUtc(start) && x.CreatedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var statuses = await query.GroupBy(x => x.Status)
            .Select(g => new { status = g.Key.ToString(), count = g.Count() })
            .OrderBy(x => x.status).ToListAsync(ct);
        var sources = await query.GroupBy(x => x.Source)
            .Select(g => new { source = g.Key, count = g.Count() })
            .OrderByDescending(x => x.count).Take(20).ToListAsync(ct);
        var consented = await query.CountAsync(x => x.MarketingConsent, ct);
        return Results.Ok(new { period = new { from = start, to = end }, branchId, total = statuses.Sum(x => x.count), consented, statuses, sources });
    }

    private static async Task<IResult> VisitReport(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var query = db.Visits.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.PlannedAt >= StartUtc(start) && x.PlannedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null)
            query = from visit in query
                    join employee in db.Employees.AsNoTracking() on new { visit.TenantId, visit.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                    where branchScope.AllowedBranchIds.Contains(employee.BranchId)
                    select visit;
        var statuses = await query.GroupBy(x => x.State)
            .Select(g => new { status = g.Key.ToString(), count = g.Count() })
            .OrderBy(x => x.status).ToListAsync(ct);
        return Results.Ok(new { period = new { from = start, to = end }, branchId, total = statuses.Sum(x => x.count), statuses });
    }


    private static async Task<IResult> PerformanceReport(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var now = DateTimeOffset.UtcNow;
        var tasks = db.TaskAssignments.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.CreatedAt >= StartUtc(start) && x.CreatedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null)
            tasks = tasks.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));

        var assigned = await tasks.CountAsync(ct);
        var completed = await tasks.CountAsync(x => x.Status == WorkItemStatus.Completed, ct);
        var inProgress = await tasks.CountAsync(x => x.Status == WorkItemStatus.InProgress, ct);
        var accepted = await tasks.CountAsync(x => x.Status == WorkItemStatus.Accepted, ct);
        var cancelled = await tasks.CountAsync(x => x.Status == WorkItemStatus.Cancelled, ct);
        var overdue = await tasks.CountAsync(x => x.DueAt != null && x.DueAt < now &&
            x.Status != WorkItemStatus.Completed && x.Status != WorkItemStatus.Cancelled, ct);
        var completionRate = assigned == 0 ? 0m : Math.Round((decimal)completed * 100m / assigned, 2);

        var employeePerformance = await (from task in tasks
            join employee in db.Employees.AsNoTracking()
                on new { task.TenantId, task.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
            group task by new { employee.Id, employee.EmployeeCode, employee.FirstName, employee.LastName } into groupTasks
            let total = groupTasks.Count()
            let done = groupTasks.Count(x => x.Status == WorkItemStatus.Completed)
            orderby done descending, total descending
            select new
            {
                employeeId = groupTasks.Key.Id,
                employeeCode = groupTasks.Key.EmployeeCode,
                employeeName = groupTasks.Key.FirstName + " " + groupTasks.Key.LastName,
                assigned = total,
                completed = done,
                inProgress = groupTasks.Count(x => x.Status == WorkItemStatus.InProgress),
                overdue = groupTasks.Count(x => x.DueAt != null && x.DueAt < now &&
                    x.Status != WorkItemStatus.Completed && x.Status != WorkItemStatus.Cancelled),
                completionRate = total == 0 ? 0m : Math.Round((decimal)done * 100m / total, 2)
            }).Take(100).ToListAsync(ct);

        var completedTasks = db.TaskAssignments.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.CompletedAt != null && x.CompletedAt >= StartUtc(start) && x.CompletedAt < EndExclusiveUtc(end));
        if (branchScope.AllowedBranchIds is not null)
            completedTasks = completedTasks.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var daily = await completedTasks.GroupBy(x => x.CompletedAt!.Value.Date)
            .Select(group => new { date = group.Key, completed = group.Count() })
            .OrderBy(x => x.date).ToListAsync(ct);

        return Results.Ok(new
        {
            generatedAt = now,
            period = new { from = start, to = end },
            branchId,
            totals = new { assigned, accepted, inProgress, completed, cancelled, overdue, completionRate },
            employees = employeePerformance,
            daily
        });
    }


    private static async Task<IResult> TerritoryReport(AppDbContext db, ICurrentActor actor, DateOnly? from,
        DateOnly? to, Guid? branchId, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var routes = db.RoutePlans.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.PlannedDate >= start && x.PlannedDate <= end);
        if (branchScope.AllowedBranchIds is not null)
            routes = routes.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));

        var totalRoutes = await routes.CountAsync(ct);
        var publishedRoutes = await routes.CountAsync(x => x.Status == RoutePlanStatus.Published, ct);
        var inProgressRoutes = await routes.CountAsync(x => x.Status == RoutePlanStatus.InProgress, ct);
        var completedRoutes = await routes.CountAsync(x => x.Status == RoutePlanStatus.Completed, ct);
        var cancelledRoutes = await routes.CountAsync(x => x.Status == RoutePlanStatus.Cancelled, ct);

        var routeGroups = await routes.GroupBy(x => x.TerritoryId)
            .Select(group => new
            {
                territoryId = group.Key,
                routes = group.Count(),
                completedRoutes = group.Count(x => x.Status == RoutePlanStatus.Completed)
            }).ToListAsync(ct);
        var territoryIds = routeGroups.Where(x => x.territoryId.HasValue)
            .Select(x => x.territoryId!.Value).ToArray();
        var territoryNames = territoryIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.Territories.AsNoTracking()
                .Where(x => x.TenantId == tenantId && territoryIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var stopGroups = await (from stop in db.RouteStops.AsNoTracking()
            join route in routes on new { stop.TenantId, RoutePlanId = stop.RoutePlanId }
                equals new { route.TenantId, RoutePlanId = route.Id }
            group stop by route.TerritoryId into groupStops
            select new
            {
                territoryId = groupStops.Key,
                stops = groupStops.Count(),
                completedStops = groupStops.Count(x => x.Status == RouteStopStatus.Completed),
                skippedStops = groupStops.Count(x => x.Status == RouteStopStatus.Skipped)
            }).ToListAsync(ct);

        // Keep null territory IDs as the explicit Unassigned bucket, not in an
        // invisible aggregate that contributes to totals but has no displayed row.
        var stopsByTerritory = stopGroups
            .Where(x => x.territoryId.HasValue)
            .ToDictionary(x => x.territoryId!.Value, x => x);
        var unassignedStops = stopGroups.FirstOrDefault(x => x.territoryId is null);
        var territories = routeGroups.Select(group =>
        {
            var stopGroup = group.territoryId is Guid territoryId
                ? stopsByTerritory.GetValueOrDefault(territoryId)
                : unassignedStops;
            var totalStops = stopGroup?.stops ?? 0;
            var completedStops = stopGroup?.completedStops ?? 0;
            return new
            {
                territoryId = group.territoryId,
                territoryName = group.territoryId is Guid id && territoryNames.TryGetValue(id, out var name)
                    ? name : "Unassigned",
                routes = group.routes,
                completedRoutes = group.completedRoutes,
                stops = totalStops,
                completedStops,
                skippedStops = stopGroup?.skippedStops ?? 0,
                completionRate = totalStops == 0 ? 0m : Math.Round((decimal)completedStops * 100m / totalStops, 2)
            };
        }).OrderByDescending(x => x.completedStops).ThenBy(x => x.territoryName).Take(100).ToList();

        var totalStopsAll = stopGroups.Sum(x => x.stops);
        var completedStopsAll = stopGroups.Sum(x => x.completedStops);
        var skippedStopsAll = stopGroups.Sum(x => x.skippedStops);
        var daily = await routes.GroupBy(x => x.PlannedDate)
            .Select(group => new { date = group.Key, routes = group.Count() })
            .OrderBy(x => x.date).ToListAsync(ct);

        return Results.Ok(new
        {
            generatedAt = DateTimeOffset.UtcNow,
            period = new { from = start, to = end },
            branchId,
            totals = new
            {
                routes = totalRoutes, publishedRoutes, inProgressRoutes, completedRoutes, cancelledRoutes,
                stops = totalStopsAll, completedStops = completedStopsAll, skippedStops = skippedStopsAll,
                pendingStops = totalStopsAll - completedStopsAll - skippedStopsAll,
                completionRate = totalStopsAll == 0 ? 0m : Math.Round((decimal)completedStopsAll * 100m / totalStopsAll, 2)
            },
            territories,
            daily
        });
    }

    private static async Task<IResult> ExportAttendance(AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var rows = await (from record in db.AttendanceRecords.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { record.TenantId, record.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          join branch in db.Branches.AsNoTracking() on new { record.TenantId, record.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where record.TenantId == tenantId && record.OccurredAt >= StartUtc(start) && record.OccurredAt < EndExclusiveUtc(end)
                                && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(record.BranchId))
                          orderby record.OccurredAt
                          select new object?[] { record.OccurredAt, employee.EmployeeCode, employee.FirstName + " " + employee.LastName,
                              branch.Code, record.EventType.ToString(), record.Source.ToString(), record.Status.ToString(), record.ReviewReason })
            .Take(MaxExportRows + 1).ToListAsync(ct);
        return await CompleteExport(rows, new[] { "occurredAtUtc", "employeeCode", "employeeName", "branchCode", "eventType", "source", "status", "reviewReason" },
            "attendance", start, end, tenantId, actor.UserId.Value, audit, http, ct);
    }

    private static async Task<IResult> ExportEmployees(AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var rows = await (from employee in db.Employees.AsNoTracking()
                          join branch in db.Branches.AsNoTracking() on new { employee.TenantId, employee.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where employee.TenantId == tenantId && employee.CreatedAt >= StartUtc(start) && employee.CreatedAt < EndExclusiveUtc(end)
                                && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby employee.CreatedAt
                          select new object?[] { employee.EmployeeCode, employee.FirstName + " " + employee.LastName,
                              branch.Code, employee.Status.ToString(), employee.JoiningDate, employee.CreatedAt })
            .Take(MaxExportRows + 1).ToListAsync(ct);
        return await CompleteExport(rows, new[] { "employeeCode", "employeeName", "branchCode", "employmentStatus", "joiningDate", "createdAtUtc" },
            "employees", start, end, tenantId, actor.UserId.Value, audit, http, ct);
    }

    private static async Task<IResult> ExportLeads(AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var rows = await (from lead in db.Leads.AsNoTracking()
                          join branch in db.Branches.AsNoTracking() on new { lead.TenantId, lead.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where lead.TenantId == tenantId && lead.CreatedAt >= StartUtc(start) && lead.CreatedAt < EndExclusiveUtc(end)
                                && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(lead.BranchId))
                          orderby lead.CreatedAt
                          select new object?[] { lead.CompanyName, lead.ContactName, branch.Code, lead.Source, lead.Status.ToString(),
                              lead.MarketingConsent, lead.CreatedAt })
            .Take(MaxExportRows + 1).ToListAsync(ct);
        return await CompleteExport(rows, new[] { "companyName", "contactName", "branchCode", "source", "status", "marketingConsent", "createdAtUtc" },
            "crm-leads", start, end, tenantId, actor.UserId.Value, audit, http, ct);
    }

    private static async Task<IResult> ExportVisits(AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var rows = await (from visit in db.Visits.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { visit.TenantId, visit.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where visit.TenantId == tenantId && visit.PlannedAt >= StartUtc(start) && visit.PlannedAt < EndExclusiveUtc(end)
                                && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby visit.PlannedAt
                          select new object?[] { employee.EmployeeCode, employee.FirstName + " " + employee.LastName,
                              visit.Title, visit.State.ToString(), visit.PlannedAt })
            .Take(MaxExportRows + 1).ToListAsync(ct);
        return await CompleteExport(rows, new[] { "employeeCode", "employeeName", "visitTitle", "status", "plannedAtUtc" },
            "visits", start, end, tenantId, actor.UserId.Value, audit, http, ct);
    }

    private static async Task<IResult> ExportExpenses(AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var range = ResolveRange(from, to);
        if (range is null) return InvalidRange();
        var tenantId = actor.TenantId.Value;
        var branchScope = await ResolveBranchScope(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        branchId = branchScope.SelectedBranchId;
        var (start, end) = range.Value;
        var rows = await (from expense in db.ExpenseClaims.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { expense.TenantId, expense.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where expense.TenantId == tenantId && expense.CreatedAt >= StartUtc(start) && expense.CreatedAt < EndExclusiveUtc(end)
                                && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby expense.CreatedAt
                          select new object?[] { employee.EmployeeCode, employee.FirstName + " " + employee.LastName,
                              expense.Amount, expense.Currency, expense.Description, expense.State.ToString(), expense.CreatedAt, expense.ReviewedAt })
            .Take(MaxExportRows + 1).ToListAsync(ct);
        return await CompleteExport(rows, new[] { "employeeCode", "employeeName", "amount", "currency", "description", "status", "createdAtUtc", "reviewedAtUtc" },
            "expenses", start, end, tenantId, actor.UserId.Value, audit, http, ct);
    }

    private static async Task<IResult> CompleteExport(List<object?[]> rows, string[] headers, string reportName,
        DateOnly from, DateOnly to, Guid tenantId, Guid userId, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (rows.Count > MaxExportRows)
            return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Export row limit exceeded", detail: $"Narrow the date range; CSV and XLSX exports are limited to {MaxExportRows:N0} rows.");
        var isXlsx = http.Request.Path.Value?.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) == true;
        var file = isXlsx
            ? XlsxExportFormatter.Format(reportName, headers, rows)
            : CsvExportFormatter.Format(headers, rows);
        var extension = isXlsx ? "xlsx" : "csv";
        var contentType = isXlsx
            ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            : "text/csv; charset=utf-8";
        await audit.WriteAsync(tenantId, userId, isXlsx ? "report.xlsx.exported" : "report.csv.exported",
            isXlsx ? "xlsx_export" : "csv_export",
            $"{reportName}:{from:yyyy-MM-dd}:{to:yyyy-MM-dd}:{rows.Count}", http.TraceIdentifier, ct);
        return Results.File(file, contentType, $"{reportName}-{from:yyyyMMdd}-{to:yyyyMMdd}.{extension}");
    }
}

public static class CsvExportFormatter
{
    public static byte[] Format(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        var builder = new StringBuilder();
        AppendRow(builder, headers.Cast<object?>());
        foreach (var row in rows) AppendRow(builder, row);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return encoding.GetPreamble().Concat(encoding.GetBytes(builder.ToString())).ToArray();
    }

    private static void AppendRow(StringBuilder builder, IEnumerable<object?> values)
    {
        var first = true;
        foreach (var value in values)
        {
            if (!first) builder.Append(',');
            first = false;
            var text = value switch
            {
                null => "",
                DateTimeOffset timestamp => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                decimal number => number.ToString(CultureInfo.InvariantCulture),
                double number => number.ToString("G17", CultureInfo.InvariantCulture),
                float number => number.ToString("G9", CultureInfo.InvariantCulture),
                bool boolean => boolean ? "true" : "false",
                IFormattable formatted => formatted.ToString(null, CultureInfo.InvariantCulture) ?? "",
                _ => value.ToString() ?? ""
            };
            if (value is string && IsFormulaLike(text)) text = "'" + text;
            if (text.Contains('"') || text.Contains(',') || text.Contains('\r') || text.Contains('\n'))
                text = "\"" + text.Replace("\"", "\"\"") + "\"";
            builder.Append(text);
        }
        builder.Append("\r\n");
    }

    private static bool IsFormulaLike(string value)
    {
        var first = value.TrimStart(' ', '\t', '\r', '\n');
        return first.Length > 0 && first[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n';
    }
}
