using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using AurqythGuard.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class Endpoints
{
    public static IEndpointRouteBuilder MapAurqythGuardEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/health", () => Results.Ok(new { status = "ok", service = "aurqythguard-api", utc = DateTimeOffset.UtcNow })).AllowAnonymous();
        api.MapPost("/identity/bootstrap-owner", BootstrapTenantOwner).AllowAnonymous().RequireRateLimiting("bootstrap");
        api.MapPost("/identity/login", Login).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/refresh", Refresh).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/logout", Logout).RequireAuthorization();
        api.MapGet("/identity/me", (ICurrentActor actor) => actor.IsAuthenticated
            ? Results.Ok(new { userId = actor.UserId, tenantId = actor.TenantId, employeeId = actor.EmployeeId })
            : Results.Unauthorized()).RequireAuthorization();
        api.MapPost("/tenants", CreateTenant).RequireAuthorization("permission:tenant.manage");
        api.MapPost("/branches", CreateBranch).RequireAuthorization("permission:branch.manage");
        api.MapPost("/employees", CreateEmployee).RequireAuthorization("permission:employee.manage");
        api.MapGet("/employees", ListEmployees).RequireAuthorization("permission:employee.read");
        api.MapPost("/attendance/events", RecordAttendance).RequireAuthorization("permission:attendance.record");
        api.MapGet("/attendance/me", MyAttendance).RequireAuthorization();
        api.MapPost("/attendance/qr-challenges", CreateQrChallenge).RequireAuthorization("permission:attendance.qr.issue").RequireRateLimiting("qr");
        api.MapPost("/attendance/qr-redeem", RedeemQr).RequireAuthorization("permission:attendance.record").RequireRateLimiting("qr");
        return app;
    }

    private static async Task<IResult> BootstrapTenantOwner(BootstrapTenantOwnerRequest request,
        AppDbContext db, IConfiguration configuration, HttpContext context, CancellationToken ct)
    {
        var configuredKey = configuration["Bootstrap:EnrollmentKey"];
        var suppliedKey = context.Request.Headers["X-Bootstrap-Key"].ToString();
        if (string.IsNullOrWhiteSpace(configuredKey) || configuredKey.Length < 32 ||
            string.IsNullOrWhiteSpace(suppliedKey) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configuredKey), Encoding.UTF8.GetBytes(suppliedKey)))
            return Results.Unauthorized();

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 12)
            return Results.BadRequest(new ApiError("weak_password", "Owner password must contain at least 12 characters.", null));
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new ApiError("invalid_timezone", "Unknown time zone.", null)); }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7412381)", ct);
        if (await db.Tenants.AnyAsync(ct))
            return Results.Conflict(new ApiError("bootstrap_closed", "Tenant bootstrap is already closed.", null));
        var tenant = new Tenant(request.TenantName, request.TenantCode);
        db.Tenants.Add(tenant);
        var branch = new Branch(tenant.Id, request.BranchName, request.BranchCode, request.TimeZoneId);
        db.Branches.Add(branch);
        var employee = new Employee(tenant.Id, branch.Id, request.EmployeeCode, request.FirstName,
            request.LastName, request.Email, request.Phone);
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        db.Employees.Add(employee);
        var user = new User(tenant.Id, employee.Id, request.Email, PasswordHashing.Hash(request.Password),
            $"{request.FirstName} {request.LastName}".Trim());
        db.Users.Add(user);

        var role = new Role(tenant.Id, "Owner", "OWNER", "Tenant owner with full tenant-scoped permissions.");
        db.Roles.Add(role);
        var permissionCodes = new[]
        {
            "tenant.manage", "branch.manage", "employee.manage", "employee.read",
            "attendance.record", "attendance.qr.issue", "attendance.review",
            "schedule.manage", "visit.manage", "request.manage", "expense.manage", "audit.read"
        };
        var permissions = permissionCodes.Select(code => new Permission(code, $"Permission: {code}")).ToList();
        db.Permissions.AddRange(permissions);
        db.UserRoles.Add(new UserRole(tenant.Id, user.Id, role.Id));
        db.RolePermissions.AddRange(permissions.Select(permission => new RolePermission(role.Id, permission.Id)));

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("bootstrap_conflict", "Bootstrap could not be completed. Verify that the database is empty and identifiers are unique.", null));
        }

        return Results.Created($"/api/v1/tenants/{tenant.Id}/owner", new
        {
            tenantId = tenant.Id,
            branchId = branch.Id,
            employeeId = employee.Id,
            userId = user.Id,
            message = "Owner account created. Sign in using tenant code, email and password."
        });
    }

    private static async Task<IResult> Login(LoginRequest request, AppDbContext db, ITokenService tokens,
        SessionService sessions, JwtOptions jwt, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TenantCode) || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return Results.BadRequest(new ApiError("invalid_credentials", "Tenant code, email and password are required.", null));

        var tenantCode = request.TenantCode.Trim().ToUpperInvariant();
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.Code == tenantCode && x.IsActive, ct);
        if (tenant is null) return Results.Unauthorized();

        var user = await db.Users.FirstOrDefaultAsync(
            x => x.TenantId == tenant.Id && x.NormalizedEmail == request.Email.Trim().ToUpperInvariant() && x.IsActive, ct);
        if (user is null || !PasswordHashing.Verify(request.Password, user.PasswordHash))
            return Results.Unauthorized();

        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        var pair = tokens.Create(user.Id, user.TenantId, user.EmployeeId, roles, permissions);
        var refreshExpiry = DateTimeOffset.UtcNow.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90));
        var issued = await sessions.CreateAsync(user.TenantId, user.Id, refreshExpiry,
            context.Request.Headers["X-Device-Id"].FirstOrDefault(),
            context.Request.Headers["User-Agent"].ToString(),
            context.Connection.RemoteIpAddress?.ToString(), ct);
        user.RecordLogin();
        await db.SaveChangesAsync(ct);
        return Results.Ok(new LoginResponse(pair.AccessToken, pair.AccessTokenExpiresAt, issued.RawToken, refreshExpiry));
    }

    private static async Task<IResult> Refresh(RefreshRequest request, AppDbContext db, ITokenService tokens,
        SessionService sessions, JwtOptions jwt, HttpContext context, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rotated = await sessions.RotateAsync(request.RefreshToken, now,
            now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90)),
            context.Request.Headers["X-Device-Id"].FirstOrDefault(),
            context.Request.Headers.UserAgent.ToString(),
            context.Connection.RemoteIpAddress?.ToString(), ct);
        if (!rotated.Success || string.IsNullOrWhiteSpace(rotated.ReplacedBy))
            return Results.Unauthorized();

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == rotated.UserId && x.TenantId == rotated.TenantId && x.IsActive, ct);
        if (user is null) return Results.Unauthorized();
        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        var pair = tokens.Create(user.Id, user.TenantId, user.EmployeeId, roles, permissions);
        return Results.Ok(new RefreshResponse(pair.AccessToken, pair.AccessTokenExpiresAt,
            rotated.ReplacedBy, now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90))));
    }

    private static async Task<IResult> Logout(RefreshRequest request, SessionService sessions, ICurrentActor actor, CancellationToken ct)
    {
        if (!actor.IsAuthenticated) return Results.Unauthorized();
        if (actor.TenantId is null || actor.UserId is null) return Results.Unauthorized();
        await sessions.RevokeAsync(request.RefreshToken, actor.TenantId.Value, actor.UserId.Value, DateTimeOffset.UtcNow, ct);
        return Results.NoContent();
    }

    private static async Task<(List<string> Roles, List<string> Permissions)> LoadAuthorizationAsync(
        AppDbContext db, Guid tenantId, Guid userId, CancellationToken ct)
    {
        var roles = await (from userRole in db.UserRoles
                           join role in db.Roles on userRole.RoleId equals role.Id
                           where userRole.TenantId == tenantId && userRole.UserId == userId && role.TenantId == tenantId
                           select role.Name).Distinct().ToListAsync(ct);
        var permissions = await (from userRole in db.UserRoles
                                 join rolePermission in db.RolePermissions on userRole.RoleId equals rolePermission.RoleId
                                 join permission in db.Permissions on rolePermission.PermissionId equals permission.Id
                                 where userRole.TenantId == tenantId && userRole.UserId == userId
                                 select permission.Code).Distinct().ToListAsync(ct);
        return (roles, permissions);
    }

    private static async Task<IResult> CreateTenant(CreateTenantRequest request, AppDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Code))
            return Results.BadRequest(new ApiError("validation", "Name and code are required.", null));
        var tenant = new Tenant(request.Name, request.Code);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenants/{tenant.Id}", new { tenant.Id, tenant.Name, tenant.Code });
    }

    private static async Task<IResult> CreateBranch(CreateBranchRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new ApiError("invalid_timezone", "Unknown time zone.", null)); }
        var branch = new Branch(actor.TenantId.Value, request.Name, request.Code, request.TimeZoneId);
        db.Branches.Add(branch);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/branches/{branch.Id}", new { branch.Id, branch.Name, branch.Code });
    }

    private static async Task<IResult> CreateEmployee(CreateEmployeeRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == actor.TenantId && x.IsActive, ct);
        if (branch is null) return Results.Conflict(new ApiError("branch_required", "Create an active branch first.", null));
        var employee = new Employee(actor.TenantId.Value, branch.Id, request.EmployeeCode,
            request.FirstName, request.LastName, request.Email, request.Phone);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/employees/{employee.Id}",
            new { employee.Id, employee.EmployeeCode, employee.FullName, employee.Email, employee.BranchId });
    }

    private static async Task<IResult> ListEmployees(AppDbContext db, ICurrentActor actor, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.Employees.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.EmployeeCode).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.EmployeeCode, x.FirstName, x.LastName, x.Email, status = x.Status.ToString(), x.BranchId })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> RecordAttendance(AttendanceEventRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        if (!Enum.TryParse<AttendanceEventType>(request.EventType, true, out var type) ||
            !Enum.TryParse<AttendanceSource>(request.Source, true, out var source))
            return Results.BadRequest(new ApiError("invalid_event", "Unknown attendance event or source.", null));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return Results.BadRequest(new ApiError("idempotency_required", "Idempotency key is required.", null));
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.Forbid();
        var existing = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null)
            return Results.Ok(new AttendanceResponse(existing.Id, existing.EventType.ToString(), existing.OccurredAt, existing.Status.ToString(), true));
        var record = new AttendanceRecord(actor.TenantId.Value, employee.BranchId, actor.EmployeeId.Value, type,
            request.OccurredAt, source, request.IdempotencyKey, request.Latitude, request.Longitude, request.AccuracyMeters, request.EvidenceReference);
        if (request.OccurredAt > DateTimeOffset.UtcNow.AddMinutes(5) || request.OccurredAt < DateTimeOffset.UtcNow.AddDays(-7))
            record.FlagForReview("Timestamp outside allowed synchronization window.");
        db.AttendanceRecords.Add(record);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var duplicate = await db.AttendanceRecords.AsNoTracking().FirstAsync(
                x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == request.IdempotencyKey, ct);
            return Results.Ok(new AttendanceResponse(duplicate.Id, duplicate.EventType.ToString(), duplicate.OccurredAt, duplicate.Status.ToString(), true));
        }
        return Results.Created($"/api/v1/attendance/events/{record.Id}",
            new AttendanceResponse(record.Id, record.EventType.ToString(), record.OccurredAt, record.Status.ToString(), false));
    }

    private static async Task<IResult> MyAttendance(AppDbContext db, ICurrentActor actor, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var start = from ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30));
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (end < start || end.DayNumber - start.DayNumber > 93)
            return Results.BadRequest(new ApiError("invalid_range", "Range must be 94 days or less.", null));
        var lower = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var upper = end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var records = await db.AttendanceRecords.AsNoTracking().Where(x =>
            x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.OccurredAt >= lower && x.OccurredAt < upper)
            .OrderBy(x => x.OccurredAt).ToListAsync(ct);
        return Results.Ok(records);
    }

    private static async Task<IResult> CreateQrChallenge(CreateQrChallengeRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == actor.TenantId && x.IsActive, ct))
            return Results.NotFound();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var challenge = new QrChallenge(actor.TenantId.Value, request.BranchId, hash,
            DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(request.LifetimeSeconds, 15, 120)));
        db.QrChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new QrChallengeResponse(token, challenge.ExpiresAt));
    }

    private static async Task<IResult> RedeemQr(RedeemQrRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.Forbid();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Token)));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var challenge = await db.QrChallenges.FirstOrDefaultAsync(
            x => x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.TokenHash == hash, ct);
        if (challenge is null || !challenge.TryRedeem(actor.EmployeeId.Value, DateTimeOffset.UtcNow))
            return Results.Conflict(new ApiError("qr_expired_or_used", "QR challenge invalid, expired or already redeemed.", null));
        var record = new AttendanceRecord(actor.TenantId.Value, employee.BranchId, employee.Id, AttendanceEventType.CheckIn,
            request.OccurredAt, AttendanceSource.Qr, request.IdempotencyKey, null, null, null, null);
        db.AttendanceRecords.Add(record);
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException) { await tx.RollbackAsync(ct); return Results.Conflict(new ApiError("attendance_conflict", "QR redemption conflict.", null)); }
        return Results.Created($"/api/v1/attendance/events/{record.Id}",
            new AttendanceResponse(record.Id, record.EventType.ToString(), record.OccurredAt, record.Status.ToString(), false));
    }
}
