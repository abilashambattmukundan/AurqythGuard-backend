using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class BranchAccessEndpoints
{
    public static IEndpointRouteBuilder MapBranchAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/users/{userId:guid}/branch-access", List)
            .RequireAuthorization("permission:branch.access.manage");
        api.MapPost("/users/{userId:guid}/branch-access", Grant)
            .RequireAuthorization("permission:branch.access.manage");
        api.MapDelete("/users/{userId:guid}/branch-access/{branchId:guid}", Revoke)
            .RequireAuthorization("permission:branch.access.manage");
        return app;
    }

    private static async Task<IResult> List(Guid userId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!await db.Users.AnyAsync(x => x.Id == userId && x.TenantId == actor.TenantId, ct))
            return Results.NotFound();
        var items = await db.UserBranchAccesses.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.UserId == userId && x.RevokedAt == null)
            .OrderBy(x => x.BranchId)
            .Select(x => new { x.BranchId, x.GrantedByUserId, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { userId, items });
    }

    private static async Task<IResult> Grant(Guid userId, GrantBranchAccessRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var target = await db.Users.AsNoTracking()
            .Where(x => x.Id == userId && x.TenantId == actor.TenantId && x.IsActive)
            .Select(x => new { x.Id, x.EmployeeId })
            .FirstOrDefaultAsync(ct);
        if (target is null || !await db.Employees.AnyAsync(x => x.Id == target.EmployeeId &&
            x.TenantId == actor.TenantId && x.Status == AurqythGuard.Domain.Employees.EmploymentStatus.Active, ct))
            return Results.NotFound();
        if (!await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == actor.TenantId && x.IsActive, ct))
            return Results.NotFound();
        if (await db.UserBranchAccesses.AnyAsync(x => x.TenantId == actor.TenantId &&
            x.UserId == userId && x.BranchId == request.BranchId && x.RevokedAt == null, ct))
            return Results.Conflict(new ApiError("branch_access_exists", "User already has active access to this branch.", null));

        var assignment = new UserBranchAccess(actor.TenantId.Value, userId, request.BranchId, actor.UserId.Value);
        db.UserBranchAccesses.Add(assignment);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Results.Conflict(new ApiError("branch_access_exists", "User already has active access to this branch.", null));
        }
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "branch.access.granted", "user_branch_access",
            assignment.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/users/{userId}/branch-access/{request.BranchId}",
            new { assignment.Id, assignment.UserId, assignment.BranchId, assignment.GrantedByUserId, assignment.CreatedAt });
    }

    private static async Task<IResult> Revoke(Guid userId, Guid branchId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var assignment = await db.UserBranchAccesses.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId &&
            x.UserId == userId && x.BranchId == branchId && x.RevokedAt == null, ct);
        if (assignment is null) return Results.NotFound();
        assignment.Revoke(actor.UserId.Value, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "branch.access.revoked", "user_branch_access",
            assignment.Id.ToString(), http.TraceIdentifier, ct);
        return Results.NoContent();
    }
}

public sealed record GrantBranchAccessRequest(Guid BranchId);
