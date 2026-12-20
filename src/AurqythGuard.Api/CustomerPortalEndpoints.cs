using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Customers;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CustomerContactUpdateRequest(string FullName, string? Email, string? Phone);
public sealed record CustomerVisitResponseRequest(string Message);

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
        portal.MapPost("/visits/{visitId:guid}/reject", (Guid visitId, CustomerVisitResponseRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct) =>
            RecordVisitResponse(visitId, request, CustomerVisitResponseType.Rejection, db, actor, audit, http, ct));
        portal.MapPost("/visits/{visitId:guid}/feedback", (Guid visitId, CustomerVisitResponseRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct) =>
            RecordVisitResponse(visitId, request, CustomerVisitResponseType.Feedback, db, actor, audit, http, ct));
        portal.MapPost("/visits/{visitId:guid}/report", (Guid visitId, CustomerVisitResponseRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct) =>
            RecordVisitResponse(visitId, request, CustomerVisitResponseType.Report, db, actor, audit, http, ct));
        portal.MapGet("/visits/{visitId:guid}/responses", ListVisitResponses);
        return app;
    }

    private static async Task<IResult> GetProfile(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var customer = await db.Customers.AsNoTracking().Where(x => x.Id == customerId && x.TenantId == tenantId && x.Status == CustomerStatus.Active)
            .Select(x => new { id=x.Id, customerCode=x.CustomerCode, fullName=x.FullName, email=x.Email, phone=x.Phone,
                branchId=x.BranchId, emailVerifiedAt=x.EmailVerifiedAt, phoneVerifiedAt=x.PhoneVerifiedAt })
            .FirstOrDefaultAsync(ct);
        return customer is null ? Results.NotFound() : Results.Ok(customer);
    }

    private static async Task<IResult> UpdateContact(CustomerContactUpdateRequest request, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var customer = await db.Customers.FirstOrDefaultAsync(x => x.Id==customerId && x.TenantId==tenantId && x.Status==CustomerStatus.Active, ct);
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
        var branch = await (from customer in db.Customers.AsNoTracking()
            join item in db.Branches.AsNoTracking() on new { customer.TenantId, customer.BranchId } equals new { item.TenantId, BranchId=item.Id }
            where customer.Id==customerId && customer.TenantId==tenantId && customer.Status==CustomerStatus.Active && item.IsActive
            select new { id=item.Id, name=item.Name, code=item.Code, timeZoneId=item.TimeZoneId }).FirstOrDefaultAsync(ct);
        return branch is null ? Results.NotFound() : Results.Ok(new { items=new[] { branch } });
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
        var responses = await db.CustomerVisitResponses.CountAsync(x => x.TenantId==tenantId && x.CustomerId==customerId, ct);
        return Results.Ok(new { totalVisits=total, upcomingVisits=upcoming, completedVisits=completed, registeredLocations=1, submittedResponses=responses });
    }

    private static async Task<IResult> RecordVisitResponse(Guid visitId, CustomerVisitResponseRequest request, CustomerVisitResponseType type,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Trim().Length is < 3 or > 2000)
            return Results.BadRequest(new { code="invalid_response", message="A response between 3 and 2000 characters is required." });
        var visit = await db.Visits.FirstOrDefaultAsync(x => x.Id==visitId && x.TenantId==tenantId && x.CustomerId==customerId, ct);
        if (visit is null) return Results.NotFound();
        var response = new CustomerVisitResponse(tenantId, customerId, visitId, type, request.Message);
        db.CustomerVisitResponses.Add(response);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(tenantId, null, "CustomerVisit"+type+"Submitted", "CustomerVisit", visitId.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/v1/customer/visits/{visitId}/responses", new { id=response.Id, visitId, type=type.ToString(), message=response.Message, createdAt=response.CreatedAt });
    }

    private static async Task<IResult> ListVisitResponses(Guid visitId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.CustomerId is not Guid customerId) return Results.Forbid();
        var exists = await db.Visits.AnyAsync(x => x.Id==visitId && x.TenantId==tenantId && x.CustomerId==customerId, ct);
        if (!exists) return Results.NotFound();
        var items = await db.CustomerVisitResponses.AsNoTracking().Where(x => x.TenantId==tenantId && x.CustomerId==customerId && x.VisitId==visitId)
            .OrderByDescending(x => x.CreatedAt).Select(x => new { id=x.Id, type=x.Type.ToString(), message=x.Message, createdAt=x.CreatedAt }).ToListAsync(ct);
        return Results.Ok(new { items });
    }
}
