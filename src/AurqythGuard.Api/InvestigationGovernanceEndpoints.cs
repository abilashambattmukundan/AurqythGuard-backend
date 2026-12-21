using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Support;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class InvestigationGovernanceEndpoints
{
    public static IEndpointRouteBuilder MapInvestigationGovernanceEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapPatch("/support/investigations/{investigationId:guid}/close", CloseInvestigation)
            .RequireAuthorization("permission:support.investigate");
        api.MapPatch("/support/investigations/{investigationId:guid}/reopen", ReopenInvestigation)
            .RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigation-explanations/{requestId:guid}/cancel", CancelExplanationRequest)
            .RequireAuthorization("permission:support.investigate");
        api.MapPost("/support/investigation-confirmations/{requestId:guid}/cancel", CancelCustomerConfirmation)
            .RequireAuthorization("permission:support.investigate");
        return app;
    }

    private static async Task<IResult> CloseInvestigation(Guid investigationId, CloseInvestigationRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.SupportInvestigations.FirstOrDefaultAsync(
            x => x.Id == investigationId && x.TenantId == actor.TenantId, ct);
        if (item is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, item.TenantId, item.BranchId, ct)).Allowed)
            return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var employeePending = await db.InvestigationExplanationRequests.CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationRequestStatus.Pending && x.DueAt > now, ct);
        var customerPending = await db.InvestigationCustomerConfirmations.CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationRequestStatus.Pending && x.DueAt > now, ct);
        var appealsPending = await db.InvestigationAppeals.CountAsync(x =>
            x.TenantId == actor.TenantId && x.InvestigationId == investigationId &&
            x.Status == InvestigationAppealStatus.Submitted, ct);
        if (employeePending + customerPending + appealsPending > 0)
            return Results.Conflict(new ApiError("investigation_work_outstanding",
                "Close is blocked while employee explanations, customer confirmations or appeals remain outstanding.",
                http.TraceIdentifier));

        try
        {
            item.Close(actor.UserId.Value, request.Disposition, request.Rationale);
            db.SupportInvestigationEntries.Add(new SupportInvestigationEntry(item.TenantId, item.Id,
                actor.UserId.Value, "Note",
                $"Case closed. Disposition: {item.ClosureDisposition}. Rationale: {item.ClosureRationale}",
                null));
            await db.SaveChangesAsync(ct);
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_investigation_closure", ex.Message, http.TraceIdentifier)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_investigation_transition", ex.Message, http.TraceIdentifier)); }
        catch (DbUpdateConcurrencyException)
        { return Results.Conflict(new ApiError("investigation_changed", "The investigation changed concurrently. Refresh before retrying.", http.TraceIdentifier)); }

        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.closed",
            "support_investigation", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, item.Status, item.ClosedAt, item.ClosureDisposition,
            item.ClosureRationale, item.LastLifecycleActorUserId });
    }

    private static async Task<IResult> ReopenInvestigation(Guid investigationId, ReopenInvestigationRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.SupportInvestigations.FirstOrDefaultAsync(
            x => x.Id == investigationId && x.TenantId == actor.TenantId, ct);
        if (item is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, item.TenantId, item.BranchId, ct)).Allowed)
            return Results.NotFound();
        try
        {
            item.Reopen(actor.UserId.Value, request.Rationale);
            db.SupportInvestigationEntries.Add(new SupportInvestigationEntry(item.TenantId, item.Id,
                actor.UserId.Value, "Note", $"Case reopened. Rationale: {item.ReopenRationale}", null));
            await db.SaveChangesAsync(ct);
        }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_investigation_reopen", ex.Message, http.TraceIdentifier)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("invalid_investigation_transition", ex.Message, http.TraceIdentifier)); }
        catch (DbUpdateConcurrencyException)
        { return Results.Conflict(new ApiError("investigation_changed", "The investigation changed concurrently. Refresh before retrying.", http.TraceIdentifier)); }

        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.reopened",
            "support_investigation", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, item.Status, item.ClosedAt, item.ReopenRationale,
            item.LastLifecycleActorUserId });
    }

    private static async Task<IResult> CancelExplanationRequest(Guid requestId, CancelInvestigationRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.InvestigationExplanationRequests.FirstOrDefaultAsync(
            x => x.Id == requestId && x.TenantId == actor.TenantId, ct);
        if (item is null) return Results.NotFound();
        var investigation = await db.SupportInvestigations.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == item.InvestigationId && x.TenantId == actor.TenantId, ct);
        if (investigation is null || !(await BranchAccessResolver.ResolveAsync(
            db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed)
            return Results.NotFound();
        try { item.Cancel(actor.UserId.Value, request.Reason); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_request_cancellation", ex.Message, http.TraceIdentifier)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("request_not_cancellable", ex.Message, http.TraceIdentifier)); }
        catch (DbUpdateConcurrencyException)
        { return Results.Conflict(new ApiError("request_changed", "The request changed concurrently. Refresh before retrying.", http.TraceIdentifier)); }
        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.explanation_cancelled",
            "investigation_explanation_request", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, status = item.Status.ToString(), item.CancelledAt,
            item.CancelledByUserId, item.CancellationReason });
    }

    private static async Task<IResult> CancelCustomerConfirmation(Guid requestId, CancelInvestigationRequest request,
        AppDbContext db, ICurrentActor actor, HttpContext http, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var item = await db.InvestigationCustomerConfirmations.FirstOrDefaultAsync(
            x => x.Id == requestId && x.TenantId == actor.TenantId, ct);
        if (item is null) return Results.NotFound();
        var investigation = await db.SupportInvestigations.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == item.InvestigationId && x.TenantId == actor.TenantId, ct);
        if (investigation is null || !(await BranchAccessResolver.ResolveAsync(
            db, actor, http, investigation.TenantId, investigation.BranchId, ct)).Allowed)
            return Results.NotFound();
        try { item.Cancel(actor.UserId.Value, request.Reason); await db.SaveChangesAsync(ct); }
        catch (ArgumentException ex) { return Results.BadRequest(new ApiError("invalid_request_cancellation", ex.Message, http.TraceIdentifier)); }
        catch (InvalidOperationException ex) { return Results.Conflict(new ApiError("request_not_cancellable", ex.Message, http.TraceIdentifier)); }
        catch (DbUpdateConcurrencyException)
        { return Results.Conflict(new ApiError("request_changed", "The request changed concurrently. Refresh before retrying.", http.TraceIdentifier)); }
        await audit.WriteAsync(item.TenantId, actor.UserId, "support.investigation.customer_confirmation_cancelled",
            "investigation_customer_confirmation", item.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { item.Id, status = item.Status.ToString(), item.CancelledAt,
            item.CancelledByUserId, item.CancellationReason });
    }
}

public sealed record CloseInvestigationRequest(string Disposition, string Rationale);
public sealed record ReopenInvestigationRequest(string Rationale);
public sealed record CancelInvestigationRequest(string Reason);
