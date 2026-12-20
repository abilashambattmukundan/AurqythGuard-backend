using System.IdentityModel.Tokens.Jwt;
using AurqythGuard.Infrastructure.Security;

namespace AurqythGuard.UnitTests;

public sealed class TokenServiceCompatibilityTests
{
    [Fact]
    public void LegacyCreateOverload_RemainsUsableWithoutSecurityStampClaim()
    {
        var service = CreateService();

        var tokens = service.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Array.Empty<string>(), Array.Empty<string>());

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);
        Assert.DoesNotContain(jwt.Claims, claim => claim.Type == "security_stamp");
    }

    [Fact]
    public void ApplicationCreateOverload_IncludesRequiredSecurityStamp()
    {
        var service = CreateService();

        var tokens = service.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Array.Empty<string>(), Array.Empty<string>(), "current-stamp");

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);
        Assert.Equal("current-stamp", jwt.Claims.Single(claim => claim.Type == "security_stamp").Value);
    }

    [Fact]
    public void ApplicationCreateOverload_RejectsMissingSecurityStamp()
    {
        var service = CreateService();

        Assert.Throws<ArgumentException>(() => service.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Array.Empty<string>(), Array.Empty<string>(), " "));
    }

    private static TokenService CreateService() => new(new JwtOptions
    {
        Issuer = "aurqythguard-tests",
        Audience = "aurqythguard-api",
        SigningKey = "test-signing-key-with-at-least-32-bytes-long",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 30
    });
}
