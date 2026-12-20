using AurqythGuard.Domain.Crm;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class CrmCampaignTests
{
    [Fact]
    public void Campaign_EnforcesValidLifecycle()
    {
        var campaign = new CrmCampaign(Guid.NewGuid(), " Spring offer ", CampaignChannel.Email,
            "Spring offer", "Hello customer", null, LeadStatus.Qualified, null);
        Assert.Equal("Spring offer", campaign.Name);
        Assert.Equal(CampaignStatus.Draft, campaign.Status);

        campaign.Activate(DateTimeOffset.UtcNow);
        Assert.Equal(CampaignStatus.Active, campaign.Status);
        campaign.Pause();
        campaign.Resume();
        campaign.Complete(DateTimeOffset.UtcNow);
        Assert.Equal(CampaignStatus.Completed, campaign.Status);
        Assert.Throws<InvalidOperationException>(() => campaign.Cancel());
    }

    [Fact]
    public void Campaign_CannotActivateBeforeScheduledTime()
    {
        var campaign = new CrmCampaign(Guid.NewGuid(), "Future", CampaignChannel.Sms,
            "Future", "Message", null, null, DateTimeOffset.UtcNow.AddHours(1));
        Assert.Throws<InvalidOperationException>(() => campaign.Activate(DateTimeOffset.UtcNow));
        Assert.Equal(CampaignStatus.Draft, campaign.Status);
    }

    [Fact]
    public void Lead_RequiresRecordedConsentBeforeAudienceEligibility()
    {
        var lead = new Lead(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Example Ltd",
            "Alex", "alex@example.com", null, "Referral", "");
        Assert.False(lead.MarketingConsent);

        var now = DateTimeOffset.UtcNow;
        lead.RecordMarketingConsent(true, "Web form checkbox", now);
        Assert.True(lead.MarketingConsent);
        Assert.Equal(now, lead.MarketingConsentAt);

        lead.RecordMarketingConsent(false, "Unsubscribe request", now.AddMinutes(1));
        Assert.False(lead.MarketingConsent);
        Assert.Equal(now.AddMinutes(1), lead.MarketingConsentRevokedAt);
    }

    [Fact]
    public void CampaignRecipient_RequiresValidDeliveryTransitions()
    {
        var recipient = new CrmCampaignRecipient(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "alex@example.com");
        recipient.MarkSent(DateTimeOffset.UtcNow);
        recipient.MarkDelivered(DateTimeOffset.UtcNow);
        Assert.Equal(CampaignRecipientStatus.Delivered, recipient.Status);
        Assert.Throws<InvalidOperationException>(() => recipient.MarkFailed("late failure"));
    }
}
