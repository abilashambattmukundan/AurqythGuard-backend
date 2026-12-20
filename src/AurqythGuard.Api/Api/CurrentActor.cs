using System.Security.Claims;
using AurqythGuard.Application.Abstractions;
namespace AurqythGuard.Api.Api;
public sealed class CurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;
    private Guid? Parse(string claim) => Guid.TryParse(User?.FindFirstValue(claim), out var id) ? id : null;
    public Guid? UserId => Parse(ClaimTypes.NameIdentifier) ?? Parse("sub");
    public Guid? TenantId => Parse("tenant_id");
    public Guid? EmployeeId => Parse("employee_id");
    public Guid? CustomerId => Parse("customer_id");
    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true;
}
