using AurqythGuard.Domain.Attendance;

namespace AurqythGuard.UnitTests;

public sealed class GeofenceAlertTests
{
    [Fact]
    public void Alert_RequiresValidScopeAndDeduplicationKey()
    {
        Assert.Throws<ArgumentException>(() => new GeofenceAlert(Guid.Empty, Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), new string('A', 64), DateTimeOffset.UtcNow, 30));
        Assert.Throws<ArgumentException>(() => new GeofenceAlert(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), "", DateTimeOffset.UtcNow, 30));
    }

    [Fact]
    public void Alert_AcknowledgeAndResolveRecordActorAndTimestamps()
    {
        var actor = Guid.NewGuid();
        var alert = new GeofenceAlert(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), new string('A', 64), DateTimeOffset.UtcNow, 45);

        alert.Acknowledge(actor);
        Assert.Equal(GeofenceAlertStatus.Acknowledged, alert.Status);
        Assert.Equal(actor, alert.AcknowledgedByUserId);
        Assert.NotNull(alert.AcknowledgedAt);

        alert.Resolve(actor, "Reviewed GPS accuracy and confirmed an out-of-bound event.");
        Assert.Equal(GeofenceAlertStatus.Resolved, alert.Status);
        Assert.Equal(actor, alert.ResolvedByUserId);
        Assert.NotNull(alert.ResolvedAt);
        Assert.Equal("Reviewed GPS accuracy and confirmed an out-of-bound event.", alert.ResolutionNote);
    }

    [Fact]
    public void Alert_RejectsInvalidResolutionAndResolvedAcknowledgement()
    {
        var actor = Guid.NewGuid();
        var alert = new GeofenceAlert(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), new string('B', 64), DateTimeOffset.UtcNow, 10);
        Assert.Throws<ArgumentException>(() => alert.Resolve(actor, " "));
        alert.Resolve(actor, "Reviewed");
        Assert.Throws<InvalidOperationException>(() => alert.Acknowledge(actor));
    }

    [Fact]
    public void GeofenceAlertPolicy_ValidatesDistanceAndCooldown()
    {
        var fence = new Geofence(Guid.NewGuid(), Guid.NewGuid(), 11, 76, 100, 50);
        fence.ConfigureAlerts(true, 75, 20);
        Assert.True(fence.AlertEnabled);
        Assert.Equal(75, fence.AlertMinimumOutsideMeters);
        Assert.Equal(20, fence.AlertCooldownMinutes);
        Assert.Throws<ArgumentOutOfRangeException>(() => fence.ConfigureAlerts(true, 10001, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => fence.ConfigureAlerts(true, 20, 1441));
    }
}
