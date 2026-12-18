using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Crm;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateLeadRequest(Guid BranchId, Guid AssignedEmployeeId, string CompanyName,
    string ContactName, string? Email, string? Phone, string Source, string? Notes);
public sealed record ChangeLeadStatusRequest(string Status);
public sealed record CreateLeadFollowUpRequest(Guid EmployeeId, DateTimeOffset ScheduledAt, string Notes);

public static class CrmLeadEndpoints
{
    public static IEndpointRouteBuilder MapCrmLeadEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1/leads").RequireAuthorization("permission:visit.manage");
        group.MapGet("/", List);
        group.MapPost("/", Create);
        group.MapPatch("/{leadId:guid}/status", ChangeStatus);
        group.MapGet("/{leadId:guid}/follow-ups", ListFollowUps);
        group.MapPost("/{leadId:guid}/follow-ups", CreateFollowUp);
        return app;
    }

    private static async Task<IResult> List(AppDbContext db, ICurrentActor actor, HttpContext http, LeadStatus? status,
        Guid? employeeId, CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query=db.Leads.AsNoTracking().Where(x=>x.TenantId==tenantId);
        if (branchScope.AllowedBranchIds is not null) query=query.Where(x=>branchScope.AllowedBranchIds.Contains(x.BranchId));
        if(status is not null) query=query.Where(x=>x.Status==status);
        if(employeeId is not null) query=query.Where(x=>x.AssignedEmployeeId==employeeId);
        var items=await (from lead in query
            join employee in db.Employees.AsNoTracking() on new {lead.TenantId, EmployeeId=lead.AssignedEmployeeId} equals new {employee.TenantId, EmployeeId=employee.Id}
            join branch in db.Branches.AsNoTracking() on new {lead.TenantId, lead.BranchId} equals new {branch.TenantId, BranchId=branch.Id}
            orderby lead.CreatedAt descending
            select new {lead.Id,lead.CompanyName,lead.ContactName,lead.Email,lead.Phone,lead.Source,lead.Notes,
                status=lead.Status.ToString(),lead.AssignedEmployeeId,employeeName=employee.FirstName+" "+employee.LastName,
                lead.BranchId,branchName=branch.Name,lead.CreatedAt}).Take(500).ToListAsync(ct);
        return Results.Ok(new {items});
    }

    private static async Task<IResult> Create(CreateLeadRequest request, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, request.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==request.AssignedEmployeeId &&
            x.TenantId==tenantId && x.BranchId==request.BranchId && x.Status==EmploymentStatus.Active,ct);
        if(employee is null) return Results.NotFound();
        try
        {
            var lead=new Lead(tenantId,request.BranchId,employee.Id,request.CompanyName,request.ContactName,
                request.Email,request.Phone,request.Source,request.Notes??"");
            db.Leads.Add(lead); await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId,userId,"crm.lead.created","crm_lead",lead.Id.ToString(),http.TraceIdentifier,ct);
            return Results.Created($"/api/v1/leads/{lead.Id}",new {lead.Id,lead.CompanyName,lead.ContactName,status=lead.Status.ToString()});
        }
        catch(ArgumentException ex) { return Results.BadRequest(new {code="validation",message=ex.Message}); }
    }

    private static async Task<IResult> ChangeStatus(Guid leadId, ChangeLeadStatusRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if(!Enum.TryParse<LeadStatus>(request.Status,true,out var status)||!Enum.IsDefined(status))
            return Results.BadRequest(new {code="invalid_status",message="Status must be New, Qualified, Contacted, Converted or Lost."});
        var lead=await db.Leads.FirstOrDefaultAsync(x=>x.Id==leadId&&x.TenantId==tenantId,ct);
        if(lead is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, lead.BranchId, ct)).Allowed) return Results.NotFound();
        try { lead.ChangeStatus(status); await db.SaveChangesAsync(ct); }
        catch(InvalidOperationException) { return Results.Conflict(new {code="closed_lead",message="Converted or lost leads cannot be changed."}); }
        await audit.WriteAsync(tenantId,userId,"crm.lead.status_changed","crm_lead",lead.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Ok(new {lead.Id,status=lead.Status.ToString()});
    }

    private static async Task<IResult> ListFollowUps(Guid leadId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId) return Results.Forbid();
        var lead = await db.Leads.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==leadId&&x.TenantId==tenantId,ct);
        if(lead is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, lead.BranchId, ct)).Allowed) return Results.NotFound();
        var items=await db.LeadFollowUps.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.LeadId==leadId)
            .OrderBy(x=>x.ScheduledAt).Select(x=>new{x.Id,x.EmployeeId,x.ScheduledAt,x.Notes,x.Outcome,x.CreatedAt}).ToListAsync(ct);
        return Results.Ok(new {items});
    }

    private static async Task<IResult> CreateFollowUp(Guid leadId, CreateLeadFollowUpRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var lead=await db.Leads.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==leadId&&x.TenantId==tenantId,ct);
        if(lead is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, lead.BranchId, ct)).Allowed) return Results.NotFound();
        var employeeExists=await db.Employees.AnyAsync(x=>x.Id==request.EmployeeId&&x.TenantId==tenantId&&
            x.BranchId==lead.BranchId&&x.Status==EmploymentStatus.Active,ct);
        if(!employeeExists) return Results.NotFound();
        try
        {
            var followUp=new LeadFollowUp(tenantId,leadId,request.EmployeeId,request.ScheduledAt,request.Notes);
            db.LeadFollowUps.Add(followUp); await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId,userId,"crm.lead.follow_up_created","crm_lead_follow_up",followUp.Id.ToString(),http.TraceIdentifier,ct);
            return Results.Created($"/api/v1/leads/{leadId}/follow-ups/{followUp.Id}",new {followUp.Id,followUp.EmployeeId,followUp.ScheduledAt,followUp.Notes});
        }
        catch(ArgumentException ex) { return Results.BadRequest(new {code="validation",message=ex.Message}); }
    }
}
