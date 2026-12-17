using AurqythGuard.Domain.Audit;
namespace AurqythGuard.Infrastructure.Persistence;
public sealed class AuditWriter(AppDbContext db)
{
    public async Task WriteAsync(Guid tenantId, Guid? actorUserId, string action, string resourceType,
        string resourceId, string? correlationId, CancellationToken ct)
    {
        db.AuditEntries.Add(new AuditEntry(tenantId, actorUserId, action, resourceType, resourceId, correlationId));
        await db.SaveChangesAsync(ct);
    }
}
