using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class TenantOnboardingEndpoints
{
    public static IEndpointRouteBuilder MapTenantOnboardingEndpoints(this IEndpointRouteBuilder app)
    {
        var publicGroup = app.MapGroup("/api/v1/onboarding");
        publicGroup.MapGet("/plans", ListPublicPlans);
        publicGroup.MapPost("/companies", SubmitApplication).RequireRateLimiting("auth");

        var platform = app.MapGroup("/api/v1/platform/onboarding").RequireAuthorization("platform-admin");
        platform.MapGet("/applications", ListApplications);
        platform.MapPost("/applications/{applicationId:guid}/reject", RejectApplication);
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

        return Results.Accepted($"/api/v1/onboarding/companies/{application.Id}",
            new { applicationId = application.Id, status = application.Status.ToString(), replayed = false });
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
                x.ReviewedAt, x.ReviewReason, x.ProvisionedTenantId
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
