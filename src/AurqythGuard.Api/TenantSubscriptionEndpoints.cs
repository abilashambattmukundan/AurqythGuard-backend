using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Api.Security;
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
        platform.MapGet("/usage", GetPlatformUsage);
        platform.MapPost("/tenants", CreateTenant);
        platform.MapGet("/tenants/{tenantId:guid}", GetTenant);
        platform.MapPost("/tenants/{tenantId:guid}/subscription", CreateSubscription);
        platform.MapPatch("/tenants/{tenantId:guid}/subscription", UpdateSubscription);
        platform.MapGet("/audit", ListAudit);
        return app;
    }

    private static async Task<IResult> GetMySubscription(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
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
        var employeeQuery = db.Employees.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.Status == AurqythGuard.Domain.Employees.EmploymentStatus.Active);
        var branchQuery = db.Branches.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.IsActive);
        if (branchScope.AllowedBranchIds is not null)
        {
            employeeQuery = employeeQuery.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
            branchQuery = branchQuery.Where(x => branchScope.AllowedBranchIds.Contains(x.Id));
        }
        var activeEmployees = await employeeQuery.CountAsync(ct);
        var activeBranches = await branchQuery.CountAsync(ct);
        return Results.Ok(new { subscription, usage = new { activeEmployees, activeBranches } });
    }

    private static async Task<IResult> ListPlans(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.SubscriptionPlans.AsNoTracking().OrderBy(x => x.MonthlyPrice)
            .Select(x => new { x.Id, x.Code, x.Name, x.Description, x.Currency, x.MonthlyPrice,
                x.AnnualPrice, x.MaxEmployees, x.MaxBranches, x.TrialDays, features = x.FeaturesJson, x.IsActive })
            .ToListAsync(ct);
        return Results.Ok(new { items = plans });
    }

    private static async Task<IResult> CreatePlan(CreateSubscriptionPlanRequest request, PlatformDbContext db,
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
        PlatformDbContext db, HttpContext http, CancellationToken ct)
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

    private static async Task<IResult> CreateTenant(CreatePlatformTenantRequest request, PlatformDbContext db,
        IConfiguration configuration, HttpContext http, CancellationToken ct)
    {
        if (!Guid.TryParse(request.OwnerEntraTenantId, out _) || !Guid.TryParse(request.OwnerEntraObjectId, out _))
            return Results.BadRequest(new { code = "invalid_entra_identity", message = "Owner Entra tenant and object IDs must be GUIDs." });
        var ownerEntraTenantId = Guid.Parse(request.OwnerEntraTenantId).ToString("D");
        var ownerEntraObjectId = Guid.Parse(request.OwnerEntraObjectId).ToString("D");
        var configuredEntraTenant = configuration["Entra:TenantId"];
        if (Guid.TryParse(configuredEntraTenant, out _) &&
            !string.Equals(configuredEntraTenant, ownerEntraTenantId, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { code = "entra_tenant_mismatch", message = "The owner must belong to the configured Entra directory." });
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new { code = "invalid_timezone", message = "Unknown time zone." }); }
        if (string.IsNullOrWhiteSpace(request.OwnerEmail) || string.IsNullOrWhiteSpace(request.OwnerFirstName) ||
            string.IsNullOrWhiteSpace(request.OwnerLastName) || string.IsNullOrWhiteSpace(request.EmployeeCode))
            return Results.BadRequest(new { code = "owner_details_required", message = "Owner name, email and employee code are required." });

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7412381)", ct);
        if (await db.Tenants.AnyAsync(x => x.Code == request.TenantCode.Trim().ToUpperInvariant(), ct))
            return Results.Conflict(new { code = "tenant_code_exists" });
        var entraIdentityExists = await db.Database.SqlQuery<bool>(
            $"SELECT public.app_platform_entra_identity_exists({ownerEntraTenantId}, {ownerEntraObjectId}) AS \"Value\"")
            .SingleAsync(ct);
        if (entraIdentityExists)
            return Results.Conflict(new { code = "entra_identity_linked", message = "This Entra identity is already linked to an application user." });

        var trialPlan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Code == "TRIAL", ct);
        if (trialPlan is null)
        {
            trialPlan = new SubscriptionPlan("TRIAL", "Trial", "Time-limited evaluation plan", "INR", 0, 0, 10, 1, 14,
                "{\"reports\":true,\"crm\":true,\"routePlanning\":true,\"payroll\":false}");
            db.SubscriptionPlans.Add(trialPlan);
        }
        else if (!trialPlan.IsActive) trialPlan.Activate();

        var tenant = new Tenant(request.TenantName, request.TenantCode);
        var branch = new Branch(tenant.Id, request.BranchName, request.BranchCode, request.TimeZoneId);
        var employee = new Employee(tenant.Id, branch.Id, request.EmployeeCode, request.OwnerFirstName,
            request.OwnerLastName, request.OwnerEmail, request.OwnerPhone ?? string.Empty);
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        var unusableRandomPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var owner = new User(tenant.Id, employee.Id, request.OwnerEmail, PasswordHashing.Hash(unusableRandomPassword),
            (request.OwnerFirstName + " " + request.OwnerLastName).Trim());
        owner.LinkEntraIdentity(ownerEntraObjectId, ownerEntraTenantId);
        var ownerRole = new Role(tenant.Id, "Owner", "OWNER", "Tenant owner authenticated through Microsoft Entra ID.");
        db.Tenants.Add(tenant);
        db.Branches.Add(branch);
        db.Employees.Add(employee);
        db.Users.Add(owner);
        db.Roles.Add(ownerRole);
        db.EmployeeEmploymentEvents.Add(new EmployeeEmploymentEvent(tenant.Id, employee.Id,
            EmploymentEventType.Hired, DateOnly.FromDateTime(DateTime.UtcNow), string.Empty, owner.Id));

        var permissionCodes = new[]
        {
            "tenant.manage", "branch.manage", "branch.access.manage", "branch.access.all", "employee.manage", "employee.read", "attendance.record",
            "attendance.qr.issue", "attendance.review", "leave.review", "task.manage", "schedule.manage",
            "visit.manage", "request.manage", "expense.manage", "audit.read", "payroll.manage",
            "customer.manage", "customer.read", "customer.verify", "campaign.manage", "campaign.read",
            "route.manage", "route.read", "hr.manage", "hr.read", "documents.manage", "documents.read",
            "support.read", "support.manage", "support.investigate", "notifications.read",
            "notifications.manage", "reports.read", "reports.export"
        };
        var knownPermissions = await db.Permissions.Where(x => permissionCodes.Contains(x.Code)).ToListAsync(ct);
        var knownCodes = knownPermissions.Select(x => x.Code).ToHashSet(StringComparer.Ordinal);
        var missingPermissions = permissionCodes.Where(x => !knownCodes.Contains(x))
            .Select(x => new Permission(x, "Permission: " + x)).ToList();
        db.Permissions.AddRange(missingPermissions);
        var allPermissions = knownPermissions.Concat(missingPermissions).ToList();
        db.UserRoles.Add(new UserRole(tenant.Id, owner.Id, ownerRole.Id));
        db.RolePermissions.AddRange(allPermissions.Select(x => new RolePermission(ownerRole.Id, x.Id)));

        var start = DateTimeOffset.UtcNow;
        var trialEnd = start.AddDays(trialPlan.TrialDays);
        var subscriptionEnd = trialPlan.TrialDays > 0 ? trialEnd : start.AddMonths(1);
        var tenantSubscription = new TenantSubscription(tenant.Id, trialPlan.Id,
            SubscriptionBillingCycle.Monthly, start, subscriptionEnd, trialPlan.TrialDays > 0 ? trialEnd : null);
        db.TenantSubscriptions.Add(tenantSubscription);
        AddAudit(db, http, "tenant.created", "tenant", tenant.Id.ToString(),
            new { tenant.Code, ownerEntraTenantId, ownerEntraObjectId });
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new { code = "tenant_creation_conflict", message = "Tenant creation conflicted with an existing tenant code, email or Entra identity." });
        }
        return Results.Created($"/api/v1/platform/tenants/{tenant.Id}", new
        {
            tenantId = tenant.Id, branchId = branch.Id, ownerEmployeeId = employee.Id,
            ownerUserId = owner.Id, subscriptionStatus = tenantSubscription.Status.ToString(),
            trialEndsAt = trialPlan.TrialDays > 0 ? trialEnd : (DateTimeOffset?)null
        });
    }

    private static async Task<IResult> ListTenants(string? search, int? page, int? pageSize,
        PlatformDbContext db, CancellationToken ct)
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

    private static async Task<IResult> GetPlatformUsage(PlatformDbContext db, CancellationToken ct)
    {
        var tenants = await db.Tenants.AsNoTracking()
            .OrderBy(x => x.Name)
            .Select(x => new
            {
                tenantId = x.Id,
                tenantName = x.Name,
                tenantCode = x.Code,
                isActive = x.IsActive,
                totalEmployees = db.Employees.Count(e => e.TenantId == x.Id),
                activeEmployees = db.Employees.Count(e => e.TenantId == x.Id && e.Status == EmploymentStatus.Active),
                totalBranches = db.Branches.Count(b => b.TenantId == x.Id),
                activeBranches = db.Branches.Count(b => b.TenantId == x.Id && b.IsActive),
                subscription = db.TenantSubscriptions.Where(s => s.TenantId == x.Id)
                    .Join(db.SubscriptionPlans, s => s.PlanId, p => p.Id,
                        (s, p) => new
                        {
                            s.Status,
                            s.BillingCycle,
                            s.CurrentPeriodEndsAt,
                            s.TrialEndsAt,
                            planCode = p.Code,
                            planName = p.Name,
                            p.MaxEmployees,
                            p.MaxBranches
                        }).FirstOrDefault()
            }).ToListAsync(ct);

        var items = tenants.Select(x => new
        {
            x.tenantId,
            x.tenantName,
            x.tenantCode,
            x.isActive,
            x.totalEmployees,
            x.activeEmployees,
            employeeLimit = x.subscription?.MaxEmployees,
            employeeUtilizationPercent = x.subscription is null || x.subscription.MaxEmployees <= 0
                ? (decimal?)null : Math.Round((decimal)x.activeEmployees * 100m / x.subscription.MaxEmployees, 2),
            x.totalBranches,
            x.activeBranches,
            branchLimit = x.subscription?.MaxBranches,
            branchUtilizationPercent = x.subscription is null || x.subscription.MaxBranches <= 0
                ? (decimal?)null : Math.Round((decimal)x.activeBranches * 100m / x.subscription.MaxBranches, 2),
            subscriptionStatus = x.subscription?.Status.ToString(),
            billingCycle = x.subscription?.BillingCycle.ToString(),
            planCode = x.subscription?.planCode,
            planName = x.subscription?.planName,
            currentPeriodEndsAt = x.subscription?.CurrentPeriodEndsAt,
            trialEndsAt = x.subscription?.TrialEndsAt
        }).ToList();

        return Results.Ok(new
        {
            generatedAt = DateTimeOffset.UtcNow,
            totals = new
            {
                tenants = items.Count,
                activeTenants = items.Count(x => x.isActive),
                employees = items.Sum(x => x.totalEmployees),
                activeEmployees = items.Sum(x => x.activeEmployees),
                branches = items.Sum(x => x.totalBranches),
                activeBranches = items.Sum(x => x.activeBranches)
            },
            items
        });
    }

    private static async Task<IResult> GetTenant(Guid tenantId, PlatformDbContext db, CancellationToken ct)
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
        PlatformDbContext db, HttpContext http, CancellationToken ct)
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
        PlatformDbContext db, HttpContext http, CancellationToken ct)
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

    private static async Task<IResult> ListAudit(int? page, int? pageSize, PlatformDbContext db, CancellationToken ct)
    {
        var pageNumber = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 50, 1, 100);
        var items = await db.PlatformAuditEntries.AsNoTracking().OrderByDescending(x => x.CreatedAt)
            .Skip((pageNumber - 1) * size).Take(size)
            .Select(x => new { x.Id, x.CreatedAt, x.ActorEntraTenantId, x.ActorEntraObjectId,
                x.Action, x.ResourceType, x.ResourceId, details = x.DetailsJson, x.CorrelationId }).ToListAsync(ct);
        return Results.Ok(new { items, page = pageNumber, pageSize = size });
    }

    private static void AddAudit(PlatformDbContext db, HttpContext http, string action, string resourceType,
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

public sealed record CreatePlatformTenantRequest(string TenantName, string TenantCode, string BranchName, string BranchCode, string TimeZoneId, string EmployeeCode, string OwnerFirstName, string OwnerLastName, string OwnerEmail, string? OwnerPhone, string OwnerEntraTenantId, string OwnerEntraObjectId);
public sealed record CreateSubscriptionPlanRequest(string Code, string Name, string Description, string Currency,
    decimal MonthlyPrice, decimal AnnualPrice, int MaxEmployees, int MaxBranches, int TrialDays, string FeaturesJson);
public sealed record UpdateSubscriptionPlanRequest(string Name, string Description, decimal MonthlyPrice,
    decimal AnnualPrice, int MaxEmployees, int MaxBranches, int TrialDays, string FeaturesJson, bool IsActive);
public sealed record CreateTenantSubscriptionRequest(Guid PlanId, SubscriptionBillingCycle BillingCycle, bool StartTrial = true);
public sealed record UpdateTenantSubscriptionRequest(string Action, Guid? PlanId = null,
    SubscriptionBillingCycle? BillingCycle = null, int? GraceDays = null, bool CancelAtPeriodEnd = false,
    string? ExternalCustomerReference = null, string? ExternalSubscriptionReference = null);
