using AurqythGuard.Domain.Notifications;
using AurqythGuard.Domain.Operations;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeMobileDomainTests
{
    [Fact]
    public void WorkspaceItem_EnforcesLifecycleAndAssignmentAcknowledgement()
    {
        var item = new EmployeeWorkspaceItem(Guid.NewGuid(), Guid.NewGuid(), null,
            "campaigns", "Customer outreach", "Assigned campaign", "{}");
        item.Assign();
        Assert.Equal("Assigned", item.Status);
        item.Transition("Acknowledged");
        item.Transition("InProgress");
        item.Transition("Completed");
        Assert.Equal("Completed", item.Status);
        Assert.NotNull(item.CompletedAt);
        Assert.Throws<InvalidOperationException>(() => item.Transition("InProgress"));
    }

    [Fact]
    public void WorkspaceItem_NormalizesCategoryAndRejectsOversizedPayload()
    {
        var item = new EmployeeWorkspaceItem(Guid.NewGuid(), Guid.NewGuid(), null,
            "Daily-Reports", "Report", "Summary", "{}");
        Assert.Equal("daily-reports", item.Category);
        Assert.Throws<ArgumentException>(() => item.UpdatePayload(new string('x', 16001)));
    }

    [Fact]
    public void PushRegistration_RotatesAndRevokesProtectedToken()
    {
        var registration = new EmployeePushRegistration(Guid.NewGuid(), Guid.NewGuid(),
            "device-01", "android", "protected-token-1");
        registration.Register("protected-token-2");
        Assert.Null(registration.RevokedAt);
        Assert.Equal("protected-token-2", registration.ProtectedToken);
        registration.Revoke();
        Assert.NotNull(registration.RevokedAt);
        Assert.Equal(string.Empty, registration.ProtectedToken);
    }
}
