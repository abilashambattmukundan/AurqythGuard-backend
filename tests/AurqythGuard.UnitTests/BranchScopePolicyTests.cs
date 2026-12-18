using AurqythGuard.Api;

namespace AurqythGuard.UnitTests;

public sealed class BranchScopePolicyTests
{
    [Fact]
    public void TenantWideManagerCanRequestAllBranches()
    {
        Assert.True(BranchScopePolicy.TryResolve(null, Guid.NewGuid(), true, out var effective));
        Assert.Null(effective);
    }

    [Fact]
    public void TenantWideManagerCanRequestOneBranch()
    {
        var requested = Guid.NewGuid();
        Assert.True(BranchScopePolicy.TryResolve(requested, Guid.NewGuid(), true, out var effective));
        Assert.Equal(requested, effective);
    }

    [Fact]
    public void OrdinaryEmployeeIsRestrictedToHomeBranchWhenNoFilterIsSupplied()
    {
        var home = Guid.NewGuid();
        Assert.True(BranchScopePolicy.TryResolve(null, home, false, out var effective));
        Assert.Equal(home, effective);
    }

    [Fact]
    public void OrdinaryEmployeeCanRequestTheirHomeBranch()
    {
        var home = Guid.NewGuid();
        Assert.True(BranchScopePolicy.TryResolve(home, home, false, out var effective));
        Assert.Equal(home, effective);
    }

    [Fact]
    public void OrdinaryEmployeeCannotRequestAnotherBranch()
    {
        Assert.False(BranchScopePolicy.TryResolve(Guid.NewGuid(), Guid.NewGuid(), false, out var effective));
        Assert.Null(effective);
    }

    [Fact]
    public void UserWithoutHomeBranchCannotReadBranchReports()
    {
        Assert.False(BranchScopePolicy.TryResolve(null, null, false, out var effective));
        Assert.Null(effective);
    }
}
