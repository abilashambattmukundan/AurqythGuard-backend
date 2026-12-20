using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Crm;

public enum CampaignRecipientStatus { Pending, Sent, Delivered, Failed, Skipped }

public sealed class CrmCampaignRecipient : Entity
{
    private CrmCampaignRecipient() { }

    public CrmCampaignRecipient(Guid tenantId, Guid campaignId, Guid leadId, string destination)
    {
        if (tenantId == Guid.Empty || campaignId == Guid.Empty || leadId == Guid.Empty)
            throw new ArgumentException("Tenant, campaign and lead are required.");
        if (string.IsNullOrWhiteSpace(destination) || destination.Trim().Length > 254)
            throw new ArgumentException("A valid destination is required.");
        TenantId = tenantId;
        CampaignId = campaignId;
        LeadId = leadId;
        Destination = destination.Trim();
        Status = CampaignRecipientStatus.Pending;
    }

    public Guid TenantId { get; private set; }
    public Guid CampaignId { get; private set; }
    public Guid LeadId { get; private set; }
    public string Destination { get; private set; } = "";
    public CampaignRecipientStatus Status { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }
    public string? FailureReason { get; private set; }

    public void MarkSent(DateTimeOffset now)
    {
        if (Status != CampaignRecipientStatus.Pending) throw new InvalidOperationException("Only pending recipients can be marked sent.");
        Status = CampaignRecipientStatus.Sent;
        SentAt = now;
        Touch();
    }

    public void MarkDelivered(DateTimeOffset now)
    {
        if (Status != CampaignRecipientStatus.Sent) throw new InvalidOperationException("Only sent recipients can be marked delivered.");
        Status = CampaignRecipientStatus.Delivered;
        DeliveredAt = now;
        Touch();
    }

    public void MarkFailed(string reason)
    {
        if (Status is CampaignRecipientStatus.Delivered or CampaignRecipientStatus.Skipped or CampaignRecipientStatus.Failed)
            throw new InvalidOperationException("Recipient is already closed.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
            throw new ArgumentException("Failure reason is required and must not exceed 500 characters.");
        Status = CampaignRecipientStatus.Failed;
        FailureReason = reason.Trim();
        Touch();
    }
}
