using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/notifications/inbox", ListInbox).RequireAuthorization();
        api.MapGet("/notifications/inbox/unread-count", GetUnreadCount).RequireAuthorization();
        api.MapPatch("/notifications/inbox/{notificationId:guid}/read", MarkRead).RequireAuthorization();
        api.MapPost("/notifications/inbox/{notificationId:guid}/acknowledgement", Acknowledge).RequireAuthorization();
        api.MapGet("/notifications/preferences", GetPreferences).RequireAuthorization();
        api.MapPut("/notifications/preferences", UpdatePreferences).RequireAuthorization();
        api.MapPost("/notifications/inbox/read-all", MarkAllRead).RequireAuthorization();
        api.MapPost("/notifications/inbox/{notificationId:guid}/archive", Archive).RequireAuthorization();
        api.MapGet("/notifications/delivery-receipts", ListDeliveryReceipts).RequireAuthorization("permission:notifications.manage");
        api.MapPost("/notifications/inbox", CreateInboxNotification).RequireAuthorization("permission:notifications.manage");
        api.MapPost("/notifications/provider-receipts", ReceiveProviderReceipt).AllowAnonymous().RequireRateLimiting("notification-receipt");
        return app;
    }

    private static async Task<IResult> ListInbox(AppDbContext db, ICurrentActor actor, bool unreadOnly = false, bool includeArchived = false,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.NotificationInbox.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId);
        if (!includeArchived) query = query.Where(x => x.ArchivedAt == null);
        if (unreadOnly) query = query.Where(x => x.ReadAt == null);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.Category, x.Title, x.Body, x.ReadAt, x.AcknowledgedAt, x.CreatedAt })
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

    private static async Task<IResult> Acknowledge(Guid notificationId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.NotificationInbox.FirstOrDefaultAsync(x => x.Id == notificationId && x.TenantId == actor.TenantId && x.UserId == actor.UserId && x.ArchivedAt == null, ct);
        if (item is null) return Results.NotFound();
        item.Acknowledge(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { item.Id, item.ReadAt, item.AcknowledgedAt, item.IsRead });
    }

    private static readonly HashSet<string> SupportedPreferenceCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "attendance", "support", "payroll", "documents", "security", "system", "billing", "crm"
    };

    private static NotificationPreferencesResponse DefaultPreferences() => new(
        true, true, true,
        new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["attendance"] = true, ["support"] = true, ["payroll"] = true, ["documents"] = true,
            ["security"] = true, ["system"] = true, ["billing"] = true, ["crm"] = true
        });

    private static async Task<IResult> GetPreferences(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == actor.UserId && x.TenantId == actor.TenantId, ct);
        if (user is null) return Results.NotFound();
        if (user.NotificationPreferencesJson == "{}") return Results.Ok(DefaultPreferences());
        try
        {
            var preferences = JsonSerializer.Deserialize<NotificationPreferencesResponse>(user.NotificationPreferencesJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return Results.Ok(preferences ?? DefaultPreferences());
        }
        catch (JsonException) { return Results.Ok(DefaultPreferences()); }
    }

    private static async Task<IResult> UpdatePreferences(NotificationPreferencesRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (request.Categories is null || request.Categories.Keys.Any(key => !SupportedPreferenceCategories.Contains(key)))
            return Results.BadRequest(new ApiError("invalid_notification_categories", "One or more notification categories are not supported.", null));
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == actor.UserId && x.TenantId == actor.TenantId, ct);
        if (user is null) return Results.NotFound();
        var normalized = new NotificationPreferencesResponse(request.EmailEnabled, request.PushEnabled, request.InAppEnabled,
            SupportedPreferenceCategories.ToDictionary(key => key, key => request.Categories.TryGetValue(key, out var enabled) && enabled, StringComparer.OrdinalIgnoreCase));
        user.SetNotificationPreferencesJson(JsonSerializer.Serialize(normalized, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "notification.preferences.updated", "user", user.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(normalized);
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



    private static async Task<IResult> CreateInboxNotification(CreateInboxNotificationRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var recipient = await db.Users.AsNoTracking()
            .Where(x => x.Id == request.UserId && x.TenantId == actor.TenantId && x.IsActive)
            .Select(x => new { x.Id, x.EmployeeId }).FirstOrDefaultAsync(ct);
        if (request.UserId == Guid.Empty || recipient is null)
            return Results.BadRequest(new ApiError("invalid_recipient", "Recipient must be an active user in this tenant.", null));
        var recipientBranchId = await db.Employees.AsNoTracking()
            .Where(x => x.Id == recipient.EmployeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (recipientBranchId is null ||
            !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, recipientBranchId, ct)).Allowed)
            return Results.NotFound();
        NotificationInboxItem item;
        try { item = new NotificationInboxItem(actor.TenantId.Value, request.UserId, null, request.Category, request.Title, request.Body); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_notification", ex.Message, null)); }
        db.NotificationInbox.Add(item);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "notification.inbox.created", "notification_inbox", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/notifications/inbox/{item.Id}", new { item.Id, item.UserId, item.Category, item.Title, item.Body, item.CreatedAt });
    }

    private static async Task<IResult> ReceiveProviderReceipt(HttpContext http, AppDbContext db, IConfiguration configuration,
        AuditWriter audit, CancellationToken ct)
    {
        var secret = configuration["Notifications:WebhookSecret"] ?? "";
        if (Encoding.UTF8.GetByteCount(secret) < 32) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (http.Request.ContentLength is > 16384) return Results.BadRequest(new ApiError("receipt_too_large", "Receipt payload exceeds 16 KB.", null));
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var read = await http.Request.Body.ReadAsync(chunk.AsMemory(), ct);
            if (read == 0) break;
            if (buffer.Length + read > 16384) return Results.BadRequest(new ApiError("receipt_too_large", "Receipt payload exceeds 16 KB.", null));
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
        var body = buffer.ToArray();
        var suppliedSignature = http.Request.Headers["X-Aurqyth-Receipt-Signature"].ToString();
        byte[] supplied;
        try { supplied = Convert.FromHexString(suppliedSignature); }
        catch (FormatException) { return Results.Unauthorized(); }
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        if (supplied.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(supplied, expected))
            return Results.Unauthorized();

        ProviderDeliveryReceiptRequest? request;
        try { request = JsonSerializer.Deserialize<ProviderDeliveryReceiptRequest>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return Results.BadRequest(new ApiError("invalid_receipt", "Receipt payload is not valid JSON.", null)); }
        if (request is null || request.OutboxId == Guid.Empty ||
            !(string.Equals(request.Status, "delivered", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(request.Status, "failed", StringComparison.OrdinalIgnoreCase)))
            return Results.BadRequest(new ApiError("invalid_receipt", "A valid outboxId and delivered or failed status are required.", null));

        var receipt = await db.NotificationDeliveryReceipts.FirstOrDefaultAsync(x => x.OutboxId == request.OutboxId, ct);
        if (receipt is null) return Results.NotFound();
        if (receipt.Status is "Pending" or "Processing")
            return Results.Conflict(new ApiError("receipt_not_ready", "Retry this callback after the outbound webhook has been accepted.", null));
        var now = DateTimeOffset.UtcNow;
        if (string.Equals(request.Status, "delivered", StringComparison.OrdinalIgnoreCase))
            receipt.MarkDelivered(now);
        else
            receipt.MarkFailed("The notification provider reported delivery failure.");
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(receipt.TenantId, null, "notification.provider_receipt", "notification_delivery_receipt",
            receipt.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { receipt.Id, receipt.OutboxId, receipt.Status, receipt.DeliveredAt });
    }

    private static async Task<IResult> ListDeliveryReceipts(AppDbContext db, ICurrentActor actor, HttpContext http, string? status,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.NotificationDeliveryReceipts.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null)
        {
            var accessibleUserIds = from user in db.Users.AsNoTracking()
                join employee in db.Employees.AsNoTracking() on new { user.TenantId, EmployeeId = user.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                where user.TenantId == actor.TenantId && branchScope.AllowedBranchIds.Contains(employee.BranchId)
                select user.Id;
            query = query.Where(x => x.UserId != null && accessibleUserIds.Contains(x.UserId.Value));
        }
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.LastAttemptAt).ThenByDescending(x => x.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.OutboxId, x.UserId, x.Channel, x.Status, x.AttemptCount, x.LastAttemptAt, x.DeliveredAt, x.LastError, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }
}

public sealed record ProviderDeliveryReceiptRequest(Guid OutboxId, string Status);

public sealed record CreateInboxNotificationRequest(Guid UserId, string Category, string Title, string Body);

public sealed record NotificationPreferencesRequest(bool EmailEnabled, bool PushEnabled, bool InAppEnabled, Dictionary<string, bool> Categories);
public sealed record NotificationPreferencesResponse(bool EmailEnabled, bool PushEnabled, bool InAppEnabled, Dictionary<string, bool> Categories);
