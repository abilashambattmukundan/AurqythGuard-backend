using System.Security.Claims;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed class TenantSubscriptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        var tenantClaim = context.User.FindFirstValue("tenant_id");
        if (context.User.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(tenantClaim, out var tenantId) ||
            context.Request.Path.StartsWithSegments("/api/v1/identity/logout") ||
            context.Request.Path.StartsWithSegments("/api/v1/subscription/me"))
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
            context.Response.StatusCode = subscription?.Status == TenantSubscriptionStatus.Suspended
                ? StatusCodes.Status403Forbidden
                : StatusCodes.Status402PaymentRequired;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new
            {
                type = "https://httpstatuses.com/" + context.Response.StatusCode,
                title = subscription?.Status == TenantSubscriptionStatus.Suspended
                    ? "Tenant subscription suspended"
                    : "Active subscription required",
                status = context.Response.StatusCode,
                code = subscription is null ? "subscription_missing" : "subscription_inactive",
                traceId = context.TraceIdentifier
            }, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
