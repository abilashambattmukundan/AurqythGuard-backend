using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/notifications/inbox", ListInbox).RequireAuthorization("permission:notifications.read");
        api.MapGet("/notifications/inbox/unread-count", GetUnreadCount).RequireAuthorization("permission:notifications.read");
        api.MapPatch("/notifications/inbox/{notificationId:guid}/read", MarkRead).RequireAuthorization("permission:notifications.read");
        api.MapPost("/notifications/inbox/read-all", MarkAllRead).RequireAuthorization("permission:notifications.read");
        api.MapPost("/notifications/inbox/{notificationId:guid}/archive", Archive).RequireAuthorization("permission:notifications.read");
        api.MapGet("/notifications/delivery-receipts", ListDeliveryReceipts).RequireAuthorization("permission:notifications.manage");
        return app;
    }

    private static async Task<IResult> ListInbox(AppDbContext db, ICurrentActor actor, bool unreadOnly = false,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.NotificationInbox.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId && x.ArchivedAt == null);
        if (unreadOnly) query = query.Where(x => x.ReadAt == null);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.Category, x.Title, x.Body, x.ReadAt, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> GetUnreadCount(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var count = await db.NotificationInbox.CountAsync(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId && x.ReadAt == null && x.ArchivedAt == null, ct);
        return Results.Ok(new { unreadCount = count });
    }

    private static async Task<IResult> MarkRead(Guid notificationId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.NotificationInbox.FirstOrDefaultAsync(x => x.Id == notificationId && x.TenantId == actor.TenantId && x.UserId == actor.UserId && x.ArchivedAt == null, ct);
        if (item is null) return Results.NotFound();
        item.MarkRead(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { item.Id, item.ReadAt, item.IsRead });
    }

    private static async Task<IResult> MarkAllRead(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var now = DateTimeOffset.UtcNow;
        var updated = await db.NotificationInbox
            .Where(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId && x.ReadAt == null && x.ArchivedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.ReadAt, now)
                .SetProperty(x => x.UpdatedAt, now)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        return Results.Ok(new { markedRead = updated, readAt = now });
    }

    private static async Task<IResult> Archive(Guid notificationId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.NotificationInbox.FirstOrDefaultAsync(x => x.Id == notificationId && x.TenantId == actor.TenantId && x.UserId == actor.UserId, ct);
        if (item is null) return Results.NotFound();
        item.Archive(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { item.Id, item.ArchivedAt });
    }

    private static async Task<IResult> ListDeliveryReceipts(AppDbContext db, ICurrentActor actor, string? status,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.NotificationDeliveryReceipts.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.LastAttemptAt).ThenByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.OutboxId, x.UserId, x.Channel, x.Status, x.AttemptCount, x.LastAttemptAt, x.DeliveredAt, x.LastError, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }
}
