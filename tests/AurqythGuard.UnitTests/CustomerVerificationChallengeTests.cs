using Xunit;
using AurqythGuard.Domain.Customers;

namespace AurqythGuard.UnitTests;

public sealed class CustomerVerificationChallengeTests
{
    [Fact]
    public void ValidSecret_VerifiesChallengeExactlyOnce()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = CreateChallenge(now);

        Assert.True(challenge.TryVerify(Hash('A'), now));
        Assert.Equal(CustomerVerificationState.Verified, challenge.State);
        Assert.Equal(now, challenge.VerifiedAt);
        Assert.False(challenge.TryVerify(Hash('A'), now.AddSeconds(1)));
    }

    [Fact]
    public void InvalidSecret_IncrementsAttemptsWithoutVerifying()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = CreateChallenge(now);

        Assert.False(challenge.TryVerify(Hash('B'), now));
        Assert.Equal(1, challenge.FailedAttempts);
        Assert.Equal(CustomerVerificationState.Pending, challenge.State);
    }

    [Fact]
    public void FifthInvalidAttempt_LocksChallenge()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = CreateChallenge(now);

        for (var attempt = 0; attempt < 5; attempt++)
            Assert.False(challenge.TryVerify(Hash('B'), now));

        Assert.Equal(5, challenge.FailedAttempts);
        Assert.Equal(CustomerVerificationState.Locked, challenge.State);
        Assert.False(challenge.TryVerify(Hash('A'), now));
    }

    [Fact]
    public void ExpiredChallenge_CannotBeVerified()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = CreateChallenge(now);

        Assert.False(challenge.TryVerify(Hash('A'), now.AddMinutes(11)));
        Assert.Equal(CustomerVerificationState.Expired, challenge.State);
    }

    private static CustomerVerificationChallenge CreateChallenge(DateTimeOffset now) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            CustomerVerificationMethod.Otp, "email", Hash('A'), now.AddMinutes(10));

    private static string Hash(char value) => new(value, 64);
}
