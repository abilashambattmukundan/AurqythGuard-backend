using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Customers;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CustomerContactUpdateRequest(string FullName, string? Email, string? Phone);

public static class CustomerPortalEndpoints
{
    public static IEndpointRouteBuilder MapCustomerPortalEndpoints(this IEndpointRouteBuilder app)
    {
        var portal = app.MapGroup("/api/v1/customer").RequireAuthorization("customer-portal");
        portal.MapGet("/profile", GetProfile);
        portal.MapPatch("/profile/contact", UpdateContact);
        portal.MapGet("/visits", GetVisits);
        portal.MapGet("/locations", GetLocations);
        portal.MapGet("/summary", GetSummary);
        return app;
    }

    private static async Task<IResult> GetProfile(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var customer = await db.Customers.AsNoTracking()
            .Where(x => x.Id == customerId && x.TenantId == tenantId && x.Status == CustomerStatus.Active)
            .Select(x => new { id=x.Id, customerCode=x.CustomerCode, fullName=x.FullName, email=x.Email, phone=x.Phone,
                branchId=x.BranchId, emailVerifiedAt=x.EmailVerifiedAt, phoneVerifiedAt=x.PhoneVerifiedAt })
            .FirstOrDefaultAsync(ct);
        return customer is null ? Results.NotFound() : Results.Ok(customer);
    }

    private static async Task<IResult> UpdateContact(
        CustomerContactUpdateRequest request, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var customer = await db.Customers.FirstOrDefaultAsync(x =>
            x.Id == customerId && x.TenantId == tenantId && x.Status == CustomerStatus.Active, ct);
        if (customer is null) return Results.NotFound();
        try { customer.UpdateContact(request.FullName, request.Email, request.Phone); }
        catch (ArgumentException ex) { return Results.BadRequest(new { code="invalid_customer_contact", message=ex.Message }); }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(tenantId, null, "CustomerContactUpdated", "Customer", customerId.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { id=customer.Id, fullName=customer.FullName, email=customer.Email, phone=customer.Phone,
            emailVerifiedAt=customer.EmailVerifiedAt, phoneVerifiedAt=customer.PhoneVerifiedAt });
    }

    private static async Task<IResult> GetVisits(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var active = await db.Customers.AnyAsync(x => x.Id==customerId && x.TenantId==tenantId && x.Status==CustomerStatus.Active, ct);
        if (!active) return Results.NotFound();
        var visits = await (from visit in db.Visits.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on new { visit.TenantId, visit.EmployeeId } equals new { employee.TenantId, EmployeeId=employee.Id }
            where visit.TenantId==tenantId && visit.CustomerId==customerId
            orderby visit.PlannedAt descending
            select new { id=visit.Id, title=visit.Title, employeeName=(employee.FirstName+" "+employee.LastName).Trim(),
                plannedAt=visit.PlannedAt, state=visit.State.ToString() }).ToListAsync(ct);
        return Results.Ok(new { items=visits });
    }

    private static async Task<IResult> GetLocations(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var customer = await (from item in db.Customers.AsNoTracking()
            join branch in db.Branches.AsNoTracking() on new { item.TenantId, item.BranchId } equals new { branch.TenantId, BranchId=branch.Id }
            where item.Id==customerId && item.TenantId==tenantId && item.Status==CustomerStatus.Active && branch.IsActive
            select new { id=branch.Id, name=branch.Name, code=branch.Code, timeZoneId=branch.TimeZoneId })
            .FirstOrDefaultAsync(ct);
        if (customer is null) return Results.NotFound();
        return Results.Ok(new { items=new[] { customer } });
    }

    private static async Task<IResult> GetSummary(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var active = await db.Customers.AnyAsync(x => x.Id==customerId && x.TenantId==tenantId && x.Status==CustomerStatus.Active, ct);
        if (!active) return Results.NotFound();
        var visits = db.Visits.AsNoTracking().Where(x => x.TenantId==tenantId && x.CustomerId==customerId);
        var total = await visits.CountAsync(ct);
        var upcoming = await visits.CountAsync(x => x.PlannedAt>=DateTimeOffset.UtcNow && (x.State==VisitState.Planned || x.State==VisitState.Started), ct);
        var completed = await visits.CountAsync(x => x.State==VisitState.Completed, ct);
        return Results.Ok(new { totalVisits=total, upcomingVisits=upcoming, completedVisits=completed, registeredLocations=1 });
    }
}