namespace AurqythGuard.Application.Abstractions;
public interface ICurrentActor { Guid? UserId{get;} Guid? TenantId{get;} Guid? EmployeeId{get;} Guid? CustomerId{get;} bool IsAuthenticated{get;} }
