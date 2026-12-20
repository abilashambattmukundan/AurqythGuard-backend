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
}
