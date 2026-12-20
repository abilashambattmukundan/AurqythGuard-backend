using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class PlatformSupportEndpoints
{
    public static IEndpointRouteBuilder MapPlatformSupportEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/v1/platform/support").RequireAuthorization("platform-admin");
        platform.MapGet("/tickets", ListTickets);
        platform.MapGet("/tickets/{ticketId:guid}", GetTicket);
        return app;
    }

    private static async Task<IResult> ListTickets(
        PlatformDbContext db,
        Guid? tenantId,
        string? status,
        string? priority,
        string? search,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        var pageNumber = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 25, 1, 100);
        var query = db.SupportTickets.AsNoTracking();

        if (tenantId is Guid selectedTenant)
            query = query.Where(x => x.TenantId == selectedTenant);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(priority))
            query = query.Where(x => x.Priority == priority.Trim());
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Subject.Contains(term) || x.Category.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.UpdatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * size)
            .Take(size)
            .Join(db.Tenants.AsNoTracking(), ticket => ticket.TenantId, tenant => tenant.Id,
                (ticket, tenant) => new { ticket, tenant })
            .Join(db.Branches.AsNoTracking(), item => new { item.ticket.TenantId, item.ticket.BranchId },
                branch => new { branch.TenantId, BranchId = branch.Id },
                (item, branch) => new
                {
                    item.ticket.Id,
                    item.ticket.TenantId,
                    tenantName = item.tenant.Name,
                    tenantCode = item.tenant.Code,
                    branchName = branch.Name,
                    item.ticket.Subject,
                    item.ticket.Category,
                    item.ticket.Priority,
                    item.ticket.Status,
                    item.ticket.RequesterUserId,
                    item.ticket.AssignedToUserId,
                    item.ticket.CreatedAt,
                    item.ticket.UpdatedAt
                })
            .ToListAsync(ct);

        return Results.Ok(new { page = pageNumber, pageSize = size, total, items });
    }

    private static async Task<IResult> GetTicket(Guid ticketId, PlatformDbContext db, CancellationToken ct)
    {
        var ticket = await db.SupportTickets.AsNoTracking()
            .Where(x => x.Id == ticketId)
            .Join(db.Tenants.AsNoTracking(), item => item.TenantId, tenant => tenant.Id,
                (item, tenant) => new { item, tenant })
            .Join(db.Branches.AsNoTracking(), item => new { item.item.TenantId, item.item.BranchId },
                branch => new { branch.TenantId, BranchId = branch.Id },
                (item, branch) => new
                {
                    item.item.Id,
                    item.item.TenantId,
                    tenantName = item.tenant.Name,
                    tenantCode = item.tenant.Code,
                    branchName = branch.Name,
                    item.item.Subject,
                    item.item.Description,
                    item.item.Category,
                    item.item.Priority,
                    item.item.Status,
                    item.item.RequesterUserId,
                    item.item.RequesterEmployeeId,
                    item.item.AssignedToUserId,
                    item.item.ResolvedAt,
                    item.item.ClosedAt,
                    item.item.CreatedAt,
                    item.item.UpdatedAt
                })
            .FirstOrDefaultAsync(ct);

        if (ticket is null) return Results.NotFound();

        // Platform support deliberately excludes tenant-internal messages.
        var messages = await db.SupportTicketMessages.AsNoTracking()
            .Where(x => x.TicketId == ticketId && x.TenantId == ticket.TenantId && !x.IsInternal)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new { x.Id, x.AuthorUserId, x.Body, x.CreatedAt })
            .ToListAsync(ct);

        return Results.Ok(new { ticket, messages });
    }
}
