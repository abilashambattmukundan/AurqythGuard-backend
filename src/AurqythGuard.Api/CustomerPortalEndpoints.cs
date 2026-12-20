using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Customers;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class CustomerPortalEndpoints
{
    public static IEndpointRouteBuilder MapCustomerPortalEndpoints(this IEndpointRouteBuilder app)
    {
        var portal = app.MapGroup("/api/v1/customer")
            .RequireAuthorization("customer-portal");
        portal.MapGet("/profile", GetProfile);
        portal.MapGet("/visits", GetVisits);
        portal.MapGet("/locations", GetLocations);
        portal.MapGet("/summary", GetSummary);
        return app;
    }

    private static async Task<IResult> GetProfile(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId)
            return Results.Forbid();
        var customer = await db.Customers.AsNoTracking()
            .Where(x => x.Id == customerId && x.TenantId == tenantId && x.Status == CustomerStatus.Active)
            .Select(x => new
            {
                id = x.Id, customerCode = x.CustomerCode, fullName = x.FullName,
                email = x.Email, phone = x.Phone, branchId = x.BranchId,
                emailVerifiedAt = x.EmailVerifiedAt, phoneVerifiedAt = x.PhoneVerifiedAt
            }).FirstOrDefaultAsync(ct);
        return customer is null ? Results.NotFound() : Results.Ok(customer);
    }

    private static async Task<IResult> GetVisits(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId)
            return Results.Forbid();
        var active = await db.Customers.AnyAsync(x => x.Id == customerId &&
            x.TenantId == tenantId && x.Status == CustomerStatus.Active, ct);
        if (!active) return Results.NotFound();
        var visits = await db.Visits.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.CustomerId == customerId)
            .OrderByDescending(x => x.PlannedAt)
            .Select(x => new { id = x.Id, title = x.Title, plannedAt = x.PlannedAt, state = x.State.ToString() })
            .ToListAsync(ct);
        return Results.Ok(new { items = visits });
    }

    private static async Task<IResult> GetLocations(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId)
            return Results.Forbid();
        var customer = await db.Customers.AsNoTracking().Where(x => x.Id == customerId &&
            x.TenantId == tenantId && x.Status == CustomerStatus.Active)
            .Select(x => new { branchId = x.BranchId }).FirstOrDefaultAsync(ct);
        if (customer is null) return Results.NotFound();
        // Customer addresses are not yet modelled; expose the assigned branch reference only.
        return Results.Ok(new { items = Array.Empty<object>(), branchId = customer.branchId });
    }

    private static async Task<IResult> GetSummary(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId)
            return Results.Forbid();
        var active = await db.Customers.AnyAsync(x => x.Id == customerId &&
            x.TenantId == tenantId && x.Status == CustomerStatus.Active, ct);
        if (!active) return Results.NotFound();
        var visits = db.Visits.AsNoTracking().Where(x => x.TenantId == tenantId && x.CustomerId == customerId);
        var total = await visits.CountAsync(ct);
        var upcoming = await visits.CountAsync(x => x.PlannedAt >= DateTimeOffset.UtcNow &&
            (x.State == VisitState.Planned || x.State == Domain.Operations.VisitState.Started), ct);
        var completed = await visits.CountAsync(x => x.State == Domain.Operations.VisitState.Completed, ct);
        return Results.Ok(new { totalVisits = total, upcomingVisits = upcoming, completedVisits = completed });
    }
}
