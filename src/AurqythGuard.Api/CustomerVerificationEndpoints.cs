using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Customers;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Notifications;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Api;

public sealed record CreateCustomerRequest(Guid BranchId, string CustomerCode, string FullName, string? Email, string? Phone);
public sealed record RequestCustomerOtpRequest(Guid? VisitId, string Channel);
public sealed record IssueCustomerQrRequest(Guid VisitId);
public sealed record ConfirmCustomerVerificationRequest(Guid ChallengeId, string Code);
public sealed record ConfirmCustomerQrRequest(Guid ChallengeId, string Token);

public static class CustomerVerificationEndpoints
{
    public static IEndpointRouteBuilder MapCustomerVerificationEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapPost("/customers", CreateCustomer).RequireAuthorization("permission:customer.manage");
        api.MapGet("/customers", ListCustomers).RequireAuthorization("permission:customer.read");
        api.MapPost("/customers/{customerId:guid}/verification/otp", RequestOtp)
            .RequireAuthorization("permission:customer.verify").RequireRateLimiting("auth");
        api.MapPost("/customers/{customerId:guid}/verification/qr", IssueQr)
            .RequireAuthorization("permission:customer.verify").RequireRateLimiting("qr");
        api.MapPost("/customer-verification/confirm-otp", ConfirmOtp)
            .AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/customer-verification/confirm-qr", ConfirmQr)
            .AllowAnonymous().RequireRateLimiting("qr");
        return app;
    }

    private static async Task<IResult> CreateCustomer(
        CreateCustomerRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null)
            return Results.Forbid();
        if (string.IsNullOrWhiteSpace(request.CustomerCode) || string.IsNullOrWhiteSpace(request.FullName) || request.CustomerCode.Trim().Length > 40 || request.FullName.Trim().Length > 160 || (request.Email?.Trim().Length ?? 0) > 254 || (request.Phone?.Trim().Length ?? 0) > 32)
            return Results.BadRequest(new { code = "invalid_customer", message = "Customer code and full name are required." });
        if (string.IsNullOrWhiteSpace(request.Email) && string.IsNullOrWhiteSpace(request.Phone))
            return Results.BadRequest(new { code = "contact_required", message = "At least one email or phone contact is required." });

        var branchExists = await db.Branches.AnyAsync(
            x => x.Id == request.BranchId && x.TenantId == actor.TenantId, ct);
        if (!branchExists)
            return Results.BadRequest(new { code = "invalid_branch", message = "The branch does not belong to the current tenant." });
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct)).Allowed)
            return Results.NotFound();

        var code = request.CustomerCode.Trim().ToUpperInvariant();
        var duplicate = await db.Customers.AnyAsync(
            x => x.TenantId == actor.TenantId && x.CustomerCode == code, ct);
        if (duplicate)
            return Results.Conflict(new { code = "customer_code_exists", message = "A customer with this code already exists." });

        Customer customer;
        try
        {
            customer = new Customer(actor.TenantId.Value, request.BranchId, code,
                request.FullName, request.Email, request.Phone);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { code = "invalid_customer", message = ex.Message });
        }

        db.Customers.Add(customer);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "CustomerCreated",
            "Customer", customer.Id.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/v1/customers/{customer.Id}", new
        {
            id = customer.Id, customerCode = customer.CustomerCode, fullName = customer.FullName,
            email = customer.Email, phone = customer.Phone, status = customer.Status.ToString()
        });
    }

    private static async Task<IResult> ListCustomers(
        AppDbContext db, ICurrentActor actor, HttpContext http, string? search, int? take, CancellationToken ct)
    {
        if (actor.TenantId is null)
            return Results.Forbid();

        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var query = db.Customers.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null)
            query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.CustomerCode.Contains(term) || x.FullName.Contains(term) ||
                (x.Email != null && x.Email.Contains(term)) || (x.Phone != null && x.Phone.Contains(term)));
        }

        var rows = await query.OrderBy(x => x.FullName).Take(Math.Clamp(take ?? 50, 1, 100))
            .Select(x => new
            {
                id = x.Id, branchId = x.BranchId, customerCode = x.CustomerCode,
                fullName = x.FullName, email = x.Email, phone = x.Phone,
                status = x.Status.ToString(), emailVerifiedAt = x.EmailVerifiedAt,
                phoneVerifiedAt = x.PhoneVerifiedAt
            }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> RequestOtp(
        Guid customerId, RequestCustomerOtpRequest request, AppDbContext db, ICurrentActor actor,
        IConfiguration configuration, INotificationPayloadProtector payloadProtector, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null)
            return Results.Forbid();

        var customer = await db.Customers.FirstOrDefaultAsync(
            x => x.Id == customerId && x.TenantId == actor.TenantId && x.Status == CustomerStatus.Active, ct);
        if (customer is null)
            return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, customer.BranchId, ct)).Allowed)
            return Results.NotFound();

        var channel = (request.Channel ?? "").Trim().ToLowerInvariant();
        var destination = channel switch
        {
            "email" => customer.Email,
            "sms" => customer.Phone,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(destination))
            return Results.BadRequest(new { code = "contact_unavailable", message = "The selected customer contact method is unavailable." });

        if (request.VisitId is Guid visitId)
        {
            var visit = await (from item in db.Visits.AsNoTracking()
                join employee in db.Employees.AsNoTracking() on new { item.TenantId, item.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                where item.Id == visitId && item.TenantId == actor.TenantId
                select new { BranchId = employee.BranchId, item.CustomerId }).FirstOrDefaultAsync(ct);
            if (visit is null || visit.BranchId != customer.BranchId || visit.CustomerId != customerId)
                return Results.BadRequest(new { code = "invalid_visit", message = "The visit must be assigned to this customer and belong to the same branch." });
        }

        var now = DateTimeOffset.UtcNow;
        var recentRequests = await db.CustomerVerificationChallenges.CountAsync(
            x => x.TenantId == actor.TenantId && x.CustomerId == customerId &&
                 x.Method == CustomerVerificationMethod.Otp && x.CreatedAt >= now.AddMinutes(-1), ct);
        if (recentRequests >= 3)
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        if (!TryGetHmacKey(configuration, out var key))
            return Results.Problem("Customer verification is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);

        var previous = await db.CustomerVerificationChallenges.Where(
            x => x.TenantId == actor.TenantId && x.CustomerId == customerId &&
                 x.Method == CustomerVerificationMethod.Otp && x.Channel == channel &&
                 x.State == CustomerVerificationState.Pending).ToListAsync(ct);
        foreach (var item in previous)
            item.Revoke();

        var challengeId = Guid.NewGuid();
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var expiresAt = now.AddMinutes(10);
        var hash = HashSecret(challengeId, code, key);
        var challenge = new CustomerVerificationChallenge(challengeId, actor.TenantId.Value,
            customerId, request.VisitId, CustomerVerificationMethod.Otp, channel, hash, expiresAt);

        var payload = JsonSerializer.Serialize(new
        {
            destination,
            code,
            challengeId,
            expiresAt,
            message = $"Your AurqythGuard verification code is {code}. It expires in 10 minutes."
        });
        db.CustomerVerificationChallenges.Add(challenge);
        var protectedPayload = payloadProtector.Protect(payload);
        db.NotificationOutbox.Add(new NotificationOutbox(actor.TenantId.Value, null, channel,
            "customer-verification-otp", protectedPayload));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "CustomerVerificationOtpRequested",
            "Customer", customerId.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);

        return Results.Accepted($"/api/v1/customer-verification/challenges/{challengeId}", new
        {
            challengeId, expiresAt, channel, destination = MaskDestination(channel, destination)
        });
    }

    private static async Task<IResult> IssueQr(
        Guid customerId, IssueCustomerQrRequest request, AppDbContext db, ICurrentActor actor,
        IConfiguration configuration, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null)
            return Results.Forbid();

        var customer = await db.Customers.FirstOrDefaultAsync(
            x => x.Id == customerId && x.TenantId == actor.TenantId && x.Status == CustomerStatus.Active, ct);
        if (customer is null)
            return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, customer.BranchId, ct)).Allowed)
            return Results.NotFound();

        var visit = await (from item in db.Visits.AsNoTracking()
            join employee in db.Employees.AsNoTracking() on new { item.TenantId, item.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
            where item.Id == request.VisitId && item.TenantId == actor.TenantId
            select new { BranchId = employee.BranchId, item.CustomerId }).FirstOrDefaultAsync(ct);
        if (visit is null || visit.BranchId != customer.BranchId || visit.CustomerId != customerId)
            return Results.BadRequest(new { code = "invalid_visit", message = "The visit must be assigned to this customer and belong to the same branch." });

        if (!TryGetHmacKey(configuration, out var key))
            return Results.Problem("Customer verification is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);

        var now = DateTimeOffset.UtcNow;
        var previous = await db.CustomerVerificationChallenges.Where(
            x => x.TenantId == actor.TenantId && x.CustomerId == customerId &&
                 x.VisitId == request.VisitId && x.Method == CustomerVerificationMethod.Qr &&
                 x.State == CustomerVerificationState.Pending).ToListAsync(ct);
        foreach (var item in previous)
            item.Revoke();

        var challengeId = Guid.NewGuid();
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var expiresAt = now.AddMinutes(5);
        var challenge = new CustomerVerificationChallenge(challengeId, actor.TenantId.Value,
            customerId, request.VisitId, CustomerVerificationMethod.Qr, "qr",
            HashSecret(challengeId, token, key), expiresAt);
        db.CustomerVerificationChallenges.Add(challenge);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "CustomerVisitQrIssued",
            "CustomerVisit", request.VisitId.ToString(), http.TraceIdentifier, ct);
        await transaction.CommitAsync(ct);

        return Results.Ok(new { challengeId, visitId = request.VisitId, token, expiresAt });
    }

    private static async Task<IResult> ConfirmOtp(
        ConfirmCustomerVerificationRequest request, AppDbContext db, ITenantContext tenantContext, IConfiguration configuration,
        AuditWriter audit, ITokenService tokenService, HttpContext http, CancellationToken ct)
    {
        if (request.ChallengeId == Guid.Empty || string.IsNullOrWhiteSpace(request.Code) ||
            request.Code.Length != 6 || request.Code.Any(x => !char.IsAsciiDigit(x)))
            return Results.BadRequest(new { code = "invalid_verification", message = "A valid challenge identifier and six-digit code are required." });

        var tenantId = await db.Database.SqlQuery<Guid?>(
            $"SELECT public.app_resolve_customer_challenge_tenant({request.ChallengeId}, {CustomerVerificationMethod.Otp.ToString()}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if (tenantId is null)
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The verification challenge is invalid or expired." });
        await tenantContext.ApplyAsync(db, tenantId.Value, ct);

        var challenge = await db.CustomerVerificationChallenges.FirstOrDefaultAsync(
            x => x.Id == request.ChallengeId && x.Method == CustomerVerificationMethod.Otp, ct);
        if (challenge is null || !TryGetHmacKey(configuration, out var key))
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The verification challenge is invalid or expired." });

        var customer = await db.Customers.FirstOrDefaultAsync(
            x => x.Id == challenge.CustomerId && x.TenantId == challenge.TenantId &&
                 x.Status == CustomerStatus.Active, ct);
        if (customer is null)
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The verification challenge is invalid or expired." });

        if (challenge.VisitId is Guid otpVisitId && !await db.Visits.AnyAsync(x => x.Id == otpVisitId && x.TenantId == challenge.TenantId && x.CustomerId == challenge.CustomerId, ct))
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The verification challenge is invalid or expired." });

        var verified = challenge.TryVerify(HashSecret(challenge.Id, request.Code, key), DateTimeOffset.UtcNow);
        if (!verified)
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(new { code = "challenge_already_used" }); }
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The verification challenge is invalid or expired." });
        }

        customer.MarkContactVerified(challenge.Channel, challenge.VerifiedAt!.Value);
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
        var accessToken = tokenService.CreateCustomerAccessToken(challenge.CustomerId, challenge.TenantId);
        return Results.Ok(new
        {
            verified = true,
            customerId = challenge.CustomerId,
            visitId = challenge.VisitId,
            verifiedAt = challenge.VerifiedAt,
            accessToken,
            tokenType = "Bearer",
            expiresInSeconds = 900
        });
    }

    private static async Task<IResult> ConfirmQr(
        ConfirmCustomerQrRequest request, AppDbContext db, ITenantContext tenantContext, IConfiguration configuration,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (request.ChallengeId == Guid.Empty || string.IsNullOrWhiteSpace(request.Token))
            return Results.BadRequest(new { code = "invalid_verification", message = "A challenge identifier and QR token are required." });

        var tenantId = await db.Database.SqlQuery<Guid?>(
            $"SELECT public.app_resolve_customer_challenge_tenant({request.ChallengeId}, {CustomerVerificationMethod.Qr.ToString()}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if (tenantId is null)
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The QR challenge is invalid or expired." });
        await tenantContext.ApplyAsync(db, tenantId.Value, ct);

        var challenge = await db.CustomerVerificationChallenges.FirstOrDefaultAsync(
            x => x.Id == request.ChallengeId && x.Method == CustomerVerificationMethod.Qr, ct);
        if (challenge is null || !TryGetHmacKey(configuration, out var key))
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The QR challenge is invalid or expired." });

        var customerExists = await db.Customers.AnyAsync(
            x => x.Id == challenge.CustomerId && x.TenantId == challenge.TenantId &&
                 x.Status == CustomerStatus.Active, ct);
        if (!customerExists)
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The QR challenge is invalid or expired." });

        if (challenge.VisitId is not Guid qrVisitId || !await db.Visits.AnyAsync(x => x.Id == qrVisitId && x.TenantId == challenge.TenantId && x.CustomerId == challenge.CustomerId, ct))
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The QR challenge is invalid or expired." });

        var verified = challenge.TryVerify(HashSecret(challenge.Id, request.Token, key), DateTimeOffset.UtcNow);
        if (!verified)
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Results.Conflict(new { code = "challenge_already_used" }); }
            return Results.BadRequest(new { code = "invalid_or_expired_challenge", message = "The QR challenge is invalid or expired." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync(challenge.TenantId, null, "CustomerVisitQrConfirmed",
                "CustomerVisit", challenge.VisitId?.ToString() ?? "", http.TraceIdentifier, ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new { code = "challenge_already_used" });
        }
        return Results.Ok(new { verified = true, customerId = challenge.CustomerId, visitId = challenge.VisitId, verifiedAt = challenge.VerifiedAt });
    }

    private static bool TryGetHmacKey(IConfiguration configuration, out byte[] key)
    {
        var configured = configuration["Jwt:SigningKey"] ?? "";
        key = Encoding.UTF8.GetBytes(configured);
        return key.Length >= 32;
    }

    private static string HashSecret(Guid challengeId, string secret, byte[] key) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{challengeId:N}:{secret}")));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string MaskDestination(string channel, string destination)
    {
        if (channel == "email")
        {
            var at = destination.IndexOf('@');
            if (at <= 1) return "***";
            return $"{destination[0]}***{destination[(at - 1)..]}";
        }
        var digits = new string(destination.Where(char.IsDigit).ToArray());
        return digits.Length <= 4 ? "****" : $"******{digits[^4..]}";
    }
}
