using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Identity;
public sealed class Role : Entity
{
    private Role() { }
    public Role(Guid tenantId,string name,string normalizedName,string description) { if(tenantId==Guid.Empty)throw new ArgumentException("Tenant required.");TenantId=tenantId;Name=name.Trim();NormalizedName=normalizedName.Trim().ToUpperInvariant();Description=description.Trim(); }
    public Guid TenantId{get;private set;} public string Name{get;private set;}=""; public string NormalizedName{get;private set;}=""; public string Description{get;private set;}="";
}
public sealed class Permission : Entity
{
    private Permission() { }
    public Permission(string code,string description) { Code=code.Trim().ToLowerInvariant();Description=description.Trim(); }
    public string Code{get;private set;}=""; public string Description{get;private set;}="";
}
public sealed class UserRole : Entity
{
    private UserRole() { }
    public UserRole(Guid tenantId,Guid userId,Guid roleId) { TenantId=tenantId;UserId=userId;RoleId=roleId; }
    public Guid TenantId{get;private set;} public Guid UserId{get;private set;} public Guid RoleId{get;private set;}
}
public sealed class RolePermission : Entity
{
    private RolePermission() { }
    public RolePermission(Guid roleId,Guid permissionId) { RoleId=roleId;PermissionId=permissionId; }
    public Guid RoleId{get;private set;} public Guid PermissionId{get;private set;}
}
