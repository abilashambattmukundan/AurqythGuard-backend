using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Security;

public sealed record SessionIssue(RefreshToken Token, string RawToken);

public sealed class SessionService(AppDbContext db, ITenantContext tenantContext)
{
    public async Task<SessionIssue> CreateAsync(Guid tenantId, Guid userId, DateTimeOffset expiresAt,
        string? deviceId, string? userAgent, string? ipAddress, CancellationToken ct)
    {
        var raw = CreateOpaqueToken();
        var entity = new RefreshToken(tenantId, userId, Hash(raw), expiresAt, deviceId, userAgent, ipAddress);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return new SessionIssue(entity, raw);
    }

    public async Task<(bool Success, Guid TenantId, Guid UserId, string? ReplacedBy)> RotateAsync(
        string rawToken, DateTimeOffset now, DateTimeOffset newExpiry, string? deviceId,
        string? userAgent, string? ipAddress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return (false, Guid.Empty, Guid.Empty, null);
        var hash = Hash(rawToken);
        var tenantId = await db.Database.SqlQuery<Guid?>(
            $"SELECT public.app_resolve_refresh_tenant({hash}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if (tenantId is null) return (false, Guid.Empty, Guid.Empty, null);
        await tenantContext.ApplyAsync(db, tenantId.Value, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (stored is null) return (false, Guid.Empty, Guid.Empty, null);
        if (!stored.IsActive(now))
        {
            var active = await db.RefreshTokens.Where(x => x.TenantId == stored.TenantId &&
                x.UserId == stored.UserId && x.RevokedAt == null).ToListAsync(ct);
            foreach (var item in active) item.Revoke(null, now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (false, stored.TenantId, stored.UserId, null);
        }
        var nextRaw = CreateOpaqueToken();
        var nextHash = Hash(nextRaw);
        if (!stored.Revoke(nextHash, now)) return (false, Guid.Empty, Guid.Empty, null);
        db.RefreshTokens.Add(new RefreshToken(stored.TenantId, stored.UserId, nextHash, newExpiry,
            deviceId, userAgent, ipAddress));
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(ct);
            return (false, Guid.Empty, Guid.Empty, null);
        }
        return (true, stored.TenantId, stored.UserId, nextRaw);
    }

    public async Task RevokeAsync(string rawToken, Guid tenantId, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || tenantId == Guid.Empty || userId == Guid.Empty) return;
        var hash = Hash(rawToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(x =>
            x.TokenHash == hash && x.TenantId == tenantId && x.UserId == userId, ct);
        if (stored is not null && stored.Revoke(null, now)) await db.SaveChangesAsync(ct);
    }

    public static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    private static string CreateOpaqueToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
