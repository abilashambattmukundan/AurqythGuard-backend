using AurqythGuard.Api.Security;
namespace AurqythGuard.UnitTests;
public sealed class PasswordHashingTests
{
    [Fact]
    public void Hash_VerifiesCorrectPassword()
    {
        var hash = PasswordHashing.Hash("Correct Horse Battery Staple 92!");
        Assert.True(PasswordHashing.Verify("Correct Horse Battery Staple 92!", hash));
    }

    [Fact]
    public void Hash_RejectsIncorrectPassword()
    {
        var hash = PasswordHashing.Hash("Correct Horse Battery Staple 92!");
        Assert.False(PasswordHashing.Verify("incorrect-password", hash));
    }

    [Fact]
    public void Verify_RejectsMalformedHash() => Assert.False(PasswordHashing.Verify("test", "not-a-hash"));
}
