using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Support;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text;

namespace AurqythGuard.Api;

public static class SupportEndpoints
{
    public static IEndpointRouteBuilder MapSupportEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapPost("/support/tickets", CreateTicket).RequireAuthorization();
        api.MapGet("/support/tickets/me", ListMyTickets).RequireAuthorization();
        api.MapGet("/support/tickets", ListTickets).RequireAuthorization("permission:support.read");
        api.MapGet("/support/tickets/{ticketId:guid}", GetTicket).RequireAuthorization();
        api.MapPost("/support/tickets/{ticketId:guid}/messages", AddMessage).RequireAuthorization();
        api.MapPatch("/support/tickets/{ticketId:guid}/state", ChangeTicketState).RequireAuthorization("permission:support.manage");
        api.MapPatch("/support/tickets/{ticketId:guid}/assignment", AssignTicket).RequireAuthorization("permission:support.manage");
        api.MapPost("/support/tickets/{ticketId:guid}/investigations", CreateInvestigation).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigations", ListInvestigations).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigations/{investigationId:guid}", GetInvestigation).RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigations/{investigationId:guid}/entries", AddInvestigationEntry).RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigations/{investigationId:guid}/evidence", UploadInvestigationEvidence).RequireAuthorization("permission:support.investigate").DisableAntiforgery();
        api.MapGet("/support/investigations/{investigationId:guid}/evidence/{entryId:guid}", DownloadInvestigationEvidence).RequireAuthorization("permission:support.investigate");
        api.MapPatch("/support/investigations/{investigationId:guid}/state", ChangeInvestigationState).RequireAuthorization("permission:support.investigate");
        return app;
    }

    private static async Task<IResult> CreateTicket(CreateSupportTicketRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        Guid? branchId = request.BranchId;
        if (actor.EmployeeId is Guid employeeId)
        {
            var employeeBranchId = await db.Employees.AsNoTracking()
                .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
                .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (employeeBranchId is null) return Results.Forbid();
            if (branchId is not null && branchId != employeeBranchId) return Results.Forbid();
            branchId = employeeBranchId;
        }
        if (branchId is null || branchId == Guid.Empty)
            return Results.BadRequest(new ApiError("branch_required", "A valid branch is required to create a support ticket.", null));
        var branch = await db.Branches.AsNoTracking().AnyAsync(x => x.Id == branchId && x.TenantId == actor.TenantId && x.IsActive, ct);
        if (!branch) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        SupportTicket ticket;
        try { ticket = new SupportTicket(actor.TenantId.Value, branchId.Value, actor.UserId.Value, actor.EmployeeId, request.Subject, request.Description, request.Category, request.Priority ?? "Normal"); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_ticket", ex.Message, null)); }
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(ticket.TenantId, actor.UserId, "support.ticket.created", "support_ticket", ticket.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/support/tickets/{ticket.Id}", new { ticket.Id, ticket.BranchId, ticket.Subject, ticket.Category, ticket.Priority, ticket.Status, ticket.CreatedAt });
    }

    private static async Task<IResult> ListMyTickets(AppDbContext db, ICurrentActor actor, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.SupportTickets.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.RequesterUserId == actor.UserId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.BranchId, x.Subject, x.Category, x.Priority, x.Status, x.AssignedToUserId, x.CreatedAt, x.UpdatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> ListTickets(AppDbContext db, ICurrentActor actor, HttpContext http, string? status, string? priority, Guid? branchId, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.SupportTickets.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(x => x.Priority == priority);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.UpdatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.BranchId, x.RequesterUserId, x.RequesterEmployeeId, x.AssignedToUserId, x.Subject, x.Category, x.Priority, x.Status, x.CreatedAt, x.UpdatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> GetTicket(Guid ticketId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var ticket = await db.SupportTickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ticketId && x.TenantId == actor.TenantId, ct);
        if (ticket is null) return Results.NotFound();
        var canManage = actor.IsAuthenticated && await db.UserRoles.Join(db.RolePermissions, ur => ur.RoleId, rp => rp.RoleId, (ur, rp) => new { ur, rp })
            .Join(db.Permissions, x => x.rp.PermissionId, p => p.Id, (x, p) => new { x.ur, p.Code })
            .AnyAsync(x => x.ur.TenantId == actor.TenantId && x.ur.UserId == actor.UserId && x.Code == "support.read", ct);
        if (canManage)
        {
            var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, ticket.TenantId, ticket.BranchId, ct);
            if (!branchScope.Allowed) return Results.NotFound();
        }
        if (!canManage && ticket.RequesterUserId != actor.UserId) return Results.NotFound();
        var messages = await db.SupportTicketMessages.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.TicketId == ticketId && (canManage || !x.IsInternal))
            .OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.AuthorUserId, x.Body, x.IsInternal, x.CreatedAt }).ToListAsync(ct);
        var investigations = canManage ? await db.SupportInvestigations.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.TicketId == ticketId)
            .Select(x => (object)new { x.Id, x.Title, x.Status, x.CreatedAt }).ToListAsync(ct) : new List<object>();
        return Results.Ok(new { ticket = new { ticket.Id, ticket.BranchId, ticket.RequesterUserId, ticket.AssignedToUserId, ticket.Subject, ticket.Description, ticket.Category, ticket.Priority, ticket.Status, ticket.CreatedAt, ticket.UpdatedAt }, messages, investigations });
    }

    private static async Task<IResult> AddMessage(Guid ticketId, AddSupportMessageRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var ticket = await db.SupportTickets.FirstOrDefaultAsync(x => x.Id == ticketId && x.TenantId == actor.TenantId, ct);
        if (ticket is null) return Results.NotFound();
        var canManage = await db.UserRoles.Join(db.RolePermissions, ur => ur.RoleId, rp => rp.RoleId, (ur, rp) => new { ur, rp })
            .Join(db.Permissions, x => x.rp.PermissionId, p => p.Id, (x, p) => new { x.ur, p.Code })
            .AnyAsync(x => x.ur.TenantId == actor.TenantId && x.ur.UserId == actor.UserId && x.Code == "support.manage", ct);
        if (canManage)
        {
            var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, ticket.TenantId, ticket.BranchId, ct);
            if (!branchScope.Allowed) return Results.NotFound();
        }
        if (!canManage && ticket.RequesterUserId != actor.UserId) return Results.NotFound();
        if (request.IsInternal && !canManage) return Results.Forbid();
        if (ticket.Status is "Closed" && !canManage) return Results.Conflict(new ApiError("ticket_closed", "A closed ticket cannot receive a requester reply.", null));
        SupportTicketMessage message;
        try { message = new SupportTicketMessage(ticket.TenantId, ticket.Id, actor.UserId.Value, request.Body, request.IsInternal); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_message", ex.Message, null)); }
        db.SupportTicketMessages.Add(message);
        var notifyUserId = ticket.RequesterUserId == actor.UserId ? ticket.AssignedToUserId : ticket.RequesterUserId;
        if (notifyUserId is not null && notifyUserId != actor.UserId)
            db.NotificationInbox.Add(new NotificationInboxItem(ticket.TenantId, notifyUserId.Value, null, "Support",
                "New support ticket reply", $"There is a new reply on: {ticket.Subject}"));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(ticket.TenantId, actor.UserId, "support.ticket.message_added", "support_ticket", ticket.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/support/tickets/{ticket.Id}", new { message.Id, message.AuthorUserId, message.Body, message.IsInternal, message.CreatedAt });
    }

    private static async Task<IResult> ChangeTicketState(Guid ticketId, ChangeWorkflowStateRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var ticket = await db.SupportTickets.FirstOrDefaultAsync(x => x.Id == ticketId && x.TenantId == actor.TenantId, ct);
        if (ticket is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, ticket.TenantId, ticket.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        try
        {
            ticket.Transition(request.Action);
            db.NotificationInbox.Add(new NotificationInboxItem(ticket.TenantId, ticket.RequesterUserId, null, "Support",
                "Support ticket updated", $"Your ticket '{ticket.Subject}' is now {ticket.Status}."));
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_ticket_transition", ex.Message, null)); }
        await audit.WriteAsync(ticket.TenantId, actor.UserId, "support.ticket.state_changed", "support_ticket", ticket.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { ticket.Id, ticket.Status, ticket.ResolvedAt, ticket.ClosedAt });
    }

    private static async Task<IResult> AssignTicket(Guid ticketId, AssignSupportTicketRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var ticket = await db.SupportTickets.FirstOrDefaultAsync(x => x.Id == ticketId && x.TenantId == actor.TenantId, ct);
        if (ticket is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, ticket.TenantId, ticket.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        if (request.UserId is not null && !await db.Users.AnyAsync(x => x.Id == request.UserId && x.TenantId == actor.TenantId && x.IsActive, ct)) return Results.BadRequest(new ApiError("invalid_assignee", "Assignee must be an active user in this tenant.", null));
        ticket.Assign(request.UserId);
        if (request.UserId is not null && request.UserId != actor.UserId)
            db.NotificationInbox.Add(new NotificationInboxItem(ticket.TenantId, request.UserId.Value, null, "Support",
                "Support ticket assigned", $"A support ticket has been assigned to you: {ticket.Subject}"));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(ticket.TenantId, actor.UserId, "support.ticket.assigned", "support_ticket", ticket.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { ticket.Id, ticket.AssignedToUserId });
    }

    private static async Task<IResult> CreateInvestigation(Guid ticketId, CreateInvestigationRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var ticket = await db.SupportTickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ticketId && x.TenantId == actor.TenantId, ct);
        if (ticket is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, ticket.TenantId, ticket.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        SupportInvestigation investigation;
        try { investigation = new SupportInvestigation(ticket.TenantId, ticket.BranchId, ticket.Id, actor.UserId.Value, request.Title, request.Summary); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_investigation", ex.Message, null)); }
        db.SupportInvestigations.Add(investigation); await db.SaveChangesAsync(ct);
        await audit.WriteAsync(ticket.TenantId, actor.UserId, "support.investigation.created", "support_investigation", investigation.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/support/investigations/{investigation.Id}", new { investigation.Id, investigation.TicketId, investigation.Title, investigation.Status, investigation.CreatedAt });
    }

    private static async Task<IResult> ListInvestigations(AppDbContext db, ICurrentActor actor, HttpContext http, string? status, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.SupportInvestigations.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.UpdatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.TicketId, x.BranchId, x.Title, x.Status, x.OpenedByUserId, x.CreatedAt, x.UpdatedAt }).ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> GetInvestigation(Guid investigationId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var item = await db.SupportInvestigations.AsNoTracking().Where(x => x.Id == investigationId && x.TenantId == actor.TenantId)
            .Select(x => new { x.Id, x.TicketId, x.BranchId, x.Title, x.Summary, x.Status, x.OpenedByUserId, x.ClosedAt,
                x.ClosureDisposition, x.ClosureRationale, x.ReopenRationale, x.LastLifecycleActorUserId, x.CreatedAt, x.UpdatedAt }).FirstOrDefaultAsync(ct);
        if (item is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, item.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var entries = await db.SupportInvestigationEntries.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.InvestigationId == investigationId)
            .OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.AuthorUserId, x.EntryType, x.Body, x.EvidenceReference, x.CreatedAt }).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var outstandingEmployeeRequests = await db.InvestigationExplanationRequests.AsNoTracking().CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationRequestStatus.Pending && x.DueAt > now, ct);
        var outstandingCustomerConfirmations = await db.InvestigationCustomerConfirmations.AsNoTracking().CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationRequestStatus.Pending && x.DueAt > now, ct);
        var outstandingAppeals = await db.InvestigationAppeals.AsNoTracking().CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationAppealStatus.Submitted, ct);
        return Results.Ok(new { investigation = item, entries, outstandingWork = new {
            employeeExplanations = outstandingEmployeeRequests,
            customerConfirmations = outstandingCustomerConfirmations,
            appeals = outstandingAppeals,
            total = outstandingEmployeeRequests + outstandingCustomerConfirmations + outstandingAppeals
        }});
    }

    private static async Task<IResult> AddInvestigationEntry(Guid investigationId, AddInvestigationEntryRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (await db.SupportInvestigations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == investigationId && x.TenantId == actor.TenantId, ct) is not { } investigation) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        if (request.EntryType == "Evidence")
            return Results.BadRequest(new ApiError("evidence_upload_required", "Create evidence entries through the authenticated evidence upload endpoint.", null));
        SupportInvestigationEntry entry;
        try { entry = new SupportInvestigationEntry(investigation.TenantId, investigation.Id, actor.UserId.Value, request.EntryType, request.Body, request.EvidenceReference); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_investigation_entry", ex.Message, null)); }
        db.SupportInvestigationEntries.Add(entry); await db.SaveChangesAsync(ct);
        await audit.WriteAsync(investigation.TenantId, actor.UserId, "support.investigation.entry_added", "support_investigation", investigation.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/support/investigations/{investigation.Id}", new { entry.Id, entry.EntryType, entry.Body, entry.EvidenceReference, entry.CreatedAt });
    }


    private const long MaxInvestigationEvidenceBytes = 25L * 1024 * 1024;

    private static async Task<IResult> UploadInvestigationEvidence(Guid investigationId,
        [FromForm(Name = "file")] IFormFile? file, [FromForm(Name = "description")] string? description,
        AppDbContext db, ICurrentActor actor, HttpContext http, IEmployeeDocumentStorage storage,
        AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var investigation = await db.SupportInvestigations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == investigationId && x.TenantId == actor.TenantId, ct);
        if (investigation is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        if (file is null || file.Length <= 0 || file.Length > MaxInvestigationEvidenceBytes)
            return Results.BadRequest(new ApiError("invalid_evidence_size", "A non-empty evidence file up to 25 MB is required.", null));
        if (description?.Trim().Length > 5000)
            return Results.BadRequest(new ApiError("invalid_evidence_description", "Evidence description must not exceed 5000 characters.", null));

        var name = Path.GetFileName(file.FileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240)
            return Results.BadRequest(new ApiError("invalid_evidence_name", "The evidence filename must be between 1 and 240 characters.", null));
        var contentType = (file.ContentType ?? string.Empty).ToLowerInvariant();
        if (contentType is not "application/pdf" and not "image/png" and not "image/jpeg")
            return Results.BadRequest(new ApiError("unsupported_evidence_type", "Only PDF, PNG and JPEG evidence files are supported.", null));

        await using var input = new MemoryStream(checked((int)file.Length));
        await file.CopyToAsync(input, ct);
        if (input.Length != file.Length)
            return Results.BadRequest(new ApiError("invalid_evidence_size", "The uploaded evidence length could not be verified.", null));
        input.Position = 0;
        var header = new byte[8];
        var read = await input.ReadAsync(header.AsMemory(0, header.Length), ct);
        var validSignature = contentType switch
        {
            "application/pdf" => read >= 5 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46 && header[4] == 0x2D,
            "image/png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/jpeg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            _ => false
        };
        if (!validSignature)
            return Results.BadRequest(new ApiError("invalid_evidence_signature", "The file content does not match its declared evidence type.", null));
        input.Position = 0;

        string? storageKey = null;
        var persisted = false;
        try
        {
            storageKey = await storage.SaveAsync(input, file.Length, ct);
            var reference = $"storage://{storageKey}|{contentType}|{Convert.ToBase64String(Encoding.UTF8.GetBytes(name))}";
            var body = string.IsNullOrWhiteSpace(description) ? $"Evidence uploaded: {name}" : description.Trim();
            var entry = new SupportInvestigationEntry(investigation.TenantId, investigation.Id, actor.UserId.Value, "Evidence", body, reference);
            db.SupportInvestigationEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            persisted = true;
            await audit.WriteAsync(investigation.TenantId, actor.UserId, "support.investigation.evidence_uploaded",
                "support_investigation_entry", entry.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/support/investigations/{investigation.Id}/evidence/{entry.Id}",
                new { entry.Id, entry.EntryType, entry.Body, fileName = name, contentType, sizeBytes = file.Length, entry.CreatedAt });
        }
        catch
        {
            if (!persisted && !string.IsNullOrWhiteSpace(storageKey))
            {
                try { await storage.DeleteAsync(storageKey, CancellationToken.None); } catch { /* preserve original failure */ }
            }
            throw;
        }
    }

    private static async Task<IResult> DownloadInvestigationEvidence(Guid investigationId, Guid entryId,
        AppDbContext db, ICurrentActor actor, HttpContext http, IEmployeeDocumentStorage storage,
        AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var investigation = await db.SupportInvestigations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == investigationId && x.TenantId == actor.TenantId, ct);
        if (investigation is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        var entry = await db.SupportInvestigationEntries.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == entryId && x.TenantId == actor.TenantId &&
                x.InvestigationId == investigationId && x.EntryType == "Evidence", ct);
        if (entry is null || string.IsNullOrWhiteSpace(entry.EvidenceReference)) return Results.NotFound();
        var parts = entry.EvidenceReference.Split('|', 3);
        if (parts.Length != 3 || !parts[0].StartsWith("storage://", StringComparison.Ordinal)) return Results.NotFound();
        var storageKey = parts[0]["storage://".Length..];
        var contentType = parts[1];
        if (contentType is not "application/pdf" and not "image/png" and not "image/jpeg") return Results.NotFound();
        string fileName;
        try { fileName = Path.GetFileName(Encoding.UTF8.GetString(Convert.FromBase64String(parts[2]))); }
        catch (FormatException) { return Results.NotFound(); }
        if (string.IsNullOrWhiteSpace(fileName)) return Results.NotFound();
        var stream = await storage.OpenReadAsync(storageKey, ct);
        if (stream is null) return Results.NotFound();
        await audit.WriteAsync(investigation.TenantId, actor.UserId, "support.investigation.evidence_downloaded",
            "support_investigation_entry", entry.Id.ToString(), http.TraceIdentifier, ct);
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(stream, contentType, fileName, enableRangeProcessing: false);
    }

    private static async Task<IResult> ChangeInvestigationState(Guid investigationId, ChangeWorkflowStateRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.SupportInvestigations.FirstOrDefaultAsync(x => x.Id == investigationId && x.TenantId == actor.TenantId, ct);
        if (item is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, item.TenantId, item.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        try { item.Transition(request.Action); await db.SaveChangesAsync(ct); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_investigation_transition", ex.Message, null)); }
        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.state_changed", "support_investigation", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, item.Status, item.ClosedAt });
    }
}

public sealed record CreateSupportTicketRequest(Guid? BranchId, string Subject, string Description, string Category, string? Priority = null);
public sealed record AddSupportMessageRequest(string Body, bool IsInternal = false);
public sealed record ChangeWorkflowStateRequest(string Action);
public sealed record AssignSupportTicketRequest(Guid? UserId);
public sealed record CreateInvestigationRequest(string Title, string Summary);
public sealed record AddInvestigationEntryRequest(string EntryType, string Body, string? EvidenceReference = null);
