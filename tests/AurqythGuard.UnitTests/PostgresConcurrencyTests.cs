using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.UnitTests;

public sealed class PostgresConcurrencyTests
{
    [Fact]
    public async Task PasswordResetToken_ConcurrentConsumptionAllowsOnlyOneWriter()
    {
        var appConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnection))
            return;

        var setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        Assert.False(string.IsNullOrWhiteSpace(setupConnection),
            "ConnectionStrings__TestSetup is required when PostgreSQL integration tests are enabled.");

        var suffix = Guid.NewGuid().ToString("N");
        var email = $"concurrency-{suffix}@example.test";

        var tenant = new Tenant("Concurrency Tenant", "CT" + suffix[..10].ToUpperInvariant());
        var branch = new Branch(tenant.Id, "Concurrency Branch", "CB" + suffix[..8], "UTC");
        var employee = new Employee(
            tenant.Id, branch.Id, "C" + suffix[..8].ToUpperInvariant(),
            "Test", "User", email, "000");
        var user = new User(tenant.Id, employee.Id, email, "test-hash", "Concurrency Test");
        var token = new PasswordResetToken(
            tenant.Id, user.Id, suffix, DateTimeOffset.UtcNow.AddMinutes(10));

        var setupOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(setupConnection)
            .Options;

        var appOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(appConnection)
            .Options;

        try
        {
            // Fixture creation is performed only through the dedicated test setup login.
            await using (var setupDb = new AppDbContext(setupOptions))
            {
                setupDb.Tenants.Add(tenant);
                await setupDb.SaveChangesAsync();

                setupDb.Branches.Add(branch);
                await setupDb.SaveChangesAsync();

                setupDb.Employees.Add(employee);
                await setupDb.SaveChangesAsync();

                setupDb.Users.Add(user);
                await setupDb.SaveChangesAsync();

                setupDb.PasswordResetTokens.Add(token);
                await setupDb.SaveChangesAsync();
            }

            // Each writer has an independent physical connection and transaction.
            await using var firstDb = new AppDbContext(appOptions);
            await using var secondDb = new AppDbContext(appOptions);

            await using var firstTransaction = await firstDb.Database.BeginTransactionAsync();
            await using var secondTransaction = await secondDb.Database.BeginTransactionAsync();

            await firstDb.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.tenant_id', {tenant.Id.ToString("D")}, true)");

            await secondDb.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('app.tenant_id', {tenant.Id.ToString("D")}, true)");

            var firstCopy = await firstDb.PasswordResetTokens
                .SingleAsync(x => x.Id == token.Id);

            var secondCopy = await secondDb.PasswordResetTokens
                .SingleAsync(x => x.Id == token.Id);

            var now = DateTimeOffset.UtcNow;

            Assert.True(firstCopy.Consume(now));
            await firstDb.SaveChangesAsync();
            await firstTransaction.CommitAsync();

            Assert.True(secondCopy.Consume(now));

            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => secondDb.SaveChangesAsync());

            await secondTransaction.RollbackAsync();
        }
        finally
        {
            // Remove only this test's uniquely identified fixture.
            await using var cleanupDb = new AppDbContext(setupOptions);
            await using var cleanupTransaction =
                await cleanupDb.Database.BeginTransactionAsync();

            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM password_reset_tokens WHERE tenant_id = {tenant.Id}");

            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM users WHERE tenant_id = {tenant.Id}");

            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM employees WHERE tenant_id = {tenant.Id}");

            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM branches WHERE tenant_id = {tenant.Id}");

            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM tenants WHERE id = {tenant.Id}");

            await cleanupTransaction.CommitAsync();
        }
    }

    [Fact]
    public async Task RefreshSession_ConcurrentRevocationIsAtomicAndIdempotent()
    {
        var appConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnection))
            return;

        var setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        Assert.False(string.IsNullOrWhiteSpace(setupConnection),
            "ConnectionStrings__TestSetup is required when PostgreSQL integration tests are enabled.");

        var suffix = Guid.NewGuid().ToString("N");
        var email = $"session-{suffix}@example.test";
        var tenant = new Tenant("Session Tenant", "ST" + suffix[..10].ToUpperInvariant());
        var branch = new Branch(tenant.Id, "Session Branch", "SB" + suffix[..8], "UTC");
        var employee = new Employee(tenant.Id, branch.Id, "S" + suffix[..8].ToUpperInvariant(),
            "Session", "User", email, "000");
        var user = new User(tenant.Id, employee.Id, email, "test-hash", "Session User");
        var token = new RefreshToken(tenant.Id, user.Id, new string('D', 64),
            DateTimeOffset.UtcNow.AddDays(7), "device-session", "integration-test-agent", "192.0.2.50");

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
                setupDb.Users.Add(user);
                await setupDb.SaveChangesAsync();
                setupDb.RefreshTokens.Add(token);
                await setupDb.SaveChangesAsync();
            }

            async Task<int> RevokeAsync()
            {
                await using var db = new AppDbContext(appOptions);
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT set_config('app.tenant_id', {tenant.Id.ToString("D")}, true)");
                var now = DateTimeOffset.UtcNow;
                var affected = await db.RefreshTokens
                    .Where(x => x.Id == token.Id && x.TenantId == tenant.Id &&
                        x.UserId == user.Id && x.RevokedAt == null)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.RevokedAt, now)
                        .SetProperty(x => x.ReplacedByTokenHash, (string?)null)
                        .SetProperty(x => x.UpdatedAt, now)
                        .SetProperty(x => x.Version, x => x.Version + 1));
                await transaction.CommitAsync();
                return affected;
            }

            var results = await Task.WhenAll(RevokeAsync(), RevokeAsync());
            Assert.Equal(1, results.Sum());

            await using var verifyDb = new AppDbContext(setupOptions);
            var persisted = await verifyDb.RefreshTokens.SingleAsync(x => x.Id == token.Id);
            Assert.NotNull(persisted.RevokedAt);
            Assert.Equal(2, persisted.Version);
        }
        finally
        {
            await using var cleanupDb = new AppDbContext(setupOptions);
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM refresh_tokens WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM users WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM employees WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM branches WHERE tenant_id = {tenant.Id}");
            await cleanupDb.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM tenants WHERE id = {tenant.Id}");
        }
    }

}
