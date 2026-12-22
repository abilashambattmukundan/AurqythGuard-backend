using AurqythGuard.Domain.Support;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class InvestigationLifecycleEntityTests
{
    [Fact]
    public void Risk_signal_requires_explicit_review_and_auditable_note()
    {
        var signal = new InvestigationRiskSignal(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Attendance anomaly", "High", "Repeated attendance events outside assigned branch.", "Attendance policy");
        Assert.Equal(InvestigationRiskSignalStatus.Open, signal.Status);
        Assert.Throws<ArgumentException>(() => signal.Review(Guid.NewGuid(), "dismiss", " "));
        var reviewer = Guid.NewGuid();
        signal.Review(reviewer, "acknowledge", "Reviewed supporting records.");
        Assert.Equal(InvestigationRiskSignalStatus.Acknowledged, signal.Status);
        Assert.Equal(reviewer, signal.ReviewedByUserId);
        Assert.NotNull(signal.ReviewedAt);
        Assert.Throws<InvalidOperationException>(() => signal.Review(reviewer, "dismiss", "Second review"));
    }

    [Fact]
    public void Explanation_request_only_accepts_response_from_assigned_employee_once()
    {
        var employee = Guid.NewGuid();
        var item = new InvestigationExplanationRequest(Guid.NewGuid(), Guid.NewGuid(), employee,
            Guid.NewGuid(), "Please explain the recorded attendance discrepancy.", DateTimeOffset.UtcNow.AddDays(5));
        Assert.Throws<InvalidOperationException>(() => item.Respond(Guid.NewGuid(), "Not the employee"));
        item.Respond(employee, "I was assigned to a different branch that day.");
        Assert.Equal(InvestigationRequestStatus.Responded, item.Status);
        Assert.NotNull(item.RespondedAt);
        Assert.Throws<InvalidOperationException>(() => item.Respond(employee, "Second response"));
    }

    [Fact]
    public void Customer_confirmation_is_owned_by_the_requested_customer()
    {
        var customer = Guid.NewGuid();
        var item = new InvestigationCustomerConfirmation(Guid.NewGuid(), Guid.NewGuid(), customer,
            Guid.NewGuid(), "Please confirm whether the visit took place.", DateTimeOffset.UtcNow.AddDays(3));
        Assert.Throws<InvalidOperationException>(() => item.Respond(Guid.NewGuid(), true, null));
        item.Respond(customer, false, "The visit did not occur.");
        Assert.Equal(false, item.Confirmed);
        Assert.Equal(InvestigationRequestStatus.Responded, item.Status);
    }

    [Fact]
    public void Appeal_requires_employee_grounds_and_explicit_reviewer_decision()
    {
        var appeal = new InvestigationAppeal(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "The finding omits the approved schedule exception.");
        Assert.Equal(InvestigationAppealStatus.Submitted, appeal.Status);
        var reviewer = Guid.NewGuid();
        appeal.Review(reviewer, "accept", "The supporting schedule exception is verified.");
        Assert.Equal(InvestigationAppealStatus.Accepted, appeal.Status);
        Assert.Equal(reviewer, appeal.ReviewedByUserId);
        Assert.NotNull(appeal.ReviewedAt);
        Assert.Throws<InvalidOperationException>(() => appeal.Review(reviewer, "reject", "No"));
    }

    [Fact]
    public void Explanation_request_expires_once_when_deadline_passes()
    {
        var now = DateTimeOffset.UtcNow;
        var item = new InvestigationExplanationRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Please explain the recorded discrepancy.", now.AddHours(1));

        Assert.False(item.ExpireIfDue(now));
        Assert.True(item.ExpireIfDue(now.AddHours(1)));
        Assert.Equal(InvestigationRequestStatus.Expired, item.Status);
        Assert.False(item.ExpireIfDue(now.AddHours(2)));
        Assert.Throws<InvalidOperationException>(() => item.Respond(item.EmployeeId, "Too late"));
    }

    [Fact]
    public void Customer_confirmation_expires_without_becoming_a_negative_confirmation()
    {
        var now = DateTimeOffset.UtcNow;
        var item = new InvestigationCustomerConfirmation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Please confirm the visit.", now.AddMinutes(30));

        Assert.True(item.ExpireIfDue(now.AddMinutes(31)));
        Assert.Equal(InvestigationRequestStatus.Expired, item.Status);
        Assert.Null(item.Confirmed);
        Assert.Null(item.RespondedAt);
        Assert.Throws<InvalidOperationException>(() => item.Respond(item.CustomerId, false, "Late response"));
    }

    [Fact]
    public void Investigation_close_and_reopen_require_manager_rationales_and_preserve_disposition()
    {
        var tenant = Guid.NewGuid();
        var investigation = new SupportInvestigation(tenant, Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Attendance review", "Review the reported attendance discrepancy.");
        var manager = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => investigation.Close(manager, "Resolved", " "));
        investigation.Close(manager, "No policy breach", "Reviewed the records and found no substantiated breach.");
        Assert.Equal("Closed", investigation.Status);
        Assert.Equal("No policy breach", investigation.ClosureDisposition);
        Assert.NotNull(investigation.ClosedAt);

        Assert.Throws<ArgumentException>(() => investigation.Reopen(manager, " "));
        investigation.Reopen(manager, "New evidence was received and requires review.");
        Assert.Equal("Open", investigation.Status);
        Assert.Null(investigation.ClosedAt);
        Assert.Equal("New evidence was received and requires review.", investigation.ReopenRationale);
    }

    [Fact]
    public void Pending_employee_explanation_can_be_cancelled_with_reason_and_cannot_be_cancelled_twice()
    {
        var manager = Guid.NewGuid();
        var item = new InvestigationExplanationRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Please explain the recorded discrepancy.", DateTimeOffset.UtcNow.AddDays(2));

        Assert.Throws<ArgumentException>(() => item.Cancel(manager, " "));
        item.Cancel(manager, "Request withdrawn after source records were corrected.");
        Assert.Equal(InvestigationRequestStatus.Cancelled, item.Status);
        Assert.Equal(manager, item.CancelledByUserId);
        Assert.NotNull(item.CancelledAt);
        Assert.NotNull(item.CancellationReason);
        Assert.Throws<InvalidOperationException>(() => item.Cancel(manager, "Duplicate cancellation"));
    }

    [Fact]
    public void Pending_customer_confirmation_can_be_cancelled_without_creating_a_response()
    {
        var manager = Guid.NewGuid();
        var item = new InvestigationCustomerConfirmation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "Please confirm the visit.", DateTimeOffset.UtcNow.AddDays(2));

        item.Cancel(manager, "The confirmation is no longer required.");
        Assert.Equal(InvestigationRequestStatus.Cancelled, item.Status);
        Assert.Null(item.Confirmed);
        Assert.Null(item.Response);
        Assert.Null(item.RespondedAt);
        Assert.Equal(manager, item.CancelledByUserId);
    }
}
