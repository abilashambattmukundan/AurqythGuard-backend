using System.Security.Claims;
using System.Text.Json;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class TenantSubscriptionEndpoints
{
    public static IEndpointRouteBuilder MapTenantSubscriptionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/subscription/me", GetMySubscription).RequireAuthorization();
        var platform = app.MapGroup("/api/v1/platform").RequireAuthorization("platform-admin");
        platform.MapGet("/subscription-plans", ListPlans);
        platform.MapPost("/subscription-plans", CreatePlan);
        platform.MapPatch("/subscription-plans/{planId:guid}", UpdatePlan);
        platform.MapGet("/tenants", ListTenants);
        platform.MapGet("/tenants/{tenantId:guid}", GetTenant);
        platform.MapPost("/tenants/{tenantId:guid}/subscription", CreateSubscription);
        platform.MapPatch("/tenants/{tenantId:guid}/subscription", UpdateSubscription);
        platform.MapGet("/audit", ListAudit);
        return app;
    }

    private static async Task<IResult> GetMySubscription(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var subscription = await db.TenantSubscriptions.AsNoTracking().Where(x => x.TenantId == actor.TenantId)
            .Join(db.SubscriptionPlans.AsNoTracking(), s => s.PlanId, p => p.Id, (s, p) => new
            {
                s.Id, s.Status, s.BillingCycle, s.StartsAt, s.CurrentPeriodEndsAt, s.TrialEndsAt,
                s.GracePeriodEndsAt, s.CancelAtPeriodEnd, plan = new
                {
                    p.Code, p.Name, p.Currency, p.MonthlyPrice, p.AnnualPrice,
                    p.MaxEmployees, p.MaxBranches, features = p.FeaturesJson
                }
            }).FirstOrDefaultAsync(ct);
        if (subscription is null) return Results.Problem("No subscription is assigned to this tenant.", statusCode: StatusCodes.Status402PaymentRequired);
        var activeEmployees = await db.Employees.CountAsync(x => x.TenantId == actor.TenantId && x.Status == AurqythGuard.Domain.Employees.EmploymentStatus.Active, ct);
        var activeBranches = await db.Branches.CountAsync(x => x.TenantId == actor.TenantId && x.IsActive, ct);
        return Results.Ok(new { subscription, usage = new { activeEmployees, activeBranches } });
    }

    private static async Task<IResult> ListPlans(AppDbContext db, CancellationToken ct)
    {
        var plans = await db.SubscriptionPlans.AsNoTracking().OrderBy(x => x.MonthlyPrice)
            .Select(x => new { x.Id, x.Code, x.Name, x.Description, x.Currency, x.MonthlyPrice,
                x.AnnualPrice, x.MaxEmployees, x.MaxBranches, x.TrialDays, features = x.FeaturesJson, x.IsActive })
            .ToListAsync(ct);
        return Results.Ok(new { items = plans });
    }

    private static async Task<IResult> CreatePlan(CreateSubscriptionPlanRequest request, AppDbContext db,
        HttpContext http, CancellationToken ct)
    {
        if (!ValidFeatures(request.FeaturesJson)) return Results.BadRequest(new { code = "invalid_features", message = "FeaturesJson must be a JSON object." });
        try
        {
            var plan = new SubscriptionPlan(request.Code, request.Name, request.Description, request.Currency,
                request.MonthlyPrice, request.AnnualPrice, request.MaxEmployees, request.MaxBranches,
                request.TrialDays, request.FeaturesJson);
            if (await db.SubscriptionPlans.AnyAsync(x => x.Code == plan.Code, ct))
                return Results.Conflict(new { code = "plan_code_exists", message = "A plan with this code already exists." });
            db.SubscriptionPlans.Add(plan);
            AddAudit(db, http, "subscription_plan.created", "subscription_plan", plan.Id.ToString(), new { plan.Code });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/platform/subscription-plans/{plan.Id}", new { plan.Id, plan.Code, plan.Name });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
    }

    private static async Task<IResult> UpdatePlan(Guid planId, UpdateSubscriptionPlanRequest request,
        AppDbContext db, HttpContext http, CancellationToken ct)
    {
        var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Id == planId, ct);
        if (plan is null) return Results.NotFound();
        if (!ValidFeatures(request.FeaturesJson)) return Results.BadRequest(new { code = "invalid_features", message = "FeaturesJson must be a JSON object." });
        try
        {
            plan.Update(request.Name, request.Description, request.MonthlyPrice, request.AnnualPrice,
                request.MaxEmployees, request.MaxBranches, request.TrialDays, request.FeaturesJson);
            if (request.IsActive) plan.Activate(); else plan.Deactivate();
            AddAudit(db, http, "subscription_plan.updated", "subscription_plan", plan.Id.ToString(),
                new { plan.Code, plan.IsActive, plan.MaxEmployees, plan.MaxBranches });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { plan.Id, plan.Code, plan.Name, plan.IsActive, plan.MaxEmployees, plan.MaxBranches });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
    }

    private static async Task<IResult> ListTenants(string? search, int? page, int? pageSize,
        AppDbContext db, CancellationToken ct)
    {
        var pageNumber = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 25, 1, 100);
        var query = db.Tenants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.Contains(term) || x.Name.ToUpper().Contains(term));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.Name).Skip((pageNumber - 1) * size).Take(size)
            .Select(x => new
            {
                x.Id, x.Name, x.Code, x.IsActive,
                branchCount = db.Branches.Count(b => b.TenantId == x.Id),
                employeeCount = db.Employees.Count(e => e.TenantId == x.Id),
                subscription = db.TenantSubscriptions.Where(s => s.TenantId == x.Id)
                    .Join(db.SubscriptionPlans, s => s.PlanId, p => p.Id,
                        (s, p) => new { s.Status, s.BillingCycle, s.CurrentPeriodEndsAt, s.TrialEndsAt, planCode = p.Code, planName = p.Name })
                    .FirstOrDefault()
            }).ToListAsync(ct);
        return Results.Ok(new { items, page = pageNumber, pageSize = size, total });
    }

    private static async Task<IResult> GetTenant(Guid tenantId, AppDbContext db, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().Where(x => x.Id == tenantId)
            .Select(x => new { x.Id, x.Name, x.Code, x.IsActive, x.CreatedAt, x.UpdatedAt }).FirstOrDefaultAsync(ct);
        if (tenant is null) return Results.NotFound();
        var branches = await db.Branches.AsNoTracking().Where(x => x.TenantId == tenantId)
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Code, x.TimeZoneId, x.IsActive }).ToListAsync(ct);
        var employees = await db.Employees.AsNoTracking().CountAsync(x => x.TenantId == tenantId, ct);
        var subscription = await db.TenantSubscriptions.AsNoTracking().Where(x => x.TenantId == tenantId)
            .Join(db.SubscriptionPlans.AsNoTracking(), s => s.PlanId, p => p.Id,
                (s, p) => new { s.Id, s.Status, s.BillingCycle, s.StartsAt, s.CurrentPeriodEndsAt,
                    s.TrialEndsAt, s.GracePeriodEndsAt, s.CancelledAt, s.CancelAtPeriodEnd,
                    s.ExternalCustomerReference, s.ExternalSubscriptionReference,
                    plan = new { p.Id, p.Code, p.Name, p.Currency, p.MonthlyPrice, p.AnnualPrice, p.MaxEmployees, p.MaxBranches, features = p.FeaturesJson } })
            .FirstOrDefaultAsync(ct);
        return Results.Ok(new { tenant, branches, employeeCount = employees, subscription });
    }

    private static async Task<IResult> CreateSubscription(Guid tenantId, CreateTenantSubscriptionRequest request,
        AppDbContext db, HttpContext http, CancellationToken ct)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(x => x.Id == tenantId, ct);
        if (tenant is null) return Results.NotFound(new { code = "tenant_not_found" });
        if (await db.TenantSubscriptions.AnyAsync(x => x.TenantId == tenantId, ct))
            return Results.Conflict(new { code = "subscription_exists", message = "This tenant already has a subscription. Update it instead." });
        var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Id == request.PlanId && x.IsActive, ct);
        if (plan is null) return Results.BadRequest(new { code = "invalid_plan", message = "An active subscription plan is required." });
        var now = DateTimeOffset.UtcNow;
        var trialDays = request.StartTrial ? plan.TrialDays : 0;
        var end = trialDays > 0 ? now.AddDays(trialDays) : AddPeriod(now, request.BillingCycle);
        var subscription = new TenantSubscription(tenantId, plan.Id, request.BillingCycle, now, end,
            trialDays > 0 ? end : null);
        db.TenantSubscriptions.Add(subscription);
        AddAudit(db, http, "tenant_subscription.created", "tenant_subscription", subscription.Id.ToString(),
            new { tenantId, plan.Code, request.BillingCycle, trialDays });
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/platform/tenants/{tenantId}/subscription",
            new { subscription.Id, subscription.Status, plan.Code, subscription.BillingCycle, subscription.CurrentPeriodEndsAt, subscription.TrialEndsAt });
    }

    private static async Task<IResult> UpdateSubscription(Guid tenantId, UpdateTenantSubscriptionRequest request,
        AppDbContext db, HttpContext http, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Action)) return Results.BadRequest(new { code = "action_required" });
        var subscription = await db.TenantSubscriptions.FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        if (subscription is null) return Results.NotFound(new { code = "subscription_not_found" });
        try
        {
            switch (request.Action.Trim().ToLowerInvariant())
            {
                case "activate":
                    subscription.Activate(AddPeriod(DateTimeOffset.UtcNow, request.BillingCycle ?? subscription.BillingCycle));
                    break;
                case "past_due":
                    var graceDays = Math.Clamp(request.GraceDays ?? 7, 1, 30);
                    subscription.MarkPastDue(DateTimeOffset.UtcNow.AddDays(graceDays));
                    break;
                case "suspend":
                    subscription.Suspend();
                    break;
                case "cancel":
                    subscription.Cancel(DateTimeOffset.UtcNow, request.CancelAtPeriodEnd);
                    break;
                case "expire":
                    subscription.Expire(DateTimeOffset.UtcNow);
                    break;
                case "change_plan":
                    if (request.PlanId is null) return Results.BadRequest(new { code = "plan_required" });
                    var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Id == request.PlanId && x.IsActive, ct);
                    if (plan is null) return Results.BadRequest(new { code = "invalid_plan" });
                    var cycle = request.BillingCycle ?? subscription.BillingCycle;
                    subscription.ChangePlan(plan.Id, cycle, AddPeriod(DateTimeOffset.UtcNow, cycle));
                    break;
                default:
                    return Results.BadRequest(new { code = "invalid_action", message = "Action must be activate, past_due, suspend, cancel, expire or change_plan." });
            }
            if (request.ExternalCustomerReference is not null || request.ExternalSubscriptionReference is not null)
                subscription.SetExternalReferences(request.ExternalCustomerReference, request.ExternalSubscriptionReference);
            AddAudit(db, http, "tenant_subscription." + request.Action.Trim().ToLowerInvariant(),
                "tenant_subscription", subscription.Id.ToString(), new { tenantId, request.Action, subscription.Status });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { subscription.Id, subscription.Status, subscription.BillingCycle,
                subscription.CurrentPeriodEndsAt, subscription.TrialEndsAt, subscription.GracePeriodEndsAt,
                subscription.CancelledAt, subscription.CancelAtPeriodEnd });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
    }

    private static async Task<IResult> ListAudit(int? page, int? pageSize, AppDbContext db, CancellationToken ct)
    {
        var pageNumber = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 50, 1, 100);
        var items = await db.PlatformAuditEntries.AsNoTracking().OrderByDescending(x => x.CreatedAt)
            .Skip((pageNumber - 1) * size).Take(size)
            .Select(x => new { x.Id, x.CreatedAt, x.ActorEntraTenantId, x.ActorEntraObjectId,
                x.Action, x.ResourceType, x.ResourceId, details = x.DetailsJson, x.CorrelationId }).ToListAsync(ct);
        return Results.Ok(new { items, page = pageNumber, pageSize = size });
    }

    private static void AddAudit(AppDbContext db, HttpContext http, string action, string resourceType,
        string resourceId, object details)
    {
        var oid = http.User.FindFirstValue("oid") ?? throw new InvalidOperationException("Platform administrator object ID is missing.");
        var tid = http.User.FindFirstValue("tid") ?? throw new InvalidOperationException("Platform administrator tenant ID is missing.");
        db.PlatformAuditEntries.Add(new PlatformAuditEntry(tid, oid, action, resourceType, resourceId,
            JsonSerializer.Serialize(details), http.TraceIdentifier));
    }

    private static bool ValidFeatures(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try { using var document = JsonDocument.Parse(json); return document.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }

    private static DateTimeOffset AddPeriod(DateTimeOffset start, SubscriptionBillingCycle cycle) =>
        cycle == SubscriptionBillingCycle.Annual ? start.AddYears(1) : start.AddMonths(1);
}

public sealed record CreateSubscriptionPlanRequest(string Code, string Name, string Description, string Currency,
    decimal MonthlyPrice, decimal AnnualPrice, int MaxEmployees, int MaxBranches, int TrialDays, string FeaturesJson);
public sealed record UpdateSubscriptionPlanRequest(string Name, string Description, decimal MonthlyPrice,
    decimal AnnualPrice, int MaxEmployees, int MaxBranches, int TrialDays, string FeaturesJson, bool IsActive);
public sealed record CreateTenantSubscriptionRequest(Guid PlanId, SubscriptionBillingCycle BillingCycle, bool StartTrial = true);
public sealed record UpdateTenantSubscriptionRequest(string Action, Guid? PlanId = null,
    SubscriptionBillingCycle? BillingCycle = null, int? GraceDays = null, bool CancelAtPeriodEnd = false,
    string? ExternalCustomerReference = null, string? ExternalSubscriptionReference = null);
