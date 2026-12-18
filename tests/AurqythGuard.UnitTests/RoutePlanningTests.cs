using AurqythGuard.Domain.Operations;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class RoutePlanningTests
{
    [Fact]
    public void RoutePlan_EnforcesPublishStartAndCompleteLifecycle()
    {
        var route = new RoutePlan(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            "North field route", DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.Equal(RoutePlanStatus.Draft, route.Status);
        route.Publish(DateTimeOffset.UtcNow);
        route.Start(DateTimeOffset.UtcNow);
        route.Complete(DateTimeOffset.UtcNow);
        Assert.Equal(RoutePlanStatus.Completed, route.Status);
        Assert.Throws<InvalidOperationException>(() => route.Cancel());
    }

    [Fact]
    public void RoutePlan_CannotStartBeforePublishing()
    {
        var route = new RoutePlan(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            "Draft route", DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.Throws<InvalidOperationException>(() => route.Start(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void RouteStop_RequiresArrivalBeforeCompletion()
    {
        var stop = new RouteStop(Guid.NewGuid(), Guid.NewGuid(), 1, "Customer visit",
            "Main Road", 11.2, 75.8, Guid.NewGuid(), null, null);
        Assert.Throws<InvalidOperationException>(() => stop.Complete(DateTimeOffset.UtcNow));
        stop.Arrive(DateTimeOffset.UtcNow);
        stop.Complete(DateTimeOffset.UtcNow);
        Assert.Equal(RouteStopStatus.Completed, stop.Status);
    }

    [Fact]
    public void RouteStop_RejectsTwoBusinessTargetsAndInvalidCoordinates()
    {
        Assert.Throws<ArgumentException>(() => new RouteStop(Guid.NewGuid(), Guid.NewGuid(), 1,
            "Invalid", "Main Road", 11.2, 75.8, Guid.NewGuid(), Guid.NewGuid(), null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RouteStop(Guid.NewGuid(), Guid.NewGuid(), 1,
            "Invalid", "Main Road", 100, 75.8, null, null, null));
    }

    [Fact]
    public void Territory_NormalizesCodeAndCanBeDeactivated()
    {
        var territory = new Territory(Guid.NewGuid(), Guid.NewGuid(), "North Zone", " north-01 ", null);
        Assert.Equal("NORTH-01", territory.Code);
        territory.Deactivate();
        Assert.False(territory.IsActive);
    }
}
