namespace AurqythGuard.Application.Abstractions;
public sealed record TokenPair(string AccessToken,DateTimeOffset AccessTokenExpiresAt,string RefreshToken,DateTimeOffset RefreshTokenExpiresAt);
public interface ITokenService { TokenPair Create(Guid userId,Guid tenantId,Guid employeeId,IEnumerable<string> roles,IEnumerable<string> permissions); }
