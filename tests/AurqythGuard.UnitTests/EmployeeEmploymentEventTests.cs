using AurqythGuard.Domain.Employees;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeEmploymentEventTests
{
    [Fact]
    public void Suspension_RequiresReason()
    {
        Assert.Throws<ArgumentException>(() => new EmployeeEmploymentEvent(
            Guid.NewGuid(), Guid.NewGuid(), EmploymentEventType.Suspended,
            DateOnly.FromDateTime(DateTime.UtcNow), " ", Guid.NewGuid()));
    }

    [Fact]
    public void Termination_RequiresReason()
    {
        Assert.Throws<ArgumentException>(() => new EmployeeEmploymentEvent(
            Guid.NewGuid(), Guid.NewGuid(), EmploymentEventType.Terminated,
            DateOnly.FromDateTime(DateTime.UtcNow), "", Guid.NewGuid()));
    }

    [Fact]
    public void HiredEvent_AllowsEmptyReason()
    {
        var item = new EmployeeEmploymentEvent(
            Guid.NewGuid(), Guid.NewGuid(), EmploymentEventType.Hired,
            DateOnly.FromDateTime(DateTime.UtcNow), "", Guid.NewGuid());

        Assert.Equal(EmploymentEventType.Hired, item.EventType);
        Assert.Empty(item.Reason);
    }

    [Fact]
    public void Event_RejectsFutureEffectiveDate()
    {
        Assert.Throws<ArgumentException>(() => new EmployeeEmploymentEvent(
            Guid.NewGuid(), Guid.NewGuid(), EmploymentEventType.Hired,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1), "", Guid.NewGuid()));
    }

    [Fact]
    public void Event_RejectsMissingActor()
    {
        Assert.Throws<ArgumentException>(() => new EmployeeEmploymentEvent(
            Guid.NewGuid(), Guid.NewGuid(), EmploymentEventType.Hired,
            DateOnly.FromDateTime(DateTime.UtcNow), "", Guid.Empty));
    }
}
