using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed class TenantSubscriptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db, ITenantContext tenantContext)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var tenantClaim = context.User.FindFirstValue("tenant_id");
        // Entra-authenticated platform administrators have no application tenant claim.
        if (tenantClaim is null)
        {
            await next(context);
            return;
        }

        if (!Guid.TryParse(tenantClaim, out var tenantId) || tenantId == Guid.Empty)
        {
            await Reject(context, StatusCodes.Status401Unauthorized, "invalid_tenant_claim",
                "The authenticated identity is invalid.");
            return;
        }

        // Apply tenant scope before the first tenant-owned query; the interceptor reapplies it on each connection open.
        await tenantContext.ApplyAsync(db, tenantId, context.RequestAborted);

        // Every application access token must carry the current per-user security stamp.
        // This makes password resets, MFA changes, suspension and termination effective
        // immediately instead of waiting for the JWT expiry.
        var userIdClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue("sub");
        var suppliedStamp = context.User.FindFirstValue("security_stamp");
        if (!Guid.TryParse(userIdClaim, out var userId) || string.IsNullOrWhiteSpace(suppliedStamp))
        {
            await Reject(context, StatusCodes.Status401Unauthorized, "invalid_session",
                "The access token is no longer valid. Sign in again.");
            return;
        }

        var currentStamp = await (
            from user in db.Users.AsNoTracking()
            join employee in db.Employees.AsNoTracking()
                on new { user.TenantId, user.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
            where user.Id == userId && user.TenantId == tenantId &&
                  user.IsActive && employee.Status == EmploymentStatus.Active
            select user.SecurityStamp)
            .FirstOrDefaultAsync(context.RequestAborted);

        var suppliedBytes = Encoding.UTF8.GetBytes(suppliedStamp);
        var currentBytes = currentStamp is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(currentStamp);
        if (currentStamp is null || suppliedBytes.Length != currentBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(suppliedBytes, currentBytes))
        {
            await Reject(context, StatusCodes.Status401Unauthorized, "session_revoked",
                "The account or session has changed. Sign in again.");
            return;
        }

        if (context.Request.Path.StartsWithSegments("/api/v1/identity/logout") ||
            context.Request.Path.StartsWithSegments("/api/v1/subscription/me") ||
            context.Request.Path.StartsWithSegments("/api/v1/billing/invoices") ||
            context.Request.Path.StartsWithSegments("/api/v1/billing/razorpay"))
        {
            await next(context);
            return;
        }

        var subscription = await db.TenantSubscriptions.AsNoTracking()
            .Where(x => x.TenantId == tenantId)
            .Select(x => new { x.Status, x.CurrentPeriodEndsAt, x.TrialEndsAt, x.GracePeriodEndsAt })
            .FirstOrDefaultAsync(context.RequestAborted);

        var now = DateTimeOffset.UtcNow;
        var allowed = subscription is not null && (subscription.Status switch
        {
            TenantSubscriptionStatus.Trial => subscription.TrialEndsAt is not null && subscription.TrialEndsAt > now,
            TenantSubscriptionStatus.Active => subscription.CurrentPeriodEndsAt > now,
            TenantSubscriptionStatus.PastDue => (subscription.GracePeriodEndsAt is { } grace && grace > subscription.CurrentPeriodEndsAt ? grace : subscription.CurrentPeriodEndsAt) > now,
            _ => false
        });

        if (!allowed)
        {
            var statusCode = subscription?.Status == TenantSubscriptionStatus.Suspended
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status402PaymentRequired;
            await Reject(context, statusCode,
                subscription is null ? "subscription_missing" : "subscription_inactive",
                subscription?.Status == TenantSubscriptionStatus.Suspended
                    ? "Tenant subscription suspended"
                    : "Active subscription required");
            return;
        }

        await next(context);
    }

    private static async Task Reject(HttpContext context, int statusCode, string code, string title)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new
        {
            type = "https://httpstatuses.com/" + statusCode,
            title,
            status = statusCode,
            code,
            traceId = context.TraceIdentifier
        }, context.RequestAborted);
    }
}
