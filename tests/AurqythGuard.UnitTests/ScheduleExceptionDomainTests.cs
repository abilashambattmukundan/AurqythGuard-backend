using AurqythGuard.Domain.Scheduling;

namespace AurqythGuard.UnitTests;

public sealed class ScheduleExceptionDomainTests
{
    private static ScheduleException Create() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 23),
            ScheduleExceptionType.DayOff, "Family commitment");

    [Fact]
    public void NewExceptionStartsPendingAndCanBeAmended()
    {
        var item = Create();
        Assert.Equal(ScheduleExceptionStatus.Pending, item.Status);

        item.UpdateDetails(new DateOnly(2026, 12, 24), ScheduleExceptionType.Unavailability, "Updated reason");

        Assert.Equal(new DateOnly(2026, 12, 24), item.Date);
        Assert.Equal("Updated reason", item.Reason);
        Assert.True(item.Version > 1);
    }

    [Fact]
    public void ShiftOverrideRequiresValidTimes()
    {
        Assert.Throws<ArgumentException>(() => new ScheduleException(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 23),
            ScheduleExceptionType.ShiftOverride, "Coverage", new TimeOnly(17, 0), new TimeOnly(9, 0)));
    }

    [Theory]
    [InlineData(true, ScheduleExceptionStatus.Approved)]
    [InlineData(false, ScheduleExceptionStatus.Rejected)]
    public void ReviewResolvesPendingException(bool approve, ScheduleExceptionStatus expected)
    {
        var item = Create();
        var reviewer = Guid.NewGuid();

        item.Review(reviewer, approve, "Reviewed by manager");

        Assert.Equal(expected, item.Status);
        Assert.Equal(reviewer, item.ReviewedBy);
        Assert.NotNull(item.ReviewedAt);
        Assert.Equal("Reviewed by manager", item.ReviewNote);
        Assert.Throws<InvalidOperationException>(() => item.Review(Guid.NewGuid(), true, null));
        Assert.Throws<InvalidOperationException>(() => item.UpdateDetails(
            new DateOnly(2026, 12, 25), ScheduleExceptionType.DayOff, "Cannot amend after review"));
    }

    [Fact]
    public void PendingExceptionCanBeCancelledWithReason()
    {
        var item = Create();
        var actor = Guid.NewGuid();

        item.Cancel(actor, "Employee request withdrawn");

        Assert.Equal(ScheduleExceptionStatus.Cancelled, item.Status);
        Assert.Equal(actor, item.CancelledBy);
        Assert.NotNull(item.CancelledAt);
        Assert.Equal("Employee request withdrawn", item.CancellationReason);
        Assert.Throws<InvalidOperationException>(() => item.Cancel(actor, "Again"));
    }

    [Fact]
    public void ApprovedExceptionCanBeCancelledButRejectedCannot()
    {
        var approved = Create();
        approved.Review(Guid.NewGuid(), true, null);
        approved.Cancel(Guid.NewGuid(), "Operational change");
        Assert.Equal(ScheduleExceptionStatus.Cancelled, approved.Status);

        var rejected = Create();
        rejected.Review(Guid.NewGuid(), false, null);
        Assert.Throws<InvalidOperationException>(() => rejected.Cancel(Guid.NewGuid(), "Cannot cancel rejected item"));
    }

    [Fact]
    public void InvalidCancellationAndReviewNotesAreRejected()
    {
        var item = Create();
        Assert.Throws<ArgumentException>(() => item.Cancel(Guid.NewGuid(), " "));
        Assert.Throws<ArgumentException>(() => item.Review(Guid.NewGuid(), true, new string('x', 1001)));
    }
}
