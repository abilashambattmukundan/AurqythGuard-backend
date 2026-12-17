using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Notifications;

public sealed class EmployeePushRegistration : Entity
{
    private EmployeePushRegistration() { }
    public EmployeePushRegistration(Guid tenantId,Guid employeeId,string deviceId,string platform,string protectedToken)
    {
        if(tenantId==Guid.Empty||employeeId==Guid.Empty)throw new ArgumentException("Employee scope is required.");
        if(string.IsNullOrWhiteSpace(deviceId)||deviceId.Length>128)throw new ArgumentException("A valid device identifier is required.");
        if(platform is not ("android" or "ios"))throw new ArgumentException("Platform must be android or ios.");
        if(string.IsNullOrWhiteSpace(protectedToken)||protectedToken.Length>8192)throw new ArgumentException("A valid protected token is required.");
        TenantId=tenantId;EmployeeId=employeeId;DeviceId=deviceId.Trim();Platform=platform;ProtectedToken=protectedToken;LastRegisteredAt=DateTimeOffset.UtcNow;
    }
    public Guid TenantId{get;private set;}
    public Guid EmployeeId{get;private set;}
    public string DeviceId{get;private set;}="";
    public string Platform{get;private set;}="";
    public string ProtectedToken{get;private set;}="";
    public DateTimeOffset LastRegisteredAt{get;private set;}
    public DateTimeOffset? RevokedAt{get;private set;}
    public void Register(string protectedToken)
    {
        if(string.IsNullOrWhiteSpace(protectedToken)||protectedToken.Length>8192)throw new ArgumentException("A valid protected token is required.");
        ProtectedToken=protectedToken;LastRegisteredAt=DateTimeOffset.UtcNow;RevokedAt=null;Touch();
    }
    public void Revoke()
    {
        if(RevokedAt is null){RevokedAt=DateTimeOffset.UtcNow;ProtectedToken="";Touch();}
    }
}
