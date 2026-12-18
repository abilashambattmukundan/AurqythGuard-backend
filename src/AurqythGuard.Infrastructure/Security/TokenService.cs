using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Application.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace AurqythGuard.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 30;
}

public sealed class TokenService(JwtOptions options) : ITokenService
{
    public TokenPair Create(Guid userId, Guid tenantId, Guid employeeId,
        IEnumerable<string> roles, IEnumerable<string> permissions) =>
        Create(userId, tenantId, employeeId, roles, permissions, string.Empty);

    public TokenPair Create(Guid userId, Guid tenantId, Guid employeeId,
        IEnumerable<string> roles, IEnumerable<string> permissions, string securityStamp)
    {
        if (Encoding.UTF8.GetByteCount(options.SigningKey) < 32)
            throw new InvalidOperationException("JWT key must be at least 32 bytes.");
        if (string.IsNullOrWhiteSpace(securityStamp))
            throw new ArgumentException("A user security stamp is required.", nameof(securityStamp));

        var now = DateTimeOffset.UtcNow;
        var expiry = now.AddMinutes(options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new("tenant_id", tenantId.ToString()),
            new("employee_id", employeeId.ToString()),
            new("security_stamp", securityStamp),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(x => new Claim(ClaimTypes.Role, x)));
        claims.AddRange(permissions.Select(x => new Claim("permission", x)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey));
        var jwt = new JwtSecurityToken(options.Issuer, options.Audience, claims,
            now.UtcDateTime, expiry.UtcDateTime,
            new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        return new TokenPair(new JwtSecurityTokenHandler().WriteToken(jwt), expiry,
            refresh, now.AddDays(options.RefreshTokenDays));
    }

    public static string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
