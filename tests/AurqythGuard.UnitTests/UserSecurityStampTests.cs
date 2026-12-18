using AurqythGuard.Domain.Identity;

namespace AurqythGuard.UnitTests;

public sealed class UserSecurityStampTests
{
    [Fact]
    public void PasswordChangeRotatesSecurityStamp()
    {
        var user = CreateUser();
        var before = user.SecurityStamp;

        user.ChangePasswordHash("new-password-hash");

        Assert.NotEqual(before, user.SecurityStamp);
    }

    [Fact]
    public void DeactivationAndReactivationEachRotateSecurityStamp()
    {
        var user = CreateUser();
        var initial = user.SecurityStamp;

        user.Deactivate();
        var deactivated = user.SecurityStamp;

        user.Activate();

        Assert.NotEqual(initial, deactivated);
        Assert.NotEqual(deactivated, user.SecurityStamp);
        Assert.True(user.IsActive);
    }

    [Fact]
    public void MfaChangesRotateSecurityStamp()
    {
        var user = CreateUser();
        var initial = user.SecurityStamp;

        user.SetMfaSecret("protected-secret");
        var enrolled = user.SecurityStamp;
        user.EnableMfa();

        Assert.NotEqual(initial, enrolled);
        Assert.NotEqual(enrolled, user.SecurityStamp);
    }

    private static User CreateUser() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "employee@example.com", "initial-password-hash", "Employee");
}
