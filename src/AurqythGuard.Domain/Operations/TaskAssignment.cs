using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Operations;
public enum WorkItemStatus{Assigned,Accepted,InProgress,Completed,Cancelled}
public sealed class TaskAssignment:Entity
{
 private TaskAssignment(){}
 public TaskAssignment(Guid tenantId,Guid branchId,Guid employeeId,string title,string description,DateTimeOffset? dueAt)
 {if(tenantId==Guid.Empty||branchId==Guid.Empty||employeeId==Guid.Empty)throw new ArgumentException("Scope required.");if(string.IsNullOrWhiteSpace(title))throw new ArgumentException("Title required.");TenantId=tenantId;BranchId=branchId;EmployeeId=employeeId;Title=title.Trim();Description=description.Trim();DueAt=dueAt;Status=WorkItemStatus.Assigned;}
 public Guid TenantId{get;private set;}public Guid BranchId{get;private set;}public Guid EmployeeId{get;private set;}public string Title{get;private set;}="";public string Description{get;private set;}="";public DateTimeOffset? DueAt{get;private set;}public WorkItemStatus Status{get;private set;}public DateTimeOffset? CompletedAt{get;private set;}
 public void Transition(WorkItemStatus next){var allowed=(Status,next) switch{(WorkItemStatus.Assigned,WorkItemStatus.Accepted)=>true,(WorkItemStatus.Accepted,WorkItemStatus.InProgress)=>true,(WorkItemStatus.InProgress,WorkItemStatus.Completed)=>true,(_,WorkItemStatus.Cancelled) when Status is not WorkItemStatus.Completed=>true,_=>false};if(!allowed)throw new InvalidOperationException("Invalid task state transition.");Status=next;if(next==WorkItemStatus.Completed)CompletedAt=DateTimeOffset.UtcNow;Touch();}
}
