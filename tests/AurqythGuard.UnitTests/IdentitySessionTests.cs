using AurqythGuard.Domain.Identity;

namespace AurqythGuard.UnitTests;

public sealed class IdentitySessionTests
{
    [Fact]
    public void RefreshToken_RetainsSafeDeviceMetadata_AndRevocationIsOneWay()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(tenantId, userId, new string('A', 64), now.AddDays(7),
            "device-123", "Mozilla/5.0 test", "192.0.2.10");

        Assert.Equal("device-123", token.DeviceId);
        Assert.Equal("Mozilla/5.0 test", token.UserAgent);
        Assert.Equal("192.0.2.10", token.IpAddress);
        Assert.True(token.IsActive(now));

        Assert.True(token.Revoke(null, now.AddMinutes(1)));
        Assert.False(token.IsActive(now.AddMinutes(2)));
        Assert.Equal(now.AddMinutes(1), token.RevokedAt);
        Assert.False(token.Revoke(null, now.AddMinutes(3)));
    }

    [Fact]
    public void RefreshToken_RotationLinksOnlyHashedReplacement()
    {
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), new string('B', 64),
            DateTimeOffset.UtcNow.AddDays(7), "web", "Browser", "192.0.2.20");
        var replacementHash = new string('C', 64);

        Assert.True(token.Revoke(replacementHash, DateTimeOffset.UtcNow));
        Assert.Equal(replacementHash, token.ReplacedByTokenHash);
        Assert.DoesNotContain("raw-token", token.TokenHash, StringComparison.Ordinal);
    }
}
