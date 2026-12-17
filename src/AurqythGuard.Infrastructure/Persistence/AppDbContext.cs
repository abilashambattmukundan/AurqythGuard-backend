using AurqythGuard.Domain.Attendance;using AurqythGuard.Domain.Audit;using AurqythGuard.Domain.Employees;using AurqythGuard.Domain.Identity;using AurqythGuard.Domain.Operations;using AurqythGuard.Domain.Organization;using AurqythGuard.Domain.Scheduling;using Microsoft.EntityFrameworkCore;
namespace AurqythGuard.Infrastructure.Persistence;
public sealed class AppDbContext(DbContextOptions<AppDbContext> options):DbContext(options){
public DbSet<Tenant> Tenants=>Set<Tenant>();public DbSet<Branch> Branches=>Set<Branch>();public DbSet<Employee> Employees=>Set<Employee>();public DbSet<User> Users=>Set<User>(); public DbSet<RefreshToken> RefreshTokens=>Set<RefreshToken>(); public DbSet<Role> Roles=>Set<Role>(); public DbSet<Permission> Permissions=>Set<Permission>(); public DbSet<UserRole> UserRoles=>Set<UserRole>(); public DbSet<RolePermission> RolePermissions=>Set<RolePermission>();public DbSet<AttendanceRecord> AttendanceRecords=>Set<AttendanceRecord>();public DbSet<QrChallenge> QrChallenges=>Set<QrChallenge>();public DbSet<WorkSchedule> WorkSchedules=>Set<WorkSchedule>();public DbSet<Visit> Visits=>Set<Visit>();public DbSet<EmployeeRequest> EmployeeRequests=>Set<EmployeeRequest>();public DbSet<ExpenseClaim> ExpenseClaims=>Set<ExpenseClaim>();public DbSet<AuditEntry> AuditEntries=>Set<AuditEntry>();
protected override void OnModelCreating(ModelBuilder m){base.OnModelCreating(m);
m.Entity<Tenant>(e=>{e.ToTable("tenants");e.HasKey(x=>x.Id);e.HasIndex(x=>x.Code).IsUnique();e.Property(x=>x.Name).HasMaxLength(160).IsRequired();e.Property(x=>x.Code).HasMaxLength(32).IsRequired();});
m.Entity<Branch>(e=>{e.ToTable("branches");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.Code}).IsUnique();e.Property(x=>x.Name).HasMaxLength(160);e.Property(x=>x.Code).HasMaxLength(32);e.Property(x=>x.TimeZoneId).HasMaxLength(80);});
m.Entity<Employee>(e=>{e.ToTable("employees");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeCode}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.Email});e.Property(x=>x.EmployeeCode).HasMaxLength(32);e.Property(x=>x.Email).HasMaxLength(254);e.Property(x=>x.FirstName).HasMaxLength(100);e.Property(x=>x.LastName).HasMaxLength(100);e.Property(x=>x.Phone).HasMaxLength(32);e.Property(x=>x.Status).HasConversion<string>();});
m.Entity<User>(e=>{e.ToTable("users");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.NormalizedEmail}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.EmployeeId}).IsUnique();e.Property(x=>x.Email).HasMaxLength(254);e.Property(x=>x.NormalizedEmail).HasMaxLength(254);e.Property(x=>x.PasswordHash).HasMaxLength(512);e.Property(x=>x.DisplayName).HasMaxLength(160);});
m.Entity<RefreshToken>(e=>{e.ToTable("refresh_tokens");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.UserId,x.ExpiresAt});e.Property(x=>x.TokenHash).HasMaxLength(64);e.Property(x=>x.ReplacedByTokenHash).HasMaxLength(64);e.Property(x=>x.DeviceId).HasMaxLength(128);e.Property(x=>x.UserAgent).HasMaxLength(512);e.Property(x=>x.IpAddress).HasMaxLength(64);});
m.Entity<Role>(e=>{e.ToTable("roles");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.NormalizedName}).IsUnique();e.Property(x=>x.Name).HasMaxLength(100);e.Property(x=>x.NormalizedName).HasMaxLength(100);e.Property(x=>x.Description).HasMaxLength(500);});
m.Entity<Permission>(e=>{e.ToTable("permissions");e.HasKey(x=>x.Id);e.HasIndex(x=>x.Code).IsUnique();e.Property(x=>x.Code).HasMaxLength(128);e.Property(x=>x.Description).HasMaxLength(500);});
m.Entity<UserRole>(e=>{e.ToTable("user_roles");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.UserId,x.RoleId}).IsUnique();});
m.Entity<RolePermission>(e=>{e.ToTable("role_permissions");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.RoleId,x.PermissionId}).IsUnique();});
m.Entity<AttendanceRecord>(e=>{e.ToTable("attendance_records");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.IdempotencyKey}).IsUnique();e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.OccurredAt});e.Property(x=>x.EventType).HasConversion<string>();e.Property(x=>x.Source).HasConversion<string>();e.Property(x=>x.Status).HasConversion<string>();e.Property(x=>x.IdempotencyKey).HasMaxLength(128);e.Property(x=>x.EvidenceReference).HasMaxLength(512);e.Property(x=>x.ReviewReason).HasMaxLength(500);});
m.Entity<QrChallenge>(e=>{e.ToTable("qr_challenges");e.HasKey(x=>x.Id);e.HasIndex(x=>x.TokenHash).IsUnique();e.HasIndex(x=>new{x.TenantId,x.BranchId,x.ExpiresAt});e.Property(x=>x.TokenHash).HasMaxLength(128);});
m.Entity<WorkSchedule>(e=>{e.ToTable("work_schedules");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.DayOfWeek});e.Property(x=>x.TimeZoneId).HasMaxLength(80);});
m.Entity<Visit>(e=>{e.ToTable("visits");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.PlannedAt});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Title).HasMaxLength(180);});
m.Entity<EmployeeRequest>(e=>{e.ToTable("employee_requests");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Category).HasMaxLength(80);e.Property(x=>x.Description).HasMaxLength(2000);e.Property(x=>x.ResolutionNote).HasMaxLength(1000);});
m.Entity<ExpenseClaim>(e=>{e.ToTable("expense_claims");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.EmployeeId,x.State});e.Property(x=>x.State).HasConversion<string>();e.Property(x=>x.Amount).HasPrecision(18,2);e.Property(x=>x.Currency).HasMaxLength(3);e.Property(x=>x.Description).HasMaxLength(1000);});
m.Entity<AuditEntry>(e=>{e.ToTable("audit_entries");e.HasKey(x=>x.Id);e.HasIndex(x=>new{x.TenantId,x.CreatedAt});e.Property(x=>x.Action).HasMaxLength(100);e.Property(x=>x.ResourceType).HasMaxLength(100);e.Property(x=>x.ResourceId).HasMaxLength(128);e.Property(x=>x.CorrelationId).HasMaxLength(128);});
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
