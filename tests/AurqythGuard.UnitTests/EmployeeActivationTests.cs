using AurqythGuard.Domain.Employees;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeActivationTests
{
    [Fact]
    public void InvitationAcceptanceActivatesInvitedEmployeeAndSetsJoiningDate()
    {
        var employee = CreateEmployee();
        var joiningDate = new DateOnly(2026, 12, 19);

        employee.Activate(joiningDate);

        Assert.Equal(EmploymentStatus.Active, employee.Status);
        Assert.Equal(joiningDate, employee.JoiningDate);
    }

    [Fact]
    public void ActivatingAlreadyActiveEmployeeDoesNotResetOriginalJoiningDate()
    {
        var employee = CreateEmployee();
        var originalJoiningDate = new DateOnly(2026, 1, 10);
        employee.Activate(originalJoiningDate);

        employee.Activate(new DateOnly(2026, 12, 19));

        Assert.Equal(originalJoiningDate, employee.JoiningDate);
        Assert.Equal(EmploymentStatus.Active, employee.Status);
    }

    [Theory]
    [InlineData(EmploymentStatus.Suspended)]
    [InlineData(EmploymentStatus.Terminated)]
    public void SuspendedOrTerminatedEmployeeCannotBeActivatedThroughInvitation(EmploymentStatus status)
    {
        var employee = CreateEmployee();
        employee.Activate(new DateOnly(2026, 1, 10));
        if (status == EmploymentStatus.Suspended) employee.Suspend();
        else employee.Terminate();

        Assert.Throws<InvalidOperationException>(() => employee.Activate(new DateOnly(2026, 12, 19)));
        Assert.Equal(status, employee.Status);
    }

    private static Employee CreateEmployee() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "EMP-001", "Test", "Employee", "employee@example.com", "+910000000000");
}
