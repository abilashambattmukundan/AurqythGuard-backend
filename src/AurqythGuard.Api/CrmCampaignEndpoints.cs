using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Crm;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateCrmCampaignRequest(string Name, string Channel, string Subject, string Body,
    Guid? BranchId, string? TargetLeadStatus, DateTimeOffset? ScheduledAt);
public sealed record MarketingConsentRequest(bool Granted, string Source);
public sealed record CampaignStateRequest(string Action);
public sealed record CampaignRecipientStatusRequest(string Status, string? FailureReason);

public static class CrmCampaignEndpoints
{
    public static IEndpointRouteBuilder MapCrmCampaignEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/crm/campaigns").RequireAuthorization();
        group.MapGet("/", List).RequireAuthorization("permission:campaign.read");
        group.MapPost("/", Create).RequireAuthorization("permission:campaign.manage");
        group.MapGet("/{campaignId:guid}", Get).RequireAuthorization("permission:campaign.read");
        group.MapGet("/{campaignId:guid}/audience-preview", Preview).RequireAuthorization("permission:campaign.read");
        group.MapPost("/{campaignId:guid}/activate", Activate).RequireAuthorization("permission:campaign.manage");
        group.MapPatch("/{campaignId:guid}/state", ChangeState).RequireAuthorization("permission:campaign.manage");
        group.MapGet("/{campaignId:guid}/recipients", ListRecipients).RequireAuthorization("permission:campaign.read");
        group.MapPatch("/{campaignId:guid}/recipients/{recipientId:guid}", UpdateRecipient).RequireAuthorization("permission:campaign.manage");

        app.MapPut("/api/v1/leads/{leadId:guid}/marketing-consent", RecordConsent)
            .RequireAuthorization("permission:campaign.manage");
        return app;
    }

    private static async Task<IResult> List(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query = db.CrmCampaigns.AsNoTracking().Where(x => x.TenantId == tenantId);
        if (branchScope.AllowedBranchIds is not null)
            query = query.Where(x => x.BranchId != null && branchScope.AllowedBranchIds.Contains(x.BranchId.Value));
        var items = await query.OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Name, channel = x.Channel.ToString(), x.Subject,
                status = x.Status.ToString(), x.BranchId, targetLeadStatus = x.TargetLeadStatus.ToString(),
                x.ScheduledAt, x.ActivatedAt, x.CompletedAt, x.CreatedAt })
            .Take(500).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> Create(CreateCrmCampaignRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (!Enum.TryParse<CampaignChannel>(request.Channel, true, out var channel) || !Enum.IsDefined(channel))
            return Results.BadRequest(new { code = "invalid_channel", message = "Channel must be Email or Sms." });
        LeadStatus? targetStatus = null;
        if (!string.IsNullOrWhiteSpace(request.TargetLeadStatus))
        {
            if (!Enum.TryParse<LeadStatus>(request.TargetLeadStatus, true, out var parsed) || !Enum.IsDefined(parsed))
                return Results.BadRequest(new { code = "invalid_target_status", message = "Target lead status is invalid." });
            targetStatus = parsed;
        }
        if (request.BranchId is Guid branchId)
        {
            if (!await db.Branches.AnyAsync(x => x.Id == branchId && x.TenantId == tenantId && x.IsActive, ct))
                return Results.NotFound();
            if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, branchId, ct)).Allowed)
                return Results.NotFound();
        }
        else if (!http.User.HasClaim("permission", "branch.access.all"))
            return Results.Forbid();
        try
        {
            var campaign = new CrmCampaign(tenantId, request.Name, channel, request.Subject, request.Body,
                request.BranchId, targetStatus, request.ScheduledAt);
            db.CrmCampaigns.Add(campaign);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(tenantId, userId, "crm.campaign.created", "crm_campaign",
                campaign.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/crm/campaigns/{campaign.Id}", new
            { campaign.Id, campaign.Name, channel = campaign.Channel.ToString(), status = campaign.Status.ToString() });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
    }

    private static async Task<IResult> Get(Guid campaignId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var campaign = await db.CrmCampaigns.AsNoTracking()
            .Where(x => x.Id == campaignId && x.TenantId == tenantId)
            .Select(x => new { x.Id, x.Name, channel = x.Channel.ToString(), x.Subject, x.Body,
                x.BranchId, targetLeadStatus = x.TargetLeadStatus.ToString(), status = x.Status.ToString(),
                x.ScheduledAt, x.ActivatedAt, x.CompletedAt, x.CreatedAt }).FirstOrDefaultAsync(ct);
        if (campaign is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        return Results.Ok(campaign);
    }

    private static async Task<IResult> Preview(Guid campaignId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var campaign = await db.CrmCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == campaignId && x.TenantId == tenantId, ct);
        if (campaign is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        var leads = db.Leads.AsNoTracking().Where(x => x.TenantId == tenantId && x.MarketingConsent);
        if (campaign.BranchId is Guid branchId) leads = leads.Where(x => x.BranchId == branchId);
        if (campaign.TargetLeadStatus is LeadStatus status) leads = leads.Where(x => x.Status == status);
        var eligible = campaign.Channel == CampaignChannel.Email
            ? await leads.CountAsync(x => x.Email != null, ct)
            : await leads.CountAsync(x => x.Phone != null, ct);
        var totalWithConsent = await leads.CountAsync(ct);
        return Results.Ok(new { campaignId, eligibleRecipients = eligible,
            consentedLeadsWithoutChannel = totalWithConsent - eligible,
            consentRequired = true, snapshotCreated = false });
    }

    private static async Task<IResult> Activate(Guid campaignId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var campaign = await db.CrmCampaigns.FirstOrDefaultAsync(x => x.Id == campaignId && x.TenantId == tenantId, ct);
        if (campaign is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        var existing = await db.CrmCampaignRecipients.AnyAsync(x => x.TenantId == tenantId && x.CampaignId == campaignId, ct);
        if (existing) return Results.Conflict(new { code = "audience_already_snapshotted", message = "Campaign audience has already been snapshotted." });
        var leads = db.Leads.AsNoTracking().Where(x => x.TenantId == tenantId && x.MarketingConsent);
        if (campaign.BranchId is Guid branchId) leads = leads.Where(x => x.BranchId == branchId);
        if (campaign.TargetLeadStatus is LeadStatus status) leads = leads.Where(x => x.Status == status);
        var eligible = campaign.Channel == CampaignChannel.Email
            ? await leads.Where(x => x.Email != null).Select(x => new { x.Id, Destination = x.Email! }).ToListAsync(ct)
            : await leads.Where(x => x.Phone != null).Select(x => new { x.Id, Destination = x.Phone! }).ToListAsync(ct);
        if (eligible.Count == 0) return Results.Conflict(new { code = "empty_audience", message = "No leads with recorded marketing consent and a valid channel destination match this campaign." });
        if (eligible.Count > 10000) return Results.Conflict(new { code = "audience_limit", message = "Campaign audience exceeds the 10000 recipient limit." });
        try { campaign.Activate(DateTimeOffset.UtcNow); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
        db.CrmCampaignRecipients.AddRange(eligible.Select(x =>
            new CrmCampaignRecipient(tenantId, campaignId, x.Id, x.Destination)));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(tenantId, userId, "crm.campaign.activated", "crm_campaign",
            campaign.Id.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { campaign.Id, status = campaign.Status.ToString(), recipientCount = eligible.Count,
            delivery = "provider_integration_required" });
    }

    private static async Task<IResult> ChangeState(Guid campaignId, CampaignStateRequest request, AppDbContext db,
        ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Action)) return Results.BadRequest(new { code = "invalid_action", message = "A campaign action is required." });
        var campaign = await db.CrmCampaigns.FirstOrDefaultAsync(x => x.Id == campaignId && x.TenantId == tenantId, ct);
        if (campaign is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        try
        {
            switch (request.Action.Trim().ToLowerInvariant())
            {
                case "pause": campaign.Pause(); break;
                case "resume": campaign.Resume(); break;
                case "complete": campaign.Complete(DateTimeOffset.UtcNow); break;
                case "cancel": campaign.Cancel(); break;
                default: return Results.BadRequest(new { code = "invalid_action", message = "Action must be pause, resume, complete or cancel." });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
        await audit.WriteAsync(tenantId, userId, "crm.campaign." + request.Action.Trim().ToLowerInvariant(),
            "crm_campaign", campaign.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { campaign.Id, status = campaign.Status.ToString() });
    }

    private static async Task<IResult> ListRecipients(Guid campaignId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId) return Results.Forbid();
        var campaign = await db.CrmCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == campaignId && x.TenantId == tenantId, ct);
        if (campaign is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        var items = await db.CrmCampaignRecipients.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.CampaignId == campaignId)
            .OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.LeadId, x.Destination,
                status = x.Status.ToString(), x.SentAt, x.DeliveredAt, x.FailureReason, x.CreatedAt })
            .Take(10000).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> UpdateRecipient(Guid campaignId, Guid recipientId,
        CampaignRecipientStatusRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.Status)) return Results.BadRequest(new { code = "invalid_status", message = "A recipient status is required." });
        var campaign = await db.CrmCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == campaignId && x.TenantId == tenantId, ct);
        if (campaign is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, campaign.BranchId, ct)).Allowed ||
            (campaign.BranchId is null && !http.User.HasClaim("permission", "branch.access.all"))) return Results.NotFound();
        var recipient = await db.CrmCampaignRecipients.FirstOrDefaultAsync(x =>
            x.Id == recipientId && x.CampaignId == campaignId && x.TenantId == tenantId, ct);
        if (recipient is null) return Results.NotFound();
        try
        {
            switch (request.Status.Trim().ToLowerInvariant())
            {
                case "sent": recipient.MarkSent(DateTimeOffset.UtcNow); break;
                case "delivered": recipient.MarkDelivered(DateTimeOffset.UtcNow); break;
                case "failed": recipient.MarkFailed(request.FailureReason ?? "Provider reported delivery failure."); break;
                default: return Results.BadRequest(new { code = "invalid_status", message = "Status must be sent, delivered or failed." });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invalid_transition", message = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        await audit.WriteAsync(tenantId, userId, "crm.campaign.recipient_updated", "crm_campaign_recipient",
            recipient.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { recipient.Id, status = recipient.Status.ToString() });
    }

    private static async Task<IResult> RecordConsent(Guid leadId, MarketingConsentRequest request,
        AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is not Guid tenantId || actor.UserId is not Guid userId) return Results.Forbid();
        var lead = await db.Leads.FirstOrDefaultAsync(x => x.Id == leadId && x.TenantId == tenantId, ct);
        if (lead is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, tenantId, lead.BranchId, ct)).Allowed) return Results.NotFound();
        try { lead.RecordMarketingConsent(request.Granted, request.Source, DateTimeOffset.UtcNow); }
        catch (ArgumentException ex) { return Results.BadRequest(new { code = "validation", message = ex.Message }); }
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(tenantId, userId, request.Granted ? "crm.lead.marketing_consent_granted" : "crm.lead.marketing_consent_revoked",
            "crm_lead", lead.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { lead.Id, lead.MarketingConsent, lead.MarketingConsentAt,
            lead.MarketingConsentRevokedAt, lead.MarketingConsentSource });
    }
}
