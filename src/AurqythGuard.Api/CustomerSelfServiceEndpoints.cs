using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Customers;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CustomerSelfServiceOtpRequest(string TenantCode, string CustomerCode, string Channel);
public sealed record CustomerSelfServiceOtpConfirmRequest(string TenantCode, string CustomerCode, string Channel, string Code);

public static class CustomerSelfServiceEndpoints
{
    public static IEndpointRouteBuilder MapCustomerSelfServiceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/customer-access/request-otp", RequestOtp)
            .AllowAnonymous()
            .RequireRateLimiting("auth");
        app.MapPost("/api/v1/customer-access/confirm-otp", ConfirmOtp)
            .AllowAnonymous()
            .RequireRateLimiting("auth");
        return app;
    }

    private static async Task<IResult> RequestOtp(
        CustomerSelfServiceOtpRequest request,
        AppDbContext db,
        IConfiguration configuration,
        INotificationPayloadProtector payloadProtector,
        CancellationToken ct)
    {
        // Always return the same response so callers cannot enumerate customer accounts.
        var accepted = Results.Accepted(value: new
        {
            accepted = true,
            message = "If the supplied customer details match an active account, a verification code will be sent."
        });

        var tenantCode = (request.TenantCode ?? "").Trim().ToUpperInvariant();
        var customerCode = (request.CustomerCode ?? "").Trim().ToUpperInvariant();
        var channel = (request.Channel ?? "").Trim().ToLowerInvariant();
        if (tenantCode.Length is < 2 or > 32 || customerCode.Length is < 1 or > 40 ||
            channel is not ("email" or "sms"))
            return accepted;

        var match = await (from tenant in db.Tenants.AsNoTracking()
            join customer in db.Customers on tenant.Id equals customer.TenantId
            where tenant.IsActive && tenant.Code == tenantCode &&
                  customer.CustomerCode == customerCode && customer.Status == CustomerStatus.Active
            select new { Customer = customer, TenantId = tenant.Id }).SingleOrDefaultAsync(ct);

        if (match is null)
            return accepted;

        var destination = channel == "email" ? match.Customer.Email : match.Customer.Phone;
        if (string.IsNullOrWhiteSpace(destination) || !TryGetHmacKey(configuration, out var key))
            return accepted;

        var now = DateTimeOffset.UtcNow;
        var recentRequests = await db.CustomerVerificationChallenges.CountAsync(
            x => x.TenantId == match.TenantId && x.CustomerId == match.Customer.Id &&
                 x.Method == CustomerVerificationMethod.Otp && x.CreatedAt >= now.AddMinutes(-1), ct);
        if (recentRequests >= 3)
            return accepted;

        var previous = await db.CustomerVerificationChallenges.Where(
            x => x.TenantId == match.TenantId && x.CustomerId == match.Customer.Id &&
                 x.Method == CustomerVerificationMethod.Otp && x.Channel == channel &&
                 x.State == CustomerVerificationState.Pending).ToListAsync(ct);
        foreach (var item in previous)
            item.Revoke();

        var challengeId = Guid.NewGuid();
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var expiresAt = now.AddMinutes(10);
        var hash = Convert.ToHexString(HMACSHA256.HashData(
            key, Encoding.UTF8.GetBytes($"{challengeId:N}:{code}")));
        var challenge = new CustomerVerificationChallenge(
            challengeId, match.TenantId, match.Customer.Id, null,
            CustomerVerificationMethod.Otp, channel, hash, expiresAt);

        var payload = JsonSerializer.Serialize(new
        {
            destination,
            code,
            challengeId,
            expiresAt,
            message = $"Your AurqythGuard verification code is {code}. It expires in 10 minutes."
        });
        db.CustomerVerificationChallenges.Add(challenge);
        db.NotificationOutbox.Add(new NotificationOutbox(
            match.TenantId, null, channel, "customer-verification-otp",
            payloadProtector.Protect(payload)));
        await db.SaveChangesAsync(ct);

        return accepted;
    }

    private static async Task<IResult> ConfirmOtp(
        CustomerSelfServiceOtpConfirmRequest request,
        AppDbContext db,
        IConfiguration configuration,
        ITokenService tokenService,
        AuditWriter audit,
        HttpContext http,
        CancellationToken ct)
    {
        var tenantCode = (request.TenantCode ?? "").Trim().ToUpperInvariant();
        var customerCode = (request.CustomerCode ?? "").Trim().ToUpperInvariant();
        var channel = (request.Channel ?? "").Trim().ToLowerInvariant();
        var code = (request.Code ?? "").Trim();
        if (tenantCode.Length is < 2 or > 32 || customerCode.Length is < 1 or > 40 ||
            channel is not ("email" or "sms") || code.Length != 6 || code.Any(c => !char.IsAsciiDigit(c)) ||
            !TryGetHmacKey(configuration, out var key))
            return Results.BadRequest(new { code = "invalid_or_expired_challenge" });

        var challenge = await (from tenant in db.Tenants.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on tenant.Id equals customer.TenantId
            join item in db.CustomerVerificationChallenges on customer.Id equals item.CustomerId
            where tenant.IsActive && tenant.Code == tenantCode &&
                  customer.CustomerCode == customerCode && customer.Status == CustomerStatus.Active &&
                  item.TenantId == tenant.Id && item.Method == CustomerVerificationMethod.Otp &&
                  item.Channel == channel && item.State == CustomerVerificationState.Pending
            orderby item.CreatedAt descending
            select item).FirstOrDefaultAsync(ct);

        if (challenge is null)
            return Results.BadRequest(new { code = "invalid_or_expired_challenge" });

        var customerAccount = await db.Customers.FirstOrDefaultAsync(
            x => x.Id == challenge.CustomerId && x.TenantId == challenge.TenantId &&
                 x.Status == CustomerStatus.Active, ct);
        if (customerAccount is null ||
            !challenge.TryVerify(Convert.ToHexString(HMACSHA256.HashData(
                key, Encoding.UTF8.GetBytes($"{challenge.Id:N}:{code}"))), DateTimeOffset.UtcNow))
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(new { code = "challenge_already_used" }); }
            return Results.BadRequest(new { code = "invalid_or_expired_challenge" });
        }

        customerAccount.MarkContactVerified(channel, challenge.VerifiedAt!.Value);
        var now = DateTimeOffset.UtcNow;
        var rawRefreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)).TrimEnd('=').Replace('+','-').Replace('/','_');
        var refreshExpiry = now.AddDays(30);
        db.CustomerRefreshTokens.Add(new CustomerRefreshToken(challenge.TenantId, challenge.CustomerId,
            SessionService.Hash(rawRefreshToken), refreshExpiry,
            http.Request.Headers["X-Device-Id"].FirstOrDefault(), http.Request.Headers["User-Agent"].ToString(),
            http.Connection.RemoteIpAddress?.ToString()));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(challenge.TenantId, null, "CustomerContactVerified",
                "Customer", challenge.CustomerId.ToString(), http.TraceIdentifier, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new { code = "challenge_already_used" });
        }

        var webClient = string.Equals(http.Request.Headers["X-Client-Type"].FirstOrDefault(), "web", StringComparison.OrdinalIgnoreCase);
        if (webClient)
        {
            http.Response.Cookies.Delete("aurqythguard.refresh", new CookieOptions
            {
                HttpOnly = true, Secure = http.Request.IsHttps,
                SameSite = http.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/api/v1/identity"
            });
            http.Response.Cookies.Append("aurqythguard.customer.refresh", rawRefreshToken, new CookieOptions
            {
                HttpOnly = true, Secure = http.Request.IsHttps,
                SameSite = http.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/api/v1", Expires = refreshExpiry, IsEssential = true
            });
        }
        return Results.Ok(new
        {
            verified = true,
            customerId = challenge.CustomerId,
            accessToken = tokenService.CreateCustomerAccessToken(challenge.CustomerId, challenge.TenantId),
            tokenType = "Bearer",
            expiresInSeconds = 900,
            refreshToken = webClient ? null : rawRefreshToken,
            refreshTokenExpiresAt = webClient ? (DateTimeOffset?)null : refreshExpiry
        });
    }

    private static bool TryGetHmacKey(IConfiguration configuration, out byte[] key)
    {
        key = Encoding.UTF8.GetBytes(configuration["Jwt:SigningKey"] ?? "");
        return key.Length >= 32;
    }
}
