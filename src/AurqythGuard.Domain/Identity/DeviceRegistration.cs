using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Identity;
public enum DevicePlatform{Android,Ios,Web}
public sealed class DeviceRegistration:Entity
{
 private DeviceRegistration(){}
 public DeviceRegistration(Guid tenantId,Guid employeeId,string deviceId,DevicePlatform platform,string publicKeyHash)
 {if(tenantId==Guid.Empty||employeeId==Guid.Empty)throw new ArgumentException("Scope required.");if(string.IsNullOrWhiteSpace(deviceId)||string.IsNullOrWhiteSpace(publicKeyHash))throw new ArgumentException("Device ID and key hash required.");TenantId=tenantId;EmployeeId=employeeId;DeviceId=deviceId.Trim();Platform=platform;PublicKeyHash=publicKeyHash;LastSeenAt=DateTimeOffset.UtcNow;}
 public Guid TenantId{get;private set;}public Guid EmployeeId{get;private set;}public string DeviceId{get;private set;}="";public DevicePlatform Platform{get;private set;}public string PublicKeyHash{get;private set;}="";public DateTimeOffset LastSeenAt{get;private set;}public DateTimeOffset? RevokedAt{get;private set;}public bool IsActive=>RevokedAt is null;
 public void RecordActivity(){if(!IsActive)throw new InvalidOperationException("Device has been revoked.");LastSeenAt=DateTimeOffset.UtcNow;base.Touch();}
 public void Revoke(){if(RevokedAt.HasValue)return;RevokedAt=DateTimeOffset.UtcNow;base.Touch();}
}
