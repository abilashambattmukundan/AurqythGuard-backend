using AurqythGuard.Domain.Identity;

namespace AurqythGuard.UnitTests;

public sealed class UserBranchAccessTests
{
    [Fact]
    public void NewGrantStartsActiveAndRecordsGrantor()
    {
        var grantor = Guid.NewGuid();
        var access = new UserBranchAccess(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), grantor);

        Assert.True(access.IsActive);
        Assert.Null(access.RevokedAt);
        Assert.Equal(grantor, access.GrantedByUserId);
    }

    [Fact]
    public void RevokeRecordsActorAndTimestamp()
    {
        var revokedBy = Guid.NewGuid();
        var revokedAt = DateTimeOffset.UtcNow;
        var access = CreateAccess();

        access.Revoke(revokedBy, revokedAt);

        Assert.False(access.IsActive);
        Assert.Equal(revokedBy, access.RevokedByUserId);
        Assert.Equal(revokedAt, access.RevokedAt);
    }

    [Fact]
    public void RevokedGrantCannotBeRevokedAgain()
    {
        var access = CreateAccess();
        access.Revoke(Guid.NewGuid(), DateTimeOffset.UtcNow);

        Assert.Throws<InvalidOperationException>(() => access.Revoke(Guid.NewGuid(), DateTimeOffset.UtcNow));
    }

    private static UserBranchAccess CreateAccess() =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
}
