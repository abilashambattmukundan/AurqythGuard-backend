using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Crm;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Security;

namespace AurqythGuard.UnitTests;

public sealed class WorkforceDomainTests
{

    [Fact]
    public void Totp_VerifiesRfc6238Sha1TestVector()
    {
        var secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(59);
        Assert.True(Totp.Verify(secret, "287082", timestamp, 0));
        Assert.False(Totp.Verify(secret, "287083", timestamp, 0));
    }

    [Fact]
    public void Payroll_RejectsDeductionsGreaterThanGross()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PayrollRecord(
            Guid.NewGuid(), Guid.NewGuid(), 2026, 12, 100m, 101m, "INR", "PAY-001"));
    }

    [Fact]
    public void Payroll_PublishesOnlyOnce()
    {
        var payroll = new PayrollRecord(Guid.NewGuid(), Guid.NewGuid(), 2026, 12, 1000m, 100m, "INR", "PAY-002");
        payroll.Publish();
        Assert.Equal("Published", payroll.State);
        Assert.Throws<InvalidOperationException>(() => payroll.Publish());
    }


    [Fact]
    public void PasswordResetToken_IsSingleUseAndExpires()
    {
        var now=DateTimeOffset.UtcNow;
        var token=new PasswordResetToken(Guid.NewGuid(),Guid.NewGuid(),"hash",now.AddMinutes(30));
        Assert.True(token.Consume(now));
        Assert.False(token.Consume(now));
        Assert.False(token.IsUsable(now));
    }

    [Fact]
    public void Invitation_IsSingleUse()
    {
        var invitation=new EmployeeInvitation(Guid.NewGuid(),Guid.NewGuid(),"invite@example.test","hash",DateTimeOffset.UtcNow.AddHours(1),Guid.NewGuid());
        Assert.True(invitation.Accept(DateTimeOffset.UtcNow));
        Assert.False(invitation.Accept(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void MfaRecoveryCode_CannotBeConsumedTwice()
    {
        var code=new MfaRecoveryCode(Guid.NewGuid(),Guid.NewGuid(),"hash");
        Assert.True(code.Consume(DateTimeOffset.UtcNow));
        Assert.False(code.Consume(DateTimeOffset.UtcNow));
    }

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

    [Fact]
    public void ScheduleException_DayOffDoesNotAcceptShiftTimes()
    {
        Assert.Throws<ArgumentException>(() => new ScheduleException(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), new DateOnly(2026, 12, 25), ScheduleExceptionType.DayOff,
            "Public holiday", new TimeOnly(9, 0), new TimeOnly(17, 0)));
    }

    [Fact]
    public void ScheduleException_ShiftOverrideRequiresOrderedTimes()
    {
        Assert.Throws<ArgumentException>(() => new ScheduleException(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), new DateOnly(2026, 12, 25), ScheduleExceptionType.ShiftOverride,
            "Early close", new TimeOnly(17, 0), new TimeOnly(9, 0)));
    }

    [Fact]
    public void ScheduleException_ValidShiftOverridePersistsTimes()
    {
        var item = new ScheduleException(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new DateOnly(2026, 12, 25), ScheduleExceptionType.ShiftOverride,
            "Holiday hours", new TimeOnly(10, 0), new TimeOnly(14, 0));
        Assert.Equal(new TimeOnly(10, 0), item.StartTime);
        Assert.Equal(new TimeOnly(14, 0), item.EndTime);
    }

    [Fact]
    public void WorkModePolicy_OnSiteRequiresZeroRemoteDays()
    {
        Assert.Throws<ArgumentException>(() => new WorkModePolicy(Guid.NewGuid(), null, null,
            WorkMode.OnSite, 1, new DateOnly(2026, 12, 1), null, "Office policy", Guid.NewGuid()));
    }

    [Fact]
    public void WorkModePolicy_HybridAllowsOneToSixRemoteDays()
    {
        var policy = new WorkModePolicy(Guid.NewGuid(), null, null, WorkMode.Hybrid, 3,
            new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), "Hybrid schedule", Guid.NewGuid());
        Assert.Equal(3, policy.RemoteDaysPerWeek);
        Assert.Equal(WorkMode.Hybrid, policy.Mode);
    }

    [Fact]
    public void WorkModePolicy_RejectsInvalidEffectiveRange()
    {
        Assert.Throws<ArgumentException>(() => new WorkModePolicy(Guid.NewGuid(), null, null,
            WorkMode.Remote, 7, new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1),
            "Remote policy", Guid.NewGuid()));
    }

    [Fact]
    public void WorkModePolicy_RemoteRequiresSevenRemoteDays()
    {
        Assert.Throws<ArgumentException>(() => new WorkModePolicy(Guid.NewGuid(), null, null,
            WorkMode.Remote, 5, new DateOnly(2026, 12, 1), null, "Remote policy", Guid.NewGuid()));
    }
    [Fact]
    public void WorkModePolicy_RejectsUndefinedMode()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkModePolicy(Guid.NewGuid(), null, null,
            (WorkMode)99, 0, new DateOnly(2026, 12, 1), null, "Invalid mode", Guid.NewGuid()));
    }
    [Fact]
    public void Lead_ConvertedLeadCannotBeReopened()
    {
        var lead = new Lead(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Acme Ltd",
            "Jane Doe", null, null, "Referral", "");
        lead.ChangeStatus(LeadStatus.Converted);
        Assert.Throws<InvalidOperationException>(() => lead.ChangeStatus(LeadStatus.Contacted));
    }

    [Fact]
    public void LeadFollowUp_RequiresNotes()
    {
        Assert.Throws<ArgumentException>(() => new LeadFollowUp(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), DateTimeOffset.UtcNow, " "));
    }

    [Fact]
    public void Lead_NormalizesContactDataAndStartsNew()
    {
        var lead = new Lead(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), " Acme Ltd ",
            " Jane Doe ", " JANE@EXAMPLE.COM ", " 123 ", " Referral ", " Initial contact ");
        Assert.Equal("Acme Ltd", lead.CompanyName);
        Assert.Equal("jane@example.com", lead.Email);
        Assert.Equal(LeadStatus.New, lead.Status);
    }

    [Fact]
    public void EmployeeWorkspaceItem_EnforcesWorkflowTransitions()
    {
        var item=new EmployeeWorkspaceItem(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            "support-tickets","Cannot sign in","Login issue","{}");
        Assert.Throws<InvalidOperationException>(()=>item.Transition("Completed"));
        item.Transition("InProgress");
        item.Transition("Completed");
        Assert.Equal("Completed",item.Status);
        Assert.NotNull(item.CompletedAt);
    }

    [Fact]
    public void EmployeeWorkspaceItem_NormalizesCategoryAndBoundsPayload()
    {
        var item=new EmployeeWorkspaceItem(Guid.NewGuid(),Guid.NewGuid(),null,
            "Daily-Reports","Report","Summary","{}");
        Assert.Equal("daily-reports",item.Category);
        Assert.Throws<ArgumentException>(()=>item.UpdatePayload(new string('x',16001)));
    }


    [Fact]
    public void EmployeeWorkspaceItem_AssignmentRequiresEmployeeAcknowledgement()
    {
        var item=new EmployeeWorkspaceItem(Guid.NewGuid(),Guid.NewGuid(),null,
            "campaigns","Customer outreach","Assigned campaign","{}");
        item.Assign();
        Assert.Equal("Assigned",item.Status);
        item.Transition("Acknowledged");
        item.Transition("InProgress");
        item.Transition("Completed");
        Assert.Equal("Completed",item.Status);
    }


    [Fact]
    public void EmployeePushRegistration_RotatesAndRevokesToken()
    {
        var registration=new EmployeePushRegistration(Guid.NewGuid(),Guid.NewGuid(),"device-01","android","protected-token-1");
        registration.Register("protected-token-2");
        Assert.Null(registration.RevokedAt);
        Assert.Equal("protected-token-2",registration.ProtectedToken);
        registration.Revoke();
        Assert.NotNull(registration.RevokedAt);
        Assert.Equal("",registration.ProtectedToken);
    }

    [Fact]
    public void NotificationOutbox_ClearsSensitivePayloadAfterDelivery()
    {
        var item=new NotificationOutbox(Guid.NewGuid(),null,"email","customer-verification-otp","{\"code\":\"123456\"}");
        item.MarkProcessing();
        item.MarkDelivered();
        Assert.Equal(OutboxState.Delivered,item.State);
        Assert.Equal("{}",item.Payload);
    }

}
