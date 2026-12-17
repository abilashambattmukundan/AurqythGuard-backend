using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Operations;
public enum LeaveState{Submitted,Approved,Rejected,Cancelled}
public sealed class LeaveRequest:Entity
{
 private LeaveRequest(){}
 public LeaveRequest(Guid tenantId,Guid employeeId,DateOnly startDate,DateOnly endDate,string leaveType,string reason)
 {if(tenantId==Guid.Empty||employeeId==Guid.Empty)throw new ArgumentException("Scope required.");if(endDate<startDate||endDate.DayNumber-startDate.DayNumber>365)throw new ArgumentException("Invalid date range.");TenantId=tenantId;EmployeeId=employeeId;StartDate=startDate;EndDate=endDate;LeaveType=leaveType.Trim();Reason=reason.Trim();State=LeaveState.Submitted;}
 public Guid TenantId{get;private set;}public Guid EmployeeId{get;private set;}public DateOnly StartDate{get;private set;}public DateOnly EndDate{get;private set;}public string LeaveType{get;private set;}="";public string Reason{get;private set;}="";public LeaveState State{get;private set;}public Guid? ReviewedBy{get;private set;}public DateTimeOffset? ReviewedAt{get;private set;}public string? ReviewNote{get;private set;}
 public void Review(Guid reviewer,bool approve,string? note){if(State!=LeaveState.Submitted)throw new InvalidOperationException("Only submitted leave can be reviewed.");if(reviewer==Guid.Empty)throw new ArgumentException("Reviewer required.");ReviewedBy=reviewer;ReviewedAt=DateTimeOffset.UtcNow;ReviewNote=note;State=approve?LeaveState.Approved:LeaveState.Rejected;Touch();}
 public void Cancel(){if(State!=LeaveState.Submitted)throw new InvalidOperationException("Only submitted leave can be cancelled.");State=LeaveState.Cancelled;Touch();}
}
