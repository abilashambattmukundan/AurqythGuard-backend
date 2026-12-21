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
}
