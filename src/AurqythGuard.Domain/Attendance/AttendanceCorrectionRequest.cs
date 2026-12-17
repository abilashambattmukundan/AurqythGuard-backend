using AurqythGuard.Domain.Common;
namespace AurqythGuard.Domain.Attendance;
public enum CorrectionState{Submitted,Approved,Rejected,Cancelled}
public sealed class AttendanceCorrectionRequest:Entity
{
 private AttendanceCorrectionRequest(){}
 public AttendanceCorrectionRequest(Guid tenantId,Guid employeeId,Guid attendanceRecordId,DateTimeOffset proposedTime,string reason)
 {if(tenantId==Guid.Empty||employeeId==Guid.Empty||attendanceRecordId==Guid.Empty)throw new ArgumentException("Scope required.");if(string.IsNullOrWhiteSpace(reason))throw new ArgumentException("Reason required.");TenantId=tenantId;EmployeeId=employeeId;AttendanceRecordId=attendanceRecordId;ProposedTime=proposedTime;Reason=reason.Trim();State=CorrectionState.Submitted;}
 public Guid TenantId{get;private set;}public Guid EmployeeId{get;private set;}public Guid AttendanceRecordId{get;private set;}public DateTimeOffset ProposedTime{get;private set;}public string Reason{get;private set;}="";public CorrectionState State{get;private set;}public Guid? ReviewedBy{get;private set;}public DateTimeOffset? ReviewedAt{get;private set;}public string? ReviewNote{get;private set;}
 public void Review(Guid reviewerId,bool approve,string? note){if(State!=CorrectionState.Submitted)throw new InvalidOperationException("Only submitted corrections can be reviewed.");if(reviewerId==Guid.Empty)throw new ArgumentException("Reviewer required.");ReviewedBy=reviewerId;ReviewedAt=DateTimeOffset.UtcNow;ReviewNote=note;State=approve?CorrectionState.Approved:CorrectionState.Rejected;Touch();}
}
