using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Api.Security;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AurqythGuard.Api;

public static class TenantOnboardingEndpoints
{
    public static IEndpointRouteBuilder MapTenantOnboardingEndpoints(this IEndpointRouteBuilder app)
    {
        var publicGroup = app.MapGroup("/api/v1/onboarding");
        publicGroup.MapGet("/plans", ListPublicPlans).RequireRateLimiting("public-plans");
        publicGroup.MapPost("/companies", SubmitApplication).RequireRateLimiting("auth");
        publicGroup.MapPost("/applications/{applicationId:guid}/verify-owner", VerifyOwner).RequireAuthorization("entra-admin").RequireRateLimiting("auth");

        var platform = app.MapGroup("/api/v1/platform/onboarding").RequireAuthorization("platform-admin");
        platform.MapGet("/applications", ListApplications);
        platform.MapPost("/applications/{applicationId:guid}/reject", RejectApplication);
        platform.MapPost("/applications/{applicationId:guid}/approve", ApproveApplication);
        return app;
    }

    private static async Task<IResult> ListPublicPlans(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.SubscriptionPlans.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.MonthlyPrice)
            .Select(x => new
            {
                x.Id, x.Code, x.Name, x.Description, x.Currency, x.MonthlyPrice,
                x.AnnualPrice, x.MaxEmployees, x.MaxBranches, x.TrialDays,
                features = x.FeaturesJson
            }).ToListAsync(ct);
        return Results.Ok(new { items = plans });
    }

    private static async Task<IResult> SubmitApplication(
        SubmitTenantOnboardingRequest request,
        HttpContext http,
        PlatformDbContext db,
        CancellationToken ct)
    {
        var idempotencyKey = http.Request.Headers["Idempotency-Key"].ToString().Trim();
        if (idempotencyKey.Length is < 16 or > 200)
            return Results.BadRequest(new { code = "idempotency_key_required", message = "Provide an Idempotency-Key header between 16 and 200 characters." });

        if (!Guid.TryParse(request.PlanId, out var planId))
            return Results.BadRequest(new { code = "invalid_plan", message = "A valid subscription plan is required." });

        var plan = await db.SubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == planId && x.IsActive, ct);
        if (plan is null)
            return Results.BadRequest(new { code = "invalid_plan", message = "The selected subscription plan is not available." });

        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))).ToLowerInvariant();
        var existing = await db.TenantOnboardingApplications.AsNoTracking()
            .FirstOrDefaultAsync(x => x.IdempotencyKeyHash == keyHash, ct);
        if (existing is not null)
            return Results.Ok(new { applicationId = existing.Id, status = existing.Status.ToString(), replayed = true });

        TenantOnboardingApplication application;
        try
        {
            application = new TenantOnboardingApplication(
                request.CompanyName, request.Industry, request.Website,
                request.OwnerName, request.OwnerEmail, request.OwnerPhone,
                planId, request.BillingCycle, keyHash);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }

        db.TenantOnboardingApplications.Add(application);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            var replay = await db.TenantOnboardingApplications.AsNoTracking()
                .FirstOrDefaultAsync(x => x.IdempotencyKeyHash == keyHash, ct);
            if (replay is not null)
                return Results.Ok(new { applicationId = replay.Id, status = replay.Status.ToString(), replayed = true });
            throw;
        }

        return Results.Accepted(value: new { applicationId = application.Id, status = application.Status.ToString(), replayed = false });
    }


    private static async Task<IResult> VerifyOwner(
        Guid applicationId, HttpContext http, PlatformDbContext db,
        IConfiguration configuration, CancellationToken ct)
    {
        var entraTenantId = http.User.FindFirst("tid")?.Value;
        var entraObjectId = http.User.FindFirst("oid")?.Value;
        var email = http.User.FindFirst("preferred_username")?.Value
            ?? http.User.FindFirst("email")?.Value
            ?? http.User.FindFirst("upn")?.Value;
        if (!Guid.TryParse(entraTenantId, out _) || !Guid.TryParse(entraObjectId, out _) ||
            string.IsNullOrWhiteSpace(email))
            return Results.Forbid();
        var configuredTenant = configuration["Entra:TenantId"];
        if (!string.IsNullOrWhiteSpace(configuredTenant) &&
            !string.Equals(Guid.Parse(entraTenantId).ToString("D"), configuredTenant, StringComparison.OrdinalIgnoreCase))
            return Results.Forbid();

        var application = await db.TenantOnboardingApplications
            .FirstOrDefaultAsync(x => x.Id == applicationId, ct);
        if (application is null) return Results.NotFound();
        if (!string.Equals(email.Trim(), application.OwnerEmail, StringComparison.OrdinalIgnoreCase))
            return Results.Forbid();
        try
        {
            application.VerifyOwner(entraTenantId!, entraObjectId!);
            db.PlatformAuditEntries.Add(new PlatformAuditEntry(entraTenantId!, entraObjectId!,
                "tenant_onboarding.owner_verified", "tenant_onboarding_application", application.Id.ToString(),
                System.Text.Json.JsonSerializer.Serialize(new { application.OwnerEmail }),
                http.TraceIdentifier));
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new { code = "owner_identity_already_bound" });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }
        return Results.Ok(new { applicationId, ownerVerified = true });
    }

    private static async Task<IResult> ApproveApplication(
        Guid applicationId, ApproveTenantOnboardingRequest request,
        PlatformDbContext db, IConfiguration configuration, HttpContext http,
        ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("AurqythGuard.Api.TenantOnboarding");
        var reviewerTenantId = http.User.FindFirst("tid")?.Value;
        var reviewerObjectId = http.User.FindFirst("oid")?.Value;
        if (reviewerTenantId is null || reviewerObjectId is null) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.TenantCode) ||
            string.IsNullOrWhiteSpace(request.BranchName) ||
            string.IsNullOrWhiteSpace(request.BranchCode) ||
            string.IsNullOrWhiteSpace(request.EmployeeCode) ||
            string.IsNullOrWhiteSpace(request.TimeZoneId))
            return Results.BadRequest(new { code = "provisioning_details_required" });
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new { code = "invalid_timezone" }); }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7412381)", ct);
        var application = await db.TenantOnboardingApplications
            .FirstOrDefaultAsync(x => x.Id == applicationId, ct);
        if (application is null) return Results.NotFound();
        if (application.Status != TenantOnboardingStatus.Pending)
            return Results.Conflict(new { code = "application_already_reviewed" });
        if (application.VerifiedOwnerEntraTenantId is null ||
            application.VerifiedOwnerEntraObjectId is null || application.OwnerVerifiedAt is null)
            return Results.Conflict(new { code = "owner_identity_not_verified" });

        var configuredTenant = configuration["Entra:TenantId"];
        if (!string.IsNullOrWhiteSpace(configuredTenant) &&
            !string.Equals(configuredTenant, application.VerifiedOwnerEntraTenantId, StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { code = "entra_tenant_mismatch" });

        var tenantCode = request.TenantCode.Trim().ToUpperInvariant();
        if (await db.Tenants.AnyAsync(x => x.Code == tenantCode, ct))
            return Results.Conflict(new { code = "tenant_code_exists" });
        var identityExists = await db.Database.SqlQuery<bool>(
            $"SELECT public.app_platform_entra_identity_exists({application.VerifiedOwnerEntraTenantId}, {application.VerifiedOwnerEntraObjectId}) AS \"Value\"")
            .SingleAsync(ct);
        if (identityExists)
            return Results.Conflict(new { code = "entra_identity_linked" });

        var plan = await db.SubscriptionPlans.FirstOrDefaultAsync(
            x => x.Id == application.PlanId && x.IsActive, ct);
        if (plan is null) return Results.Conflict(new { code = "selected_plan_unavailable" });

        var nameParts = application.OwnerName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var firstName = nameParts.FirstOrDefault() ?? application.OwnerName;
        var lastName = nameParts.Length > 1 ? string.Join(' ', nameParts.Skip(1)) : "Owner";
        var tenant = new Tenant(application.CompanyName, tenantCode);
        var branch = new Branch(tenant.Id, request.BranchName, request.BranchCode, request.TimeZoneId);
        var employee = new Employee(tenant.Id, branch.Id, request.EmployeeCode, firstName,
            lastName, application.OwnerEmail, application.OwnerPhone ?? string.Empty);
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        var randomPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var owner = new User(tenant.Id, employee.Id, application.OwnerEmail,
            PasswordHashing.Hash(randomPassword), application.OwnerName);
        owner.LinkEntraIdentity(application.VerifiedOwnerEntraObjectId, application.VerifiedOwnerEntraTenantId);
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
            "attendance.qr.issue", "attendance.review", "leave.review", "task.manage", "schedule.manage", "schedule.review",
            "visit.manage", "request.manage", "expense.manage", "audit.read", "payroll.manage",
            "customer.manage", "customer.read", "customer.verify", "campaign.manage", "campaign.read",
            "route.manage", "route.read", "hr.manage", "hr.read", "documents.manage", "documents.read",
            "support.read", "support.manage", "support.investigate", "notifications.read",
            "notifications.manage", "reports.read", "reports.export"
        };
        var known = await db.Permissions.Where(x => permissionCodes.Contains(x.Code)).ToListAsync(ct);
        var knownCodes = known.Select(x => x.Code).ToHashSet(StringComparer.Ordinal);
        var missing = permissionCodes.Where(x => !knownCodes.Contains(x))
            .Select(x => new Permission(x, "Permission: " + x)).ToList();
        db.Permissions.AddRange(missing);
        db.UserRoles.Add(new UserRole(tenant.Id, owner.Id, ownerRole.Id));
        db.RolePermissions.AddRange(known.Concat(missing).Select(x => new RolePermission(ownerRole.Id, x.Id)));

        var now = DateTimeOffset.UtcNow;
        var trialEnd = plan.TrialDays > 0 ? now.AddDays(plan.TrialDays) : (DateTimeOffset?)null;
        var periodEnd = trialEnd ?? (application.BillingCycle == SubscriptionBillingCycle.Annual ? now.AddYears(1) : now.AddMonths(1));
        var subscription = new TenantSubscription(tenant.Id, plan.Id, application.BillingCycle,
            now, periodEnd, trialEnd);
        db.TenantSubscriptions.Add(subscription);
        application.Approve(tenant.Id, reviewerTenantId, reviewerObjectId);
        db.PlatformAuditEntries.Add(new PlatformAuditEntry(reviewerTenantId, reviewerObjectId,
            "tenant_onboarding.approved", "tenant_onboarding_application", application.Id.ToString(),
            System.Text.Json.JsonSerializer.Serialize(new { TenantId = tenant.Id, TenantCode = tenant.Code, OwnerUserId = owner.Id, PlanCode = plan.Code }),
            http.TraceIdentifier));

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            await transaction.RollbackAsync(ct);
            var postgres = ex.GetBaseException() as PostgresException;
            logger.LogError(ex,
                "Tenant onboarding provisioning failed. PostgreSQL SQLSTATE: {SqlState}; constraint: {ConstraintName}; table: {TableName}.",
                postgres?.SqlState, postgres?.ConstraintName, postgres?.TableName);
            return Results.Conflict(new { code = "tenant_onboarding_provisioning_conflict" });
        }
        return Results.Created($"/api/v1/platform/tenants/{tenant.Id}",
            new { applicationId, tenantId = tenant.Id, branchId = branch.Id, ownerUserId = owner.Id,
                subscriptionId = subscription.Id, subscriptionStatus = subscription.Status.ToString(),
                trialEndsAt = subscription.TrialEndsAt });
    }

    private static async Task<IResult> ListApplications(
        string? status, int? page, int? pageSize, PlatformDbContext db, CancellationToken ct)
    {
        var pageNumber = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 25, 1, 100);
        var query = db.TenantOnboardingApplications.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TenantOnboardingStatus>(status, true, out var parsed))
                return Results.BadRequest(new { code = "invalid_status" });
            query = query.Where(x => x.Status == parsed);
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt)
            .Skip((pageNumber - 1) * size).Take(size)
            .Select(x => new
            {
                x.Id, x.CompanyName, x.Industry, x.Website, x.OwnerName, x.OwnerEmail,
                x.OwnerPhone, x.PlanId, x.BillingCycle, x.Status, x.CreatedAt,
                x.ReviewedAt, x.ReviewReason, x.ProvisionedTenantId,
                ownerVerified = x.OwnerVerifiedAt != null
            }).ToListAsync(ct);
        return Results.Ok(new { items, page = pageNumber, pageSize = size, total });
    }

    private static async Task<IResult> RejectApplication(
        Guid applicationId, RejectTenantOnboardingRequest request,
        HttpContext http, PlatformDbContext db, CancellationToken ct)
    {
        var reviewerTenantId = http.User.FindFirst("tid")?.Value;
        var reviewerObjectId = http.User.FindFirst("oid")?.Value;
        if (reviewerTenantId is null || reviewerObjectId is null)
            return Results.Forbid();

        var application = await db.TenantOnboardingApplications
            .FirstOrDefaultAsync(x => x.Id == applicationId, ct);
        if (application is null) return Results.NotFound();
        try
        {
            application.Reject(reviewerTenantId, reviewerObjectId, request.Reason);
            db.PlatformAuditEntries.Add(new PlatformAuditEntry(reviewerTenantId, reviewerObjectId,
                "tenant_onboarding.rejected", "tenant_onboarding_application", application.Id.ToString(),
                System.Text.Json.JsonSerializer.Serialize(new { application.OwnerEmail, request.Reason }),
                http.TraceIdentifier));
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new { code = "application_already_reviewed" });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }
        return Results.Ok(new { applicationId = application.Id, status = application.Status.ToString() });
    }
}

public sealed record SubmitTenantOnboardingRequest(
    string CompanyName,
    string Industry,
    string? Website,
    string OwnerName,
    string OwnerEmail,
    string? OwnerPhone,
    string PlanId,
    SubscriptionBillingCycle BillingCycle);

public sealed record RejectTenantOnboardingRequest(string Reason);
public sealed record ApproveTenantOnboardingRequest(string TenantCode, string BranchName, string BranchCode, string TimeZoneId, string EmployeeCode);
