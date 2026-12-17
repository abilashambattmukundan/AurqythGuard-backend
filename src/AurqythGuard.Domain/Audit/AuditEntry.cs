using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Audit;

public sealed class AuditEntry : Entity
{
    private AuditEntry() { }
    public AuditEntry(Guid tenantId, Guid? actorUserId, string action, string resourceType, string resourceId, string? correlationId)
    { TenantId = tenantId; ActorUserId = actorUserId; Action = action; ResourceType = resourceType; ResourceId = resourceId; CorrelationId = correlationId; }
    public Guid TenantId { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string Action { get; private set; } = "";
    public string ResourceType { get; private set; } = "";
    public string ResourceId { get; private set; } = "";
    public string? CorrelationId { get; private set; }
}
