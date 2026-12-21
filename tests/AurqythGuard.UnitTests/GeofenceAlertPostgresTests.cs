using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.UnitTests;

public sealed class GeofenceAlertPostgresTests
{
    [Fact]
    public async Task AlertCooldownDeduplication_IsEnforcedByPostgresUniqueConstraint()
    {
        var appConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnection)) return;
        var setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        Assert.False(string.IsNullOrWhiteSpace(setupConnection),
            "ConnectionStrings__TestSetup is required when PostgreSQL integration tests are enabled.");

        var suffix = Guid.NewGuid().ToString("N");
        var tenant = new Tenant("Geofence Alert Tenant", "GA" + suffix[..10].ToUpperInvariant());
        var branch = new Branch(tenant.Id, "Alert Branch", "AB" + suffix[..8], "UTC");
        var employee = new Employee(tenant.Id, branch.Id, "A" + suffix[..8].ToUpperInvariant(),
            "Alert", "Employee", $"alert-{suffix}@example.test", "000");
        var fence = new Geofence(tenant.Id, branch.Id, 11, 76, 100, 50);
        var key = new string('A', 64);
        var observedAt = DateTimeOffset.UtcNow;
        var alertId = Guid.NewGuid();
        var setupOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(setupConnection).Options;
        var appOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(appConnection).Options;

        try
        {
            await using (var setupDb = new AppDbContext(setupOptions))
            {
                setupDb.Tenants.Add(tenant);
                await setupDb.SaveChangesAsync();
                setupDb.Branches.Add(branch);
                await setupDb.SaveChangesAsync();
                setupDb.Employees.Add(employee);
                await setupDb.SaveChangesAsync();
                setupDb.Geofences.Add(fence);
                await setupDb.SaveChangesAsync();
            }

            await using var appDb = new AppDbContext(appOptions);
            await using var transaction = await appDb.Database.BeginTransactionAsync();
            await appDb.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.tenant_id', {tenant.Id.ToString("D")}, true)");

            async Task<int> InsertAsync(Guid id) => await appDb.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO geofence_alerts
                    (id, tenant_id, branch_id, geofence_id, employee_id, deduplication_key,
                     observed_at, distance_outside_meters, status, created_at, updated_at, version)
                VALUES
                    ({id}, {tenant.Id}, {branch.Id}, {fence.Id}, {employee.Id}, {key},
                     {observedAt}, 50, 'Open', {observedAt}, {observedAt}, 1)
                ON CONFLICT (tenant_id, deduplication_key) DO NOTHING");

            Assert.Equal(1, await InsertAsync(alertId));
            Assert.Equal(0, await InsertAsync(Guid.NewGuid()));
            Assert.Equal(1, await appDb.GeofenceAlerts.CountAsync(x => x.TenantId == tenant.Id));
            await transaction.RollbackAsync();
        }
        finally
        {
            await using var cleanupDb = new AppDbContext(setupOptions);
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM geofence_alerts WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM geofences WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM employees WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM branches WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM tenants WHERE id = {tenant.Id}");
        }
    }
}
