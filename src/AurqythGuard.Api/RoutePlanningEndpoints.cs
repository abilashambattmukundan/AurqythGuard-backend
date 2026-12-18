using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateTerritoryRequest(Guid BranchId, string Name, string Code, string? Description);
public sealed record CreateRoutePlanRequest(Guid BranchId, Guid EmployeeId, Guid? TerritoryId, string Name, DateOnly PlannedDate);
public sealed record CreateRouteStopRequest(int Sequence, string Title, string Address, double Latitude,
    double Longitude, Guid? CustomerId, Guid? LeadId, DateTimeOffset? PlannedArrival);
public sealed record RouteActionRequest(string Action);
public sealed record RouteStopActionRequest(string Action);

public static class RoutePlanningEndpoints
{
    public static IEndpointRouteBuilder MapRoutePlanningEndpoints(this IEndpointRouteBuilder app)
    {
        var territories = app.MapGroup("/api/v1/territories").RequireAuthorization();
        territories.MapGet("/", ListTerritories).RequireAuthorization("permission:route.read");
        territories.MapPost("/", CreateTerritory).RequireAuthorization("permission:route.manage");
        territories.MapPost("/{territoryId:guid}/deactivate", DeactivateTerritory).RequireAuthorization("permission:route.manage");

        var routes = app.MapGroup("/api/v1/routes").RequireAuthorization();
        routes.MapGet("/", ListRoutes).RequireAuthorization("permission:route.read");
        routes.MapPost("/", CreateRoute).RequireAuthorization("permission:route.manage");
        routes.MapGet("/{routeId:guid}", GetRoute).RequireAuthorization("permission:route.read");
        routes.MapGet("/{routeId:guid}/stops", ListStops).RequireAuthorization("permission:route.read");
        routes.MapPost("/{routeId:guid}/stops", AddStop).RequireAuthorization("permission:route.manage");
        routes.MapPatch("/{routeId:guid}/state", ChangeRouteState).RequireAuthorization();
        routes.MapPatch("/{routeId:guid}/stops/{stopId:guid}/state", ChangeStopState).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListTerritories(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var items = await (from territory in db.Territories.AsNoTracking()
            join branch in db.Branches.AsNoTracking() on new { territory.TenantId, territory.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
            where territory.TenantId == tenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(territory.BranchId))
            orderby territory.Name
            select new { territory.Id, territory.Name, territory.Code, territory.Description,
                territory.BranchId, branchName = branch.Name, territory.IsActive, territory.CreatedAt })
            .Take(500).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateTerritory(CreateTerritoryRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (!await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == tenantId && x.IsActive, ct))
            return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, request.BranchId, ct)).Allowed)
            return Results.NotFound();
        try
        {
            var territory = new Territory(tenantId, request.BranchId, request.Name, request.Code, request.Description);
            db.Territories.Add(territory);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId, userId, "route.territory.created", "territory",
                territory.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/territories/{territory.Id}",
                new { territory.Id, territory.Name, territory.Code, territory.BranchId, territory.IsActive });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (DbUpdateException) { return Results.Conflict(new { code = "territory_code_exists", message = "Territory code already exists for this tenant." }); }
    }

    private static async Task<IResult> DeactivateTerritory(Guid territoryId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var territory = await db.Territories.FirstOrDefaultAsync(x => x.Id == territoryId && x.TenantId == tenantId, ct);
        if (territory is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, territory.BranchId, ct)).Allowed) return Results.NotFound();
        territory.Deactivate();
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(tenantId, userId, "route.territory.deactivated", "territory",
            territory.Id.ToString(), http.TraceIdentifier, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ListRoutes(AppDbContext db, ICurrentActor actor, HttpContext http, Guid? employeeId,
        DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        if (from is not null && to is not null && to < from) return Results.BadRequest(new { code = "invalid_date_range" });
        var query = db.RoutePlans.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId);
        if (from is not null) query = query.Where(x => x.PlannedDate >= from);
        if (to is not null) query = query.Where(x => x.PlannedDate <= to);
        var items = await query.OrderBy(x => x.PlannedDate).ThenBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.BranchId, x.EmployeeId, x.TerritoryId, x.PlannedDate,
                status = x.Status.ToString(), x.PublishedAt, x.StartedAt, x.CompletedAt, x.CreatedAt })
            .Take(500).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateRoute(CreateRoutePlanRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, request.BranchId, ct)).Allowed)
            return Results.NotFound();
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == request.EmployeeId && x.TenantId == tenantId && x.BranchId == request.BranchId &&
            x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.NotFound();
        if (request.TerritoryId is Guid territoryId &&
            !await db.Territories.AnyAsync(x => x.Id == territoryId && x.TenantId == tenantId &&
                x.BranchId == request.BranchId && x.IsActive, ct)) return Results.NotFound();
        try
        {
            var route = new RoutePlan(tenantId, request.BranchId, employee.Id, request.TerritoryId,
                request.Name, request.PlannedDate);
            db.RoutePlans.Add(route);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId, userId, "route.created", "route_plan",
                route.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/routes/{route.Id}",
                new { route.Id, route.Name, route.BranchId, route.EmployeeId, route.TerritoryId,
                    route.PlannedDate, status = route.Status.ToString() });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
    }

    private static async Task<IResult> GetRoute(Guid routeId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var route = await db.RoutePlans.AsNoTracking().Where(x => x.Id == routeId && x.TenantId == tenantId)
            .Select(x => new { x.Id, x.Name, x.BranchId, x.EmployeeId, x.TerritoryId, x.PlannedDate,
                status = x.Status.ToString(), x.PublishedAt, x.StartedAt, x.CompletedAt, x.CreatedAt })
            .FirstOrDefaultAsync(ct);
        if (route is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, route.BranchId, ct)).Allowed) return Results.NotFound();
        return Results.Ok(route);
    }

    private static async Task<IResult> ListStops(Guid routeId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var route = await db.RoutePlans.AsNoTracking().FirstOrDefaultAsync(x => x.Id == routeId && x.TenantId == tenantId, ct);
        if (route is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, route.BranchId, ct)).Allowed) return Results.NotFound();
        var items = await db.RouteStops.AsNoTracking().Where(x => x.TenantId == tenantId && x.RoutePlanId == routeId)
            .OrderBy(x => x.Sequence).Select(x => new { x.Id, x.Sequence, x.Title, x.Address, x.Latitude,
                x.Longitude, x.CustomerId, x.LeadId, x.PlannedArrival, x.ArrivedAt, x.CompletedAt,
                status = x.Status.ToString() }).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> AddStop(Guid routeId, CreateRouteStopRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var route = await db.RoutePlans.FirstOrDefaultAsync(x => x.Id == routeId && x.TenantId == tenantId, ct);
        if (route is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, route.BranchId, ct)).Allowed) return Results.NotFound();
        if (route.Status != RoutePlanStatus.Draft) return Results.Conflict(new { code = "route_locked", message = "Stops can only be added to draft routes." });
        if (await db.RouteStops.AnyAsync(x => x.TenantId == tenantId && x.RoutePlanId == routeId && x.Sequence == request.Sequence, ct))
            return Results.Conflict(new { code = "sequence_exists", message = "A stop already uses this sequence number." });
        if (request.CustomerId is Guid customerId &&
            !await db.Customers.AnyAsync(x => x.Id == customerId && x.TenantId == tenantId && x.BranchId == route.BranchId && x.Status == AurqythGuard.Domain.Customers.CustomerStatus.Active, ct))
            return Results.NotFound();
        if (request.LeadId is Guid leadId &&
            !await db.Leads.AnyAsync(x => x.Id == leadId && x.TenantId == tenantId && x.BranchId == route.BranchId, ct))
            return Results.NotFound();
        try
        {
            var stop = new RouteStop(tenantId, routeId, request.Sequence, request.Title, request.Address,
                request.Latitude, request.Longitude, request.CustomerId, request.LeadId, request.PlannedArrival);
            db.RouteStops.Add(stop);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId, userId, "route.stop.created", "route_stop",
                stop.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/routes/{routeId}/stops/{stop.Id}",
                new { stop.Id, stop.Sequence, stop.Title, status = stop.Status.ToString() });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (DbUpdateException) { return Results.Conflict(new { code = "route_stop_conflict", message = "Route stop could not be saved because of a conflicting record." }); }
    }

    private static async Task<IResult> ChangeRouteState(Guid routeId, RouteActionRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Action)) return Results.BadRequest(new { code = "invalid_action" });
        var route = await db.RoutePlans.FirstOrDefaultAsync(x => x.Id == routeId && x.TenantId == tenantId, ct);
        if (route is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, route.BranchId, ct)).Allowed) return Results.NotFound();
        if (actor.EmployeeId != route.EmployeeId && !http.User.HasClaim("permission", "route.manage"))
            return Results.Forbid();
        try
        {
            switch (request.Action.Trim().ToLowerInvariant())
            {
                case "publish":
                    if (!http.User.HasClaim("permission", "route.manage")) return Results.Forbid();
                    if (!await db.RouteStops.AnyAsync(x => x.TenantId == tenantId && x.RoutePlanId == routeId, ct))
                        return Results.Conflict(new { code = "empty_route", message = "Add at least one stop before publishing." });
                    route.Publish(DateTimeOffset.UtcNow); break;
                case "start": route.Start(DateTimeOffset.UtcNow); break;
                case "complete":
                    var unfinished = await db.RouteStops.AnyAsync(x => x.TenantId == tenantId && x.RoutePlanId == routeId &&
                        x.Status != RouteStopStatus.Completed && x.Status != RouteStopStatus.Skipped, ct);
                    if (unfinished) return Results.Conflict(new { code = "stops_remaining", message = "Complete or skip every stop before completing the route." });
                    route.Complete(DateTimeOffset.UtcNow); break;
                case "cancel":
                    if (!http.User.HasClaim("permission", "route.manage")) return Results.Forbid();
                    route.Cancel(); break;
                default: return Results.BadRequest(new { code = "invalid_action", message = "Action must be publish, start, complete or cancel." });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
        await audit.WriteAsync(tenantId, userId, "route." + request.Action.Trim().ToLowerInvariant(),
            "route_plan", route.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { route.Id, status = route.Status.ToString() });
    }

    private static async Task<IResult> ChangeStopState(Guid routeId, Guid stopId, RouteStopActionRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Action)) return Results.BadRequest(new { code = "invalid_action" });
        var route = await db.RoutePlans.FirstOrDefaultAsync(x => x.Id == routeId && x.TenantId == tenantId, ct);
        if (route is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, route.BranchId, ct)).Allowed) return Results.NotFound();
        if (route.Status != RoutePlanStatus.InProgress) return Results.Conflict(new { code = "route_not_started" });
        if (actor.EmployeeId != route.EmployeeId && !http.User.HasClaim("permission", "route.manage")) return Results.Forbid();
        var stop = await db.RouteStops.FirstOrDefaultAsync(x => x.Id == stopId && x.RoutePlanId == routeId && x.TenantId == tenantId, ct);
        if (stop is null) return Results.NotFound();
        try
        {
            switch (request.Action.Trim().ToLowerInvariant())
            {
                case "arrive": stop.Arrive(DateTimeOffset.UtcNow); break;
                case "complete": stop.Complete(DateTimeOffset.UtcNow); break;
                case "skip":
                    if (!http.User.HasClaim("permission", "route.manage")) return Results.Forbid();
                    stop.Skip(); break;
                default: return Results.BadRequest(new { code = "invalid_action", message = "Action must be arrive, complete or skip." });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
        await audit.WriteAsync(tenantId, userId, "route.stop." + request.Action.Trim().ToLowerInvariant(),
            "route_stop", stop.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { stop.Id, status = stop.Status.ToString(), stop.ArrivedAt, stop.CompletedAt });
    }
}
