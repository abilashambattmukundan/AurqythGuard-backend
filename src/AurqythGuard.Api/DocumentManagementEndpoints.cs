using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class DocumentManagementEndpoints
{
    public static IEndpointRouteBuilder MapDocumentManagementEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/document-templates", ListTemplates).RequireAuthorization("permission:documents.read");
        api.MapPost("/document-templates", CreateTemplate).RequireAuthorization("permission:documents.manage");
        api.MapPost("/document-templates/{templateId:guid}/deactivate", DeactivateTemplate).RequireAuthorization("permission:documents.manage");
        api.MapPost("/employees/{employeeId:guid}/document-assignments", AssignDocument).RequireAuthorization("permission:documents.manage");
        api.MapGet("/document-assignments", ListAssignments).RequireAuthorization("permission:documents.read");
        api.MapGet("/document-assignments/me", ListMyAssignments).RequireAuthorization();
        api.MapPost("/document-assignments/{assignmentId:guid}/acknowledge", Acknowledge).RequireAuthorization();
        api.MapPost("/document-assignments/{assignmentId:guid}/archive", Archive).RequireAuthorization("permission:documents.manage");
        api.MapPost("/documents/retention/execute", ExecuteRetention).RequireAuthorization("permission:documents.manage");
        return app;
    }

    private static async Task<IResult> ListTemplates(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var items = await db.DocumentTemplates.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId)
            .OrderBy(x => x.Code).ThenByDescending(x => x.VersionNumber)
            .Select(x => new { x.Id, x.Code, x.Title, version = x.VersionNumber, x.RetentionDays, x.RequiresSignature, x.IsActive, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateTemplate(CreateDocumentTemplateRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var code = request.Code?.Trim().ToUpperInvariant() ?? "";
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(request.Title) ||
            string.IsNullOrWhiteSpace(request.Content) || request.RetentionDays is < 1 or > 36500 || request.Version < 1 || code.Length > 64 || request.Title.Trim().Length > 200 || request.Content.Length > 100_000)
            return Results.BadRequest(new ApiError("invalid_document_template", "Code, title, content, positive version and retention days are required.", null));

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var latest = await db.DocumentTemplates.Where(x => x.TenantId == actor.TenantId && x.Code == code)
            .OrderByDescending(x => x.VersionNumber).FirstOrDefaultAsync(ct);
        var expectedVersion = (latest?.VersionNumber ?? 0) + 1;
        if (request.Version != expectedVersion)
            return Results.Conflict(new ApiError("document_version_sequence", $"The next immutable template version must be {expectedVersion}.", null));

        var active = await db.DocumentTemplates.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.Code == code && x.IsActive, ct);
        var template = new DocumentTemplate(actor.TenantId.Value, code, request.Title, request.Version,
            request.Content, request.RetentionDays, request.RequiresSignature);
        try
        {
            if (active is not null)
            {
                active.Deactivate();
                await db.SaveChangesAsync(ct);
            }
            db.DocumentTemplates.Add(template);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("document_version_race", "Another template version was created concurrently. Refresh the template register and retry with the next version.", null));
        }
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document_template.created", "document_template", template.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/document-templates/{template.Id}",
            new { template.Id, template.Code, template.Title, version = template.VersionNumber, template.RetentionDays, template.RequiresSignature, template.IsActive });
    }

    private static async Task<IResult> DeactivateTemplate(Guid templateId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var template = await db.DocumentTemplates.FirstOrDefaultAsync(x => x.Id == templateId && x.TenantId == actor.TenantId, ct);
        if (template is null) return Results.NotFound();
        if (!template.IsActive) return Results.Ok(new { template.Id, template.IsActive });
        template.Deactivate();
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document_template.deactivated", "document_template", template.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { template.Id, template.IsActive });
    }

    private static async Task<IResult> AssignDocument(Guid employeeId, AssignDocumentRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId && x.TenantId == actor.TenantId, ct);
        if (employee is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var template = await db.DocumentTemplates.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.TemplateId && x.TenantId == actor.TenantId && x.IsActive, ct);
        if (template is null) return Results.NotFound();
        if (request.DueAt is not null && request.DueAt <= DateTimeOffset.UtcNow)
            return Results.BadRequest(new ApiError("invalid_due_date", "Due date must be in the future.", null));
        var assignment = new EmployeeDocumentAssignment(actor.TenantId.Value, employee.BranchId, employeeId, template, request.DueAt);
        db.DocumentAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document.assigned", "document_assignment", assignment.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/document-assignments/{assignment.Id}",
            new { assignment.Id, assignment.BranchId, assignment.EmployeeId, assignment.TemplateId, assignment.Title, version = assignment.TemplateVersion, assignment.AssignedAt, assignment.DueAt, assignment.RetentionUntil, assignment.State });
    }

    private static async Task<IResult> ListAssignments(AppDbContext db, ICurrentActor actor, HttpContext http, string? state, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.DocumentAssignments.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(x => x.State == state);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.AssignedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.BranchId, x.EmployeeId, x.Title, x.TemplateCode, version = x.TemplateVersion, x.AssignedAt, x.DueAt, x.RetentionUntil, x.State, x.AcknowledgedAt, x.ArchivedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> ListMyAssignments(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var items = await db.DocumentAssignments.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderByDescending(x => x.AssignedAt)
            .Select(x => new { x.Id, x.Title, x.TemplateCode, version = x.TemplateVersion, x.ContentSnapshot, x.AssignedAt, x.DueAt, x.RetentionUntil, x.State, x.AcknowledgedAt, x.SignatoryName })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> Acknowledge(Guid assignmentId, AcknowledgeDocumentRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null || actor.UserId is null) return Results.Forbid();
        var assignment = await db.DocumentAssignments.FirstOrDefaultAsync(x =>
            x.Id == assignmentId && x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId, ct);
        if (assignment is null) return Results.NotFound();
        try { assignment.Acknowledge(actor.UserId.Value, request.SignatoryName, request.AcknowledgementText); await db.SaveChangesAsync(ct); }
        catch (ArgumentException) { return Results.BadRequest(new ApiError("invalid_acknowledgement", "A signatory name and acknowledgement statement are required.", null)); }
        catch (InvalidOperationException) { return Results.Conflict(new ApiError("document_not_acknowledgeable", "This document is no longer awaiting acknowledgement.", null)); }
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document.acknowledged", "document_assignment", assignment.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { assignment.Id, assignment.State, assignment.AcknowledgedAt, assignment.SignatoryName, assignment.SignatureEvidenceHash });
    }

    private static async Task<IResult> Archive(Guid assignmentId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var assignment = await db.DocumentAssignments.FirstOrDefaultAsync(x => x.Id == assignmentId && x.TenantId == actor.TenantId, ct);
        if (assignment is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, assignment.TenantId, assignment.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        try { assignment.Archive(DateTimeOffset.UtcNow); await db.SaveChangesAsync(ct); }
        catch (InvalidOperationException) { return Results.Conflict(new ApiError("retention_not_expired", "The document cannot be archived before its retention period expires.", null)); }
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document.archived", "document_assignment", assignment.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { assignment.Id, assignment.State, assignment.ArchivedAt });
    }

    private static async Task<IResult> ExecuteRetention(AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var now = DateTimeOffset.UtcNow;
        var dueQuery = db.DocumentAssignments.Where(x => x.TenantId == actor.TenantId &&
            x.State != "Archived" && x.RetentionUntil <= now);
        if (branchScope.AllowedBranchIds is not null)
            dueQuery = dueQuery.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var due = await dueQuery.OrderBy(x => x.RetentionUntil).Take(500).ToListAsync(ct);
        foreach (var assignment in due) assignment.Archive(now);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "document.retention.executed", "document_assignment_batch", due.Count.ToString(), http.TraceIdentifier, ct);
        var remainingQuery = db.DocumentAssignments.AsNoTracking().Where(x => x.TenantId == actor.TenantId &&
            x.State != "Archived" && x.RetentionUntil <= now);
        if (branchScope.AllowedBranchIds is not null)
            remainingQuery = remainingQuery.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var remainingDue = await remainingQuery.CountAsync(ct);
        return Results.Ok(new { archived = due.Count, executedAt = now, remainingDue });
    }
}

public sealed record CreateDocumentTemplateRequest(string Code, string Title, int Version, string Content, int RetentionDays, bool RequiresSignature);
public sealed record AssignDocumentRequest(Guid TemplateId, DateTimeOffset? DueAt);
public sealed record AcknowledgeDocumentRequest(string SignatoryName, string AcknowledgementText);
