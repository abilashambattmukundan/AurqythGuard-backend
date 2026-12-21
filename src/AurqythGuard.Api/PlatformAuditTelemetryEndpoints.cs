using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class PlatformAuditTelemetryEndpoints
{
    public static IEndpointRouteBuilder MapPlatformAuditTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/v1/platform/audit").RequireAuthorization("platform-admin");
        platform.MapGet("/events", ListEvents);
        platform.MapGet("/summary", Summary);
        return app;
    }

    private static async Task<IResult> ListEvents(
        PlatformDbContext db,
        string? action,
        string? resourceType,
        string? actorObjectId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var end = to ?? now;
        var start = from ?? end.AddDays(-30);
        if (start > end || end - start > TimeSpan.FromDays(90) || end > now.AddMinutes(5))
            return Results.BadRequest(new { code = "invalid_date_range", message = "Audit range must be ordered, no longer than 90 days, and cannot be in the future." });

        var number = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 50, 1, 100);
        var query = db.PlatformAuditEntries.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt <= end);
        if (!string.IsNullOrWhiteSpace(action))
        {
            var filter = action.Trim();
            query = query.Where(x => x.Action.Contains(filter));
        }
        if (!string.IsNullOrWhiteSpace(resourceType))
        {
            var filter = resourceType.Trim();
            query = query.Where(x => x.ResourceType == filter);
        }
        if (!string.IsNullOrWhiteSpace(actorObjectId))
        {
            var filter = actorObjectId.Trim();
            query = query.Where(x => x.ActorEntraObjectId == filter);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((number - 1) * size).Take(size)
            .Select(x => new
            {
                x.Id,
                x.ActorEntraTenantId,
                x.ActorEntraObjectId,
                x.Action,
                x.ResourceType,
                x.ResourceId,
                x.CorrelationId,
                x.CreatedAt
            }).ToListAsync(ct);

        return Results.Ok(new { from = start, to = end, page = number, pageSize = size, total, items });
    }

    private static async Task<IResult> Summary(
        PlatformDbContext db,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var end = to ?? now;
        var start = from ?? end.AddDays(-30);
        if (start > end || end - start > TimeSpan.FromDays(90) || end > now.AddMinutes(5))
            return Results.BadRequest(new { code = "invalid_date_range", message = "Audit range must be ordered, no longer than 90 days, and cannot be in the future." });

        var query = db.PlatformAuditEntries.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt <= end);
        var total = await query.CountAsync(ct);
        var actions = await query.GroupBy(x => x.Action)
            .Select(group => new { action = group.Key, count = group.Count() })
            .OrderByDescending(x => x.count).Take(20).ToListAsync(ct);
        var resources = await query.GroupBy(x => x.ResourceType)
            .Select(group => new { resourceType = group.Key, count = group.Count() })
            .OrderByDescending(x => x.count).Take(20).ToListAsync(ct);
        var activeActors = await query.Select(x => x.ActorEntraObjectId).Distinct().CountAsync(ct);
        var daily = await query.GroupBy(x => x.CreatedAt.UtcDateTime.Date)
            .Select(group => new { date = group.Key, count = group.Count() })
            .OrderBy(x => x.date).ToListAsync(ct);

        return Results.Ok(new { from = start, to = end, total, activeActors, actions, resources, daily });
    }
}
