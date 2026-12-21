using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Notifications;
public enum OutboxState{Pending,Processing,Delivered,Failed,Suppressed}
public sealed class NotificationOutbox:Entity
{
 private NotificationOutbox(){}
 public NotificationOutbox(Guid tenantId,Guid? userId,string channel,string template,string payload)
 {if(tenantId==Guid.Empty)throw new ArgumentException("Tenant required.");TenantId=tenantId;UserId=userId;Channel=channel.Trim();Template=template.Trim();Payload=payload;State=OutboxState.Pending;NextAttemptAt=DateTimeOffset.UtcNow;}
 public Guid TenantId{get;private set;}public Guid? UserId{get;private set;}public string Channel{get;private set;}="";public string Template{get;private set;}="";public string Payload{get;private set;}="";public OutboxState State{get;private set;}public int AttemptCount{get;private set;}public DateTimeOffset NextAttemptAt{get;private set;}public DateTimeOffset? DeliveredAt{get;private set;}public string? LastError{get;private set;}
 public void MarkProcessing(){if(State is not OutboxState.Pending and not OutboxState.Failed and not OutboxState.Processing)throw new InvalidOperationException("Outbox item is not claimable.");State=OutboxState.Processing;AttemptCount++;Touch();}
 public void MarkDelivered(){if(State!=OutboxState.Processing)throw new InvalidOperationException("Outbox item is not processing.");State=OutboxState.Delivered;DeliveredAt=DateTimeOffset.UtcNow;LastError=null;Touch();}
 public void MarkSuppressed(string reason){if(State!=OutboxState.Processing)throw new InvalidOperationException("Outbox item is not processing.");State=OutboxState.Suppressed;LastError=string.IsNullOrWhiteSpace(reason)?"Suppressed by user preference.":reason;Touch();}
 public void MarkFailed(string error){if(State!=OutboxState.Processing)throw new InvalidOperationException("Outbox item is not processing.");State=OutboxState.Failed;LastError=error;NextAttemptAt=DateTimeOffset.UtcNow.AddMinutes(Math.Min(60,Math.Pow(2,Math.Min(AttemptCount,6))));Touch();}
}
