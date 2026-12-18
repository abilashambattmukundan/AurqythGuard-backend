using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Employees;
public enum EmploymentStatus { Invited, Active, Suspended, Terminated }
public sealed class Employee : Entity {
 private Employee() {}
 public Employee(Guid tenantId, Guid branchId, string employeeCode, string firstName, string lastName, string email, string phone) { if (tenantId==Guid.Empty || branchId==Guid.Empty) throw new ArgumentException("Tenant and branch required."); TenantId=tenantId; BranchId=branchId; EmployeeCode=employeeCode.Trim().ToUpperInvariant(); FirstName=firstName.Trim(); LastName=lastName.Trim(); Email=email.Trim(); Phone=phone.Trim(); Status=EmploymentStatus.Invited; }
 public Guid TenantId {get;private set;} public Guid BranchId {get;private set;} public string EmployeeCode {get;private set;}=""; public string FirstName {get;private set;}=""; public string LastName {get;private set;}=""; public string Email {get;private set;}=""; public string Phone {get;private set;}=""; public EmploymentStatus Status {get;private set;} public DateOnly? JoiningDate {get;private set;} public string FullName=>$"{FirstName} {LastName}".Trim();
 public void Activate(DateOnly date){JoiningDate=date;Status=EmploymentStatus.Active;Touch();} public void Reinstate(){if(Status!=EmploymentStatus.Suspended)throw new InvalidOperationException("Only suspended employees can be reinstated.");Status=EmploymentStatus.Active;Touch();} public void Suspend(){Status=EmploymentStatus.Suspended;Touch();} public void Terminate(){Status=EmploymentStatus.Terminated;Touch();}
}
