using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Scheduling;
namespace AurqythGuard.UnitTests;
public sealed class DomainTests
{
 [Fact] public void EntraIdentityCannotBeReassigned() { var user=new User(Guid.NewGuid(),Guid.NewGuid(),"admin@example.com","hash","Admin"); user.LinkEntraIdentity("oid-1","tid-1"); Assert.Throws<InvalidOperationException>(()=>user.LinkEntraIdentity("oid-2","tid-1")); }
 [Fact] public void AdministratorRolesRequireEntra() => Assert.True(AuthenticationPolicy.RequiresEntra(new[] { "Owner", "HR Admin", "FieldGuard Super Admin" }));
 [Fact] public void OperationalRolesUseApplicationAuthentication() => Assert.False(AuthenticationPolicy.RequiresEntra(new[] { "Field Manager", "Regional Manager", "Finance Manager", "Auditor", "Field Employee", "Customer" }));
 [Fact] public void AttendanceRejectsInvalidLatitude() => Assert.Throws<ArgumentOutOfRangeException>(() => new AttendanceRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),AttendanceEventType.CheckIn,DateTimeOffset.UtcNow,AttendanceSource.Gps,Guid.NewGuid().ToString(),91,10,2,null));
 [Fact] public void AttendanceRequiresIdempotency() => Assert.Throws<ArgumentException>(() => new AttendanceRecord(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),AttendanceEventType.CheckIn,DateTimeOffset.UtcNow,AttendanceSource.Pin,"",null,null,null,null));
 [Fact] public void ScheduleRejectsBadRange() => Assert.Throws<ArgumentException>(() => new WorkSchedule(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),DayOfWeek.Monday,new TimeOnly(10,0),new TimeOnly(9,0),"Asia/Kolkata"));
 [Fact] public void ScheduleAllowsOvernight() => Assert.True(new WorkSchedule(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),DayOfWeek.Friday,new TimeOnly(22,0),new TimeOnly(6,0),"Asia/Kolkata",true).CrossesMidnight);
 [Fact] public void QrRedeemsOnlyOnce(){var q=new QrChallenge(Guid.NewGuid(),Guid.NewGuid(),"hash",DateTimeOffset.UtcNow.AddMinutes(1));Assert.True(q.TryRedeem(Guid.NewGuid(),DateTimeOffset.UtcNow));Assert.False(q.TryRedeem(Guid.NewGuid(),DateTimeOffset.UtcNow));}
 [Fact] public void VisitRequiresStart(){var v=new Visit(Guid.NewGuid(),Guid.NewGuid(),"visit",DateTimeOffset.UtcNow);Assert.Throws<InvalidOperationException>(()=>v.Complete());v.Start();v.Complete();Assert.Equal(VisitState.Completed,v.State);}
}
