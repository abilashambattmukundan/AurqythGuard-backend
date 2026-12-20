using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateWorkModePolicyRequest(Guid? BranchId, Guid? EmployeeId, string Mode,
    int RemoteDaysPerWeek, DateOnly EffectiveFrom, DateOnly? EffectiveTo, string Reason);

public static class WorkModePolicyEndpoints
{
    public static IEndpointRouteBuilder MapWorkModePolicyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/work-mode-policies").RequireAuthorization("permission:schedule.manage");
        group.MapGet("/", List);
        group.MapPost("/", Create);
        return app;
    }

    private static async Task<IResult> List(AppDbContext db, ICurrentActor actor, HttpContext http, Guid? branchId,
        Guid? employeeId, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query = db.WorkModePolicies.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (branchScope.AllowedBranchIds is not null)
            query = query.Where(x =>
                (x.BranchId != null && branchScope.AllowedBranchIds.Contains(x.BranchId.Value)) ||
                (x.EmployeeId != null && db.Employees.Any(e => e.Id == x.EmployeeId && e.TenantId == tenantId &&
                    branchScope.AllowedBranchIds.Contains(e.BranchId))));
        if (branchId is not null) query = query.Where(x => x.BranchId == branchId || x.EmployeeId != null && db.Employees.Any(e => e.Id == x.EmployeeId && e.BranchId == branchId));
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId);
        var items = await query.OrderByDescending(x => x.EffectiveFrom).Take(500)
            .Select(x => new { x.Id, x.BranchId, x.EmployeeId, mode = x.Mode.ToString(),
                x.RemoteDaysPerWeek, x.EffectiveFrom, x.EffectiveTo, x.Reason, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> Create(CreateWorkModePolicyRequest request, AppDbContext db,
        ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (!Enum.TryParse<WorkMode>(request.Mode, true, out var mode) || !Enum.IsDefined(mode))
            return Results.BadRequest(new { code = "invalid_mode", message = "Mode must be OnSite, Remote or Hybrid." });
        if (request.BranchId is not null && !await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == tenantId, ct))
            return Results.NotFound();
        if (request.BranchId is Guid requestedBranch &&
            !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, requestedBranch, ct)).Allowed)
            return Results.NotFound();
        if (request.EmployeeId is not null)
        {
            var employeeBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == request.EmployeeId && x.TenantId == tenantId)
                .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (employeeBranchId is null || (request.BranchId is not null && employeeBranchId != request.BranchId) ||
                !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, employeeBranchId, ct)).Allowed)
                return Results.NotFound();
        }
        else if (request.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))
            return Results.Forbid();
        try
        {
            var policy = new WorkModePolicy(tenantId, request.BranchId, request.EmployeeId, mode,
                request.RemoteDaysPerWeek, request.EffectiveFrom, request.EffectiveTo, request.Reason, userId);
            db.WorkModePolicies.Add(policy);
            await db.SaveChangesAsync(ct);
            return Results.Created("/api/v1/work-mode-policies", new { policy.Id, policy.BranchId,
                policy.EmployeeId, mode = policy.Mode.ToString(), policy.RemoteDaysPerWeek,
                policy.EffectiveFrom, policy.EffectiveTo, policy.Reason });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "validation", message = ex.Message });
        }
    }
}
