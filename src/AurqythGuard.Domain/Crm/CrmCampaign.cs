using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Crm;

public enum CampaignChannel { Email, Sms }
public enum CampaignStatus { Draft, Active, Paused, Completed, Cancelled }

public sealed class CrmCampaign : Entity
{
    private CrmCampaign() { }

    public CrmCampaign(Guid tenantId, string name, CampaignChannel channel, string subject,
        string body, Guid? branchId, LeadStatus? targetLeadStatus, DateTimeOffset? scheduledAt)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("Tenant is required.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 160)
            throw new ArgumentException("Campaign name is required and must not exceed 160 characters.");
        if (!Enum.IsDefined(channel)) throw new ArgumentOutOfRangeException(nameof(channel));
        if (string.IsNullOrWhiteSpace(subject) || subject.Trim().Length > 200)
            throw new ArgumentException("Subject is required and must not exceed 200 characters.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 10000)
            throw new ArgumentException("Message body is required and must not exceed 10000 characters.");
        if (branchId == Guid.Empty) throw new ArgumentException("Branch identifier is invalid.");
        if (targetLeadStatus is not null && !Enum.IsDefined(targetLeadStatus.Value))
            throw new ArgumentOutOfRangeException(nameof(targetLeadStatus));

        TenantId = tenantId;
        Name = name.Trim();
        Channel = channel;
        Subject = subject.Trim();
        Body = body.Trim();
        BranchId = branchId;
        TargetLeadStatus = targetLeadStatus;
        ScheduledAt = scheduledAt;
        Status = CampaignStatus.Draft;
    }

    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = "";
    public CampaignChannel Channel { get; private set; }
    public string Subject { get; private set; } = "";
    public string Body { get; private set; } = "";
    public Guid? BranchId { get; private set; }
    public LeadStatus? TargetLeadStatus { get; private set; }
    public DateTimeOffset? ScheduledAt { get; private set; }
    public DateTimeOffset? ActivatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public CampaignStatus Status { get; private set; }

    public void Activate(DateTimeOffset now)
    {
        if (Status != CampaignStatus.Draft) throw new InvalidOperationException("Only draft campaigns can be activated.");
        if (ScheduledAt is not null && ScheduledAt > now) throw new InvalidOperationException("Campaign is scheduled for a future time.");
        Status = CampaignStatus.Active;
        ActivatedAt = now;
        Touch();
    }

    public void Pause()
    {
        if (Status != CampaignStatus.Active) throw new InvalidOperationException("Only active campaigns can be paused.");
        Status = CampaignStatus.Paused;
        Touch();
    }

    public void Resume()
    {
        if (Status != CampaignStatus.Paused) throw new InvalidOperationException("Only paused campaigns can be resumed.");
        Status = CampaignStatus.Active;
        Touch();
    }

    public void Complete(DateTimeOffset now)
    {
        if (Status is not (CampaignStatus.Active or CampaignStatus.Paused))
            throw new InvalidOperationException("Only active or paused campaigns can be completed.");
        Status = CampaignStatus.Completed;
        CompletedAt = now;
        Touch();
    }

    public void Cancel()
    {
        if (Status is CampaignStatus.Completed or CampaignStatus.Cancelled)
            throw new InvalidOperationException("Campaign is already closed.");
        Status = CampaignStatus.Cancelled;
        Touch();
    }
}
