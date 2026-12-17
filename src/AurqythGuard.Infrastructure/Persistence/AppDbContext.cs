using AurqythGuard.Domain.Attendance;using AurqythGuard.Domain.Audit;using AurqythGuard.Domain.Employees;using AurqythGuard.Domain.Identity;using AurqythGuard.Domain.Operations;using AurqythGuard.Domain.Organization;using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Domain.Notifications;using Microsoft.EntityFrameworkCore;
namespace AurqythGuard.Infrastructure.Persistence;
public sealed class AppDbContext(DbContextOptions<AppDbContext> options):DbContext(options){
public DbSet<Tenant> Tenants=>Set<Tenant>();public DbSet<Branch> Branches=>Set<Branch>();public DbSet<Employee> Employees=>Set<Employee>();public DbSet<User> Users=>Set<User>(); public DbSet<RefreshToken> RefreshTokens=>Set<RefreshToken>(); public DbSet<Role> Roles=>Set<Role>(); public DbSet<Permission> Permissions=>Set<Permission>(); public DbSet<UserRole> UserRoles=>Set<UserRole>(); public DbSet<RolePermission> RolePermissions=>Set<RolePermission>();public DbSet<AttendanceRecord> AttendanceRecords=>Set<AttendanceRecord>();public DbSet<QrChallenge> QrChallenges=>Set<QrChallenge>();public DbSet<WorkSchedule> WorkSchedules=>Set<WorkSchedule>();public DbSet<ScheduleException> ScheduleExceptions=>Set<ScheduleException>();public DbSet<WorkModePolicy> WorkModePolicies=>Set<WorkModePolicy>();public DbSet<Visit> Visits=>Set<Visit>();public DbSet<EmployeeRequest> EmployeeRequests=>Set<EmployeeRequest>();public DbSet<ExpenseClaim> ExpenseClaims=>Set<ExpenseClaim>();public DbSet<AuditEntry> AuditEntries=>Set<AuditEntry>(); public DbSet<Geofence> Geofences=>Set<Geofence>(); public DbSet<AttendanceCorrectionRequest> AttendanceCorrectionRequests=>Set<AttendanceCorrectionRequest>(); public DbSet<TaskAssignment> TaskAssignments=>Set<TaskAssignment>(); public DbSet<LeaveRequest> LeaveRequests=>Set<LeaveRequest>(); public DbSet<DeviceRegistration> DeviceRegistrations=>Set<DeviceRegistration>(); public DbSet<NotificationOutbox> NotificationOutbox=>Set<NotificationOutbox>();public DbSet<PasswordResetToken> PasswordResetTokens=>Set<PasswordResetToken>();public DbSet<EmployeeInvitation> EmployeeInvitations=>Set<EmployeeInvitation>();public DbSet<MfaRecoveryCode> MfaRecoveryCodes=>Set<MfaRecoveryCode>();public DbSet<PayrollRecord> PayrollRecords=>Set<PayrollRecord>();public DbSet<EmployeeDocument> EmployeeDocuments=>Set<EmployeeDocument>();
protected override void OnModelCreating(ModelBuilder m){base.OnModelCreating(m);
m.Entity<Tenant>(e=>{e.ToTable("tenants");e.HasKey(x=>x.Id);e.HasIndex(x=>x.Code).IsUnique();e.Property(x=>x.Name).HasMaxLength(160).IsRequired();e.Property(x=>x.Code).HasMaxLength(32).IsRequired();});
m.Entity<Branch>(e=>{e.ToTable("branches");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.Code}).IsUnique();e.Property(x=>x.Name).HasMaxLength(160);e.Property(x=>x.Code).HasMaxLength(32);e.Property(x=>x.TimeZoneId).HasMaxLength(80);});
m.Entity<Employee>(e=>{e.ToTable("employees");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeCode}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.Email});e.Property(x=>x.EmployeeCode).HasMaxLength(32);e.Property(x=>x.Email).HasMaxLength(254);e.Property(x=>x.FirstName).HasMaxLength(100);e.Property(x=>x.LastName).HasMaxLength(100);e.Property(x=>x.Phone).HasMaxLength(32);e.Property(x=>x.Status).HasConversion<string>();});
m.Entity<User>(e=>{e.ToTable("users");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.NormalizedEmail}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.EmployeeId}).IsUnique();e.Property(x=>x.Email).HasMaxLength(254);e.Property(x=>x.NormalizedEmail).HasMaxLength(254);e.Property(x=>x.PasswordHash).HasMaxLength(512);e.Property(x=>x.MfaSecretProtected).HasMaxLength(2048);e.Property(x=>x.DisplayName).HasMaxLength(160);e.Property(x=>x.EntraObjectId).HasMaxLength(128);e.Property(x=>x.EntraTenantId).HasMaxLength(128);e.HasIndex(x=>new{x.EntraTenantId,x.EntraObjectId}).IsUnique().HasFilter("entra_object_id IS NOT NULL");});
m.Entity<RefreshToken>(e=>{e.ToTable("refresh_tokens");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.UserId,x.ExpiresAt});e.Property(x=>x.TokenHash).HasMaxLength(64);e.Property(x=>x.ReplacedByTokenHash).HasMaxLength(64);e.Property(x=>x.DeviceId).HasMaxLength(128);e.Property(x=>x.UserAgent).HasMaxLength(512);e.Property(x=>x.IpAddress).HasMaxLength(64);});
m.Entity<Role>(e=>{e.ToTable("roles");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.NormalizedName}).IsUnique();e.Property(x=>x.Name).HasMaxLength(100);e.Property(x=>x.NormalizedName).HasMaxLength(100);e.Property(x=>x.Description).HasMaxLength(500);});
m.Entity<Permission>(e=>{e.ToTable("permissions");e.HasKey(x=>x.Id);e.HasIndex(x=>x.Code).IsUnique();e.Property(x=>x.Code).HasMaxLength(128);e.Property(x=>x.Description).HasMaxLength(500);});
m.Entity<UserRole>(e=>{e.ToTable("user_roles");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.UserId,x.RoleId}).IsUnique();});
m.Entity<RolePermission>(e=>{e.ToTable("role_permissions");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.RoleId,x.PermissionId}).IsUnique();});
m.Entity<AttendanceRecord>(e=>{e.ToTable("attendance_records");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.IdempotencyKey}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.OccurredAt});e.Property(x=>x.EventType).HasConversion<string>();e.Property(x=>x.Source).HasConversion<string>();e.Property(x=>x.Status).HasConversion<string>();e.Property(x=>x.IdempotencyKey).HasMaxLength(128);e.Property(x=>x.EvidenceReference).HasMaxLength(512);e.Property(x=>x.ReviewReason).HasMaxLength(500);});
m.Entity<QrChallenge>(e=>{e.ToTable("qr_challenges");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.BranchId,x.ExpiresAt});e.Property(x=>x.TokenHash).HasMaxLength(128);});
m.Entity<WorkSchedule>(e=>{e.ToTable("work_schedules");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.DayOfWeek});e.Property(x=>x.TimeZoneId).HasMaxLength(80);});
m.Entity<ScheduleException>(e=>{e.ToTable("schedule_exceptions");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.Date});e.Property(x=>x.Type).HasConversion<string>();e.Property(x=>x.Reason).HasMaxLength(1000);});
m.Entity<WorkModePolicy>(e=>{e.ToTable("work_mode_policies");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EffectiveFrom,x.EffectiveTo});e.HasIndex(x=>new{x.TenantId,x.EmployeeId});e.Property(x=>x.Mode).HasConversion<string>();e.Property(x=>x.Reason).HasMaxLength(1000);});
m.Entity<Visit>(e=>{e.ToTable("visits");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.PlannedAt});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Title).HasMaxLength(180);});
m.Entity<EmployeeRequest>(e=>{e.ToTable("employee_requests");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Category).HasMaxLength(80);e.Property(x=>x.Description).HasMaxLength(2000);e.Property(x=>x.ResolutionNote).HasMaxLength(1000);});
m.Entity<ExpenseClaim>(e=>{e.ToTable("expense_claims");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Amount).HasPrecision(18,2);e.Property(x=>x.Currency).HasMaxLength(3);e.Property(x=>x.Description).HasMaxLength(1000);});
m.Entity<AuditEntry>(e=>{e.ToTable("audit_entries");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.CreatedAt});e.Property(x=>x.Action).HasMaxLength(100);e.Property(x=>x.ResourceType).HasMaxLength(100);e.Property(x=>x.ResourceId).HasMaxLength(128);e.Property(x=>x.CorrelationId).HasMaxLength(128);});
m.Entity<Geofence>(e=>{e.ToTable("geofences");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.BranchId}).IsUnique();});
m.Entity<AttendanceCorrectionRequest>(e=>{e.ToTable("attendance_correction_requests");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Reason).HasMaxLength(1000);e.Property(x=>x.ReviewNote).HasMaxLength(1000);});
m.Entity<TaskAssignment>(e=>{e.ToTable("task_assignments");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.Status,x.DueAt});e.Property(x=>x.Status).HasConversion<string>();e.Property(x=>x.Title).HasMaxLength(180);e.Property(x=>x.Description).HasMaxLength(2000);});
m.Entity<LeaveRequest>(e=>{e.ToTable("leave_requests");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.LeaveType).HasMaxLength(80);e.Property(x=>x.Reason).HasMaxLength(2000);e.Property(x=>x.ReviewNote).HasMaxLength(1000);});
m.Entity<DeviceRegistration>(e=>{e.ToTable("device_registrations");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.DeviceId}).IsUnique();e.Property(x=>x.DeviceId).HasMaxLength(128);e.Property(x=>x.PublicKeyHash).HasMaxLength(128);e.Property(x=>x.Platform).HasConversion<string>();});
m.Entity<NotificationOutbox>(e=>{e.ToTable("notification_outbox");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.State,x.NextAttemptAt});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Channel).HasMaxLength(40);e.Property(x=>x.Template).HasMaxLength(120);e.Property(x=>x.Payload).HasColumnType("jsonb");e.Property(x=>x.LastError).HasMaxLength(2000);});
m.Entity<PasswordResetToken>(e=>{e.ToTable("password_reset_tokens");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.UserId,x.ExpiresAt});e.Property(x=>x.TokenHash).HasMaxLength(64);});
m.Entity<EmployeeInvitation>(e=>{e.ToTable("employee_invitations");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.ExpiresAt});e.Property(x=>x.Email).HasMaxLength(254);e.Property(x=>x.TokenHash).HasMaxLength(64);});
m.Entity<MfaRecoveryCode>(e=>{e.ToTable("mfa_recovery_codes");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.UserId,x.CodeHash}).IsUnique();e.Property(x=>x.CodeHash).HasMaxLength(64);});
m.Entity<PayrollRecord>(e=>{e.ToTable("payroll_records");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.Year,x.Month}).IsUnique();e.Property(x=>x.GrossAmount).HasPrecision(18,2);e.Property(x=>x.DeductionAmount).HasPrecision(18,2);e.Property(x=>x.NetAmount).HasPrecision(18,2);e.Property(x=>x.Currency).HasMaxLength(3);e.Property(x=>x.Reference).HasMaxLength(120);e.Property(x=>x.State).HasMaxLength(24);});
m.Entity<EmployeeDocument>(e=>{e.ToTable("employee_documents");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.DeletedAt});e.Property(x=>x.Name).HasMaxLength(240);e.Property(x=>x.ContentType).HasMaxLength(120);e.Property(x=>x.StorageKey).HasMaxLength(512);});
foreach (var entityType in m.Model.GetEntityTypes())
{
    foreach (var property in entityType.GetProperties())
    {
        property.SetColumnName(ToSnakeCase(property.Name));
    }
    var version = entityType.FindProperty(nameof(AurqythGuard.Domain.Common.Entity.Version));
    if (version is not null) version.IsConcurrencyToken = true;
}

static string ToSnakeCase(string value)
{
    var builder = new System.Text.StringBuilder(value.Length + 8);
    for (var i = 0; i < value.Length; i++)
    {
        var ch = value[i];
        if (char.IsUpper(ch) && i > 0 && (char.IsLower(value[i - 1]) || (i + 1 < value.Length && char.IsLower(value[i + 1]))))
            builder.Append('_');
        builder.Append(char.ToLowerInvariant(ch));
    }
    return builder.ToString();
}
}
public override Task<int> SaveChangesAsync(CancellationToken ct=default){foreach(var entry in ChangeTracker.Entries().Where(x=>x.State==EntityState.Modified))if(entry.Entity is AurqythGuard.Domain.Common.Entity entity)entity.Touch();return base.SaveChangesAsync(ct);}}
