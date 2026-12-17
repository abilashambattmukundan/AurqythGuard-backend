using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Domain.Operations;

namespace AurqythGuard.UnitTests;

public sealed class WorkforceDomainTests
{
    [Fact]
    public void Geofence_AcceptsLocationWithinRadius()
    {
        var fence = new Geofence(Guid.NewGuid(), Guid.NewGuid(), 11.0, 76.0, 300, 50);
        Assert.True(fence.Contains(11.0005, 76.0005, 8));
    }

    [Fact]
    public void Geofence_RejectsPoorAccuracy()
    {
        var fence = new Geofence(Guid.NewGuid(), Guid.NewGuid(), 11.0, 76.0, 300, 25);
        Assert.False(fence.Contains(11.0, 76.0, 80));
    }

    [Fact]
    public void Correction_CannotBeReviewedTwice()
    {
        var request = new AttendanceCorrectionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            DateTimeOffset.UtcNow, "Forgot to clock out");
        request.Review(Guid.NewGuid(), true, "Approved");
        Assert.Throws<InvalidOperationException>(() => request.Review(Guid.NewGuid(), false, "No"));
    }

    [Fact]
    public void Task_EnforcesOrderedTransitions()
    {
        var task = new TaskAssignment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Inspect site", "", null);
        Assert.Throws<InvalidOperationException>(() => task.Transition(WorkItemStatus.Completed));
        task.Transition(WorkItemStatus.Accepted);
        task.Transition(WorkItemStatus.InProgress);
        task.Transition(WorkItemStatus.Completed);
        Assert.Equal(WorkItemStatus.Completed, task.Status);
    }

    [Fact]
    public void Leave_RejectsInvalidDateRange()
    {
        Assert.Throws<ArgumentException>(() => new LeaveRequest(Guid.NewGuid(), Guid.NewGuid(),
            new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 19), "Annual", "Family"));
    }

    [Fact]
    public void Device_CannotBeUsedAfterRevocation()
    {
        var device = new DeviceRegistration(Guid.NewGuid(), Guid.NewGuid(), "device-1", DevicePlatform.Android, "keyhash");
        device.Revoke();
        Assert.Throws<InvalidOperationException>(() => device.RecordActivity());
    }

    [Fact]
    public void NotificationOutbox_UsesRetryAfterFailure()
    {
        var item = new NotificationOutbox(Guid.NewGuid(), null, "push", "attendance-alert", "{}");
        item.MarkProcessing();
        item.MarkFailed("provider timeout");
        Assert.Equal(OutboxState.Failed, item.State);
        Assert.True(item.NextAttemptAt > DateTimeOffset.UtcNow);
    }
}
