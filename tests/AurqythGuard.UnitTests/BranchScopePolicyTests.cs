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
    [Fact]
    public void ExplicitGrantsExpandAccessWithoutRemovingHomeBranch()
    {
        var home = Guid.NewGuid();
        var additional = new[] { Guid.NewGuid(), Guid.NewGuid() };
        Assert.True(BranchScopePolicy.TryResolve(null, home, additional, false, out var effective));
        Assert.NotNull(effective);
        Assert.Equal(3, effective!.Length);
        Assert.Contains(home, effective);
        Assert.Contains(additional[0], effective);
        Assert.Contains(additional[1], effective);
    }

    [Fact]
    public void UserCanSelectAnExplicitlyAssignedAdditionalBranch()
    {
        var home = Guid.NewGuid();
        var additional = Guid.NewGuid();
        Assert.True(BranchScopePolicy.TryResolve(additional, home, new[] { additional }, false, out var effective));
        Assert.Equal(new[] { additional }, effective);
    }

    [Fact]
    public void UserCannotSelectAnUnassignedBranch()
    {
        Assert.False(BranchScopePolicy.TryResolve(Guid.NewGuid(), Guid.NewGuid(), new[] { Guid.NewGuid() }, false, out var effective));
        Assert.Empty(effective!);
    }

    [Fact]
    public void TenantWideAccessIsRepresentedByNoBranchFilter()
    {
        Assert.True(BranchScopePolicy.TryResolve(null, Guid.NewGuid(), Array.Empty<Guid>(), true, out var effective));
        Assert.Null(effective);
    }

}
