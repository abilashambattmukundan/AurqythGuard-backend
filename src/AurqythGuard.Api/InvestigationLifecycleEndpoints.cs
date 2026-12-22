using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Support;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class InvestigationLifecycleEndpoints
{
    public static IEndpointRouteBuilder MapInvestigationLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/support/investigations/{investigationId:guid}/risk-signals", ListRiskSignals).RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigations/{investigationId:guid}/risk-signals", CreateRiskSignal).RequireAuthorization("permission:support.investigate");
        api.MapPatch("/support/investigations/{investigationId:guid}/risk-signals/{signalId:guid}/review", ReviewRiskSignal).RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigations/{investigationId:guid}/explanation-requests", CreateExplanationRequest).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigations/{investigationId:guid}/explanation-requests", ListExplanationRequests).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigation-explanations/me", ListMyExplanationRequests).RequireAuthorization();
        api.MapPost("/support/investigation-explanations/{requestId:guid}/response", RespondToExplanationRequest).RequireAuthorization();
        api.MapPost("/support/investigations/{investigationId:guid}/customer-confirmations", CreateCustomerConfirmation).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigations/{investigationId:guid}/customer-confirmations", ListCustomerConfirmations).RequireAuthorization("permission:support.investigate");
        api.MapGet("/customer/investigation-confirmations", ListMyCustomerConfirmations).RequireAuthorization("customer-portal");
        api.MapPost("/customer/investigation-confirmations/{requestId:guid}/response", RespondToCustomerConfirmation).RequireAuthorization("customer-portal");
        api.MapGet("/support/investigations/{investigationId:guid}/appeals", ListAppeals).RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigations/{investigationId:guid}/appeals", SubmitAppeal).RequireAuthorization();
        api.MapPost("/support/investigation-appeals/{appealId:guid}/review", ReviewAppeal).RequireAuthorization("permission:support.investigate");
        api.MapGet("/support/investigation-appeals/me", ListMyAppeals).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListRiskSignals(Guid investigationId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        var items = await db.InvestigationRiskSignals.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.InvestigationId == investigationId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Category, x.Severity, x.Description, x.Source, status = x.Status.ToString(), x.ReviewedByUserId, x.ReviewedAt, x.ReviewNote, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateRiskSignal(Guid investigationId, CreateRiskSignalRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        if (investigation.Status == "Closed")
            return Results.Conflict(new ApiError("investigation_closed", "Reopen the investigation before creating new lifecycle work.", http.TraceIdentifier));
        try
        {
            var signal = new InvestigationRiskSignal(investigation.TenantId, investigation.Id, investigation.BranchId,
                request.Category, request.Severity, request.Description, request.Source);
            db.InvestigationRiskSignals.Add(signal);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(investigation.TenantId, actor.UserId, "support.investigation.risk_signal_created", "investigation_risk_signal", signal.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/support/investigations/{investigation.Id}/risk-signals", new { signal.Id, signal.Category, signal.Severity, signal.Description, signal.Source, status = signal.Status.ToString(), signal.CreatedAt });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_risk_signal", ex.Message, null)); }
    }

    private static async Task<IResult> ReviewRiskSignal(Guid investigationId, Guid signalId, ReviewRiskSignalRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var signal = await db.InvestigationRiskSignals.FirstOrDefaultAsync(x => x.Id == signalId && x.TenantId == actor.TenantId && x.InvestigationId == investigationId, ct);
        if (signal is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, signal.TenantId, signal.BranchId, ct)).Allowed) return Results.NotFound();
        try { signal.Review(actor.UserId.Value, request.Action, request.Note); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_risk_signal_review", ex.Message, null)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_risk_signal_transition", ex.Message, null)); }
        await audit.WriteAsync(signal.TenantId, actor.UserId, "support.investigation.risk_signal_reviewed", "investigation_risk_signal", signal.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { signal.Id, status = signal.Status.ToString(), signal.ReviewedAt, signal.ReviewNote });
    }


    private static async Task<IResult> ListExplanationRequests(Guid investigationId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        await ExpireExplanationRequests(db, actor.TenantId!.Value, DateTimeOffset.UtcNow, investigationId: investigationId, ct: ct);
        var items = await db.InvestigationExplanationRequests.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.InvestigationId == investigationId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.EmployeeId, x.Question, x.DueAt, status = x.Status.ToString(), x.Response, x.RespondedAt, x.CancelledByUserId, x.CancelledAt, x.CancellationReason, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ListCustomerConfirmations(Guid investigationId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        await ExpireCustomerConfirmations(db, actor.TenantId!.Value, DateTimeOffset.UtcNow, investigationId: investigationId, ct: ct);
        var items = await db.InvestigationCustomerConfirmations.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.InvestigationId == investigationId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.CustomerId, x.Question, x.DueAt, status = x.Status.ToString(), x.Confirmed, x.Response, x.RespondedAt, x.CancelledByUserId, x.CancelledAt, x.CancellationReason, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateExplanationRequest(Guid investigationId, CreateInvestigationRequestForPerson request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        if (investigation.Status == "Closed")
            return Results.Conflict(new ApiError("investigation_closed", "Reopen the investigation before creating new lifecycle work.", http.TraceIdentifier));
        var employee = await db.Employees.AsNoTracking().AnyAsync(x => x.Id == request.PersonId && x.TenantId == actor.TenantId && x.BranchId == investigation.BranchId, ct);
        if (!employee) return Results.BadRequest(new ApiError("invalid_employee", "The requested employee must belong to this investigation branch.", null));
        try
        {
            var item = new InvestigationExplanationRequest(investigation.TenantId, investigation.Id, request.PersonId, actor.UserId.Value, request.Question, request.DueAt);
            db.InvestigationExplanationRequests.Add(item); await db.SaveChangesAsync(ct);
            await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.explanation_requested", "investigation_explanation_request", item.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/support/investigation-explanations/me", new { item.Id, item.InvestigationId, item.EmployeeId, item.Question, item.DueAt, status = item.Status.ToString() });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_explanation_request", ex.Message, null)); }
    }

    private static async Task<IResult> ListMyExplanationRequests(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        await ExpireExplanationRequests(db, actor.TenantId!.Value, DateTimeOffset.UtcNow, employeeId: actor.EmployeeId, ct: ct);
        var items = await db.InvestigationExplanationRequests.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.InvestigationId, x.Question, x.DueAt, status = x.Status.ToString(), x.Response, x.RespondedAt, x.CreatedAt, x.CancelledAt, x.CancellationReason })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> RespondToExplanationRequest(Guid requestId, SubmitInvestigationResponseRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        await ExpireExplanationRequests(db, actor.TenantId.Value, DateTimeOffset.UtcNow, employeeId: actor.EmployeeId, ct: ct);
        var item = await db.InvestigationExplanationRequests.FirstOrDefaultAsync(x => x.Id == requestId && x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId, ct);
        if (item is null) return Results.NotFound();
        try { item.Respond(actor.EmployeeId.Value, request.Response); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_explanation", ex.Message, null)); }
        catch (InvalidOperationException ex)
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(new ApiError("response_already_processed", "The request changed concurrently. Refresh and review its current status.", null)); }
            return Results.Conflict(new ApiError("explanation_closed", ex.Message, null));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new ApiError("response_already_processed", "The request changed concurrently. Refresh and review its current status.", null));
        }
        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.explanation_submitted", "investigation_explanation_request", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, status = item.Status.ToString(), item.RespondedAt });
    }

    private static async Task<IResult> CreateCustomerConfirmation(Guid investigationId, CreateInvestigationRequestForPerson request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        if (investigation.Status == "Closed")
            return Results.Conflict(new ApiError("investigation_closed", "Reopen the investigation before creating new lifecycle work.", http.TraceIdentifier));
        var customer = await db.Customers.AsNoTracking().AnyAsync(x => x.Id == request.PersonId && x.TenantId == actor.TenantId, ct);
        if (!customer) return Results.BadRequest(new ApiError("invalid_customer", "The customer must belong to this tenant.", null));
        try
        {
            var item = new InvestigationCustomerConfirmation(investigation.TenantId, investigation.Id, request.PersonId, actor.UserId.Value, request.Question, request.DueAt);
            db.InvestigationCustomerConfirmations.Add(item); await db.SaveChangesAsync(ct);
            await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.customer_confirmation_requested", "investigation_customer_confirmation", item.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/customer/investigation-confirmations", new { item.Id, item.InvestigationId, item.CustomerId, item.Question, item.DueAt, status = item.Status.ToString() });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_customer_confirmation", ex.Message, null)); }
    }

    private static async Task<IResult> ListMyCustomerConfirmations(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.CustomerId is null) return Results.Forbid();
        await ExpireCustomerConfirmations(db, actor.TenantId!.Value, DateTimeOffset.UtcNow, customerId: actor.CustomerId, ct: ct);
        var items = await db.InvestigationCustomerConfirmations.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.CustomerId == actor.CustomerId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Question, x.DueAt, status = x.Status.ToString(), x.Confirmed, x.Response, x.RespondedAt, x.CreatedAt, x.CancelledAt, x.CancellationReason })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> RespondToCustomerConfirmation(Guid requestId, SubmitCustomerConfirmationResponseRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.CustomerId is null) return Results.Forbid();
        await ExpireCustomerConfirmations(db, actor.TenantId.Value, DateTimeOffset.UtcNow, customerId: actor.CustomerId, ct: ct);
        var item = await db.InvestigationCustomerConfirmations.FirstOrDefaultAsync(x => x.Id == requestId && x.TenantId == actor.TenantId && x.CustomerId == actor.CustomerId, ct);
        if (item is null) return Results.NotFound();
        try { item.Respond(actor.CustomerId.Value, request.Confirmed, request.Response); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_confirmation_response", ex.Message, null)); }
        catch (InvalidOperationException ex)
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(new ApiError("response_already_processed", "The request changed concurrently. Refresh and review its current status.", null)); }
            return Results.Conflict(new ApiError("confirmation_closed", ex.Message, null));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new ApiError("response_already_processed", "The request changed concurrently. Refresh and review its current status.", null));
        }
        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.customer_confirmation_submitted", "investigation_customer_confirmation", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, item.Confirmed, status = item.Status.ToString(), item.RespondedAt });
    }

    private static async Task<IResult> SubmitAppeal(Guid investigationId, SubmitInvestigationAppealRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        var employee = await db.Employees.AsNoTracking().AnyAsync(x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == investigation.BranchId, ct);
        if (!employee) return Results.NotFound();
        var finding = await db.SupportInvestigationEntries.AsNoTracking().AnyAsync(x => x.Id == request.FindingEntryId &&
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId && x.EntryType == "Finding", ct);
        if (!finding) return Results.BadRequest(new ApiError("finding_required", "An appeal must reference a finding in this investigation.", null));
        try
        {
            var appeal = new InvestigationAppeal(actor.TenantId.Value, investigation.Id, request.FindingEntryId, actor.EmployeeId.Value, request.Grounds);
            db.InvestigationAppeals.Add(appeal); await db.SaveChangesAsync(ct);
            await audit.WriteAsync(appeal.TenantId, actor.UserId, "support.investigation.appeal_submitted", "investigation_appeal", appeal.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/support/investigations/{investigation.Id}/appeals", new { appeal.Id, appeal.FindingEntryId, status = appeal.Status.ToString(), appeal.CreatedAt });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_appeal", ex.Message, null)); }
    }

    private static async Task<IResult> ListAppeals(Guid investigationId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        var investigation = await FindInvestigation(db, actor, investigationId, ct);
        if (investigation is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        var items = await db.InvestigationAppeals.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.InvestigationId == investigationId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.FindingEntryId, x.EmployeeId, x.Grounds, status = x.Status.ToString(), x.ReviewedByUserId, x.ReviewedAt, x.ReviewNote, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }


    private static async Task<IResult> ListMyAppeals(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var items = await db.InvestigationAppeals.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.InvestigationId, x.FindingEntryId, x.Grounds, status = x.Status.ToString(), x.ReviewedAt, x.ReviewNote, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ReviewAppeal(Guid appealId, ReviewInvestigationAppealRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var appeal = await db.InvestigationAppeals.FirstOrDefaultAsync(x => x.Id == appealId && x.TenantId == actor.TenantId, ct);
        if (appeal is null) return Results.NotFound();
        var investigation = await FindInvestigation(db, actor, appeal.InvestigationId, ct);
        if (investigation is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed) return Results.NotFound();
        try { appeal.Review(actor.UserId.Value, request.Decision, request.Note); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_appeal_review", ex.Message, null)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("appeal_already_reviewed", ex.Message, null)); }
        await audit.WriteAsync(appeal.TenantId, actor.UserId, "support.investigation.appeal_reviewed", "investigation_appeal", appeal.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { appeal.Id, status = appeal.Status.ToString(), appeal.ReviewedAt, appeal.ReviewNote });
    }


    private static Task<int> ExpireExplanationRequests(AppDbContext db, Guid tenantId, DateTimeOffset now,
        Guid? employeeId = null, Guid? investigationId = null, CancellationToken ct = default)
    {
        var query = db.InvestigationExplanationRequests.Where(x =>
            x.TenantId == tenantId && x.Status == InvestigationRequestStatus.Pending && x.DueAt <= now);
        if (employeeId is not null) query = query.Where(x => x.EmployeeId == employeeId);
        if (investigationId is not null) query = query.Where(x => x.InvestigationId == investigationId);
        return query.ExecuteUpdateAsync(setters => setters
            .SetProperty(x => x.Status, InvestigationRequestStatus.Expired)
            .SetProperty(x => x.UpdatedAt, now)
            .SetProperty(x => x.Version, x => x.Version + 1), ct);
    }

    private static Task<int> ExpireCustomerConfirmations(AppDbContext db, Guid tenantId, DateTimeOffset now,
        Guid? customerId = null, Guid? investigationId = null, CancellationToken ct = default)
    {
        var query = db.InvestigationCustomerConfirmations.Where(x =>
            x.TenantId == tenantId && x.Status == InvestigationRequestStatus.Pending && x.DueAt <= now);
        if (customerId is not null) query = query.Where(x => x.CustomerId == customerId);
        if (investigationId is not null) query = query.Where(x => x.InvestigationId == investigationId);
        return query.ExecuteUpdateAsync(setters => setters
            .SetProperty(x => x.Status, InvestigationRequestStatus.Expired)
            .SetProperty(x => x.UpdatedAt, now)
            .SetProperty(x => x.Version, x => x.Version + 1), ct);
    }

    private static Task<SupportInvestigation?> FindInvestigation(AppDbContext db, ICurrentActor actor, Guid id, CancellationToken ct)
    {
        if (actor.TenantId is null) return Task.FromResult<SupportInvestigation?>(null);
        return db.SupportInvestigations.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == actor.TenantId, ct);
    }
}

public sealed record CreateRiskSignalRequest(string Category, string Severity, string Description, string Source);
public sealed record ReviewRiskSignalRequest(string Action, string Note);
public sealed record CreateInvestigationRequestForPerson(Guid PersonId, string Question, DateTimeOffset DueAt);
public sealed record SubmitInvestigationResponseRequest(string Response);
public sealed record SubmitCustomerConfirmationResponseRequest(bool Confirmed, string? Response);
public sealed record SubmitInvestigationAppealRequest(Guid FindingEntryId, string Grounds);
public sealed record ReviewInvestigationAppealRequest(string Decision, string Note);
