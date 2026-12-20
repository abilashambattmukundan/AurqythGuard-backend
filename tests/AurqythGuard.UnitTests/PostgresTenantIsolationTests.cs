using Npgsql;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.UnitTests;

public sealed class PostgresTenantIsolationTests
{
    [Fact]
    public async Task App_role_can_only_read_and_write_rows_for_its_current_tenant()
    {
        var appConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnectionString))
            return;

        var setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        Assert.False(string.IsNullOrWhiteSpace(setupConnectionString),
            "ConnectionStrings__TestSetup is required when PostgreSQL integration tests are enabled.");

        var suffix = Guid.NewGuid().ToString("N");
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();

        try
        {
            await using (var setup = new NpgsqlConnection(setupConnectionString))
            {
                await setup.OpenAsync();
                await using var command = new NpgsqlCommand("""
                    INSERT INTO tenants (id, created_at, updated_at, version, name, code, is_active)
                    VALUES
                      (@tenant_a, now(), now(), 1, 'RLS Tenant A', @code_a, true),
                      (@tenant_b, now(), now(), 1, 'RLS Tenant B', @code_b, true);

                    INSERT INTO branches
                      (id, created_at, updated_at, version, tenant_id, name, code, time_zone_id, is_active)
                    VALUES
                      (@branch_a, now(), now(), 1, @tenant_a, 'RLS Branch A', 'A', 'UTC', true),
                      (@branch_b, now(), now(), 1, @tenant_b, 'RLS Branch B', 'B', 'UTC', true);
                    """, setup);
                command.Parameters.AddWithValue("tenant_a", tenantA);
                command.Parameters.AddWithValue("tenant_b", tenantB);
                command.Parameters.AddWithValue("branch_a", branchA);
                command.Parameters.AddWithValue("branch_b", branchB);
                command.Parameters.AddWithValue("code_a", "RA" + suffix[..10]);
                command.Parameters.AddWithValue("code_b", "RB" + suffix[..10]);
                await command.ExecuteNonQueryAsync();
            }

            await using var app = new NpgsqlConnection(appConnectionString);
            await app.OpenAsync();

            // Without a tenant GUC, the application role must see neither tenant's branch.
            await using (var noContext = new NpgsqlCommand(
                "SELECT count(*) FROM public.branches WHERE id IN (@branch_a, @branch_b)", app))
            {
                noContext.Parameters.AddWithValue("branch_a", branchA);
                noContext.Parameters.AddWithValue("branch_b", branchB);
                Assert.Equal(0L, (long)(await noContext.ExecuteScalarAsync())!);
            }

            await using var transaction = await app.BeginTransactionAsync();
            await using (var setTenant = new NpgsqlCommand(
                "SELECT set_config('app.tenant_id', @tenant_id, true)", app, transaction))
            {
                setTenant.Parameters.AddWithValue("tenant_id", tenantA.ToString("D"));
                await setTenant.ExecuteScalarAsync();
            }

            await using (var ownRead = new NpgsqlCommand(
                "SELECT count(*) FROM public.branches WHERE id = @branch_id", app, transaction))
            {
                ownRead.Parameters.AddWithValue("branch_id", branchA);
                Assert.Equal(1L, (long)(await ownRead.ExecuteScalarAsync())!);
            }

            await using (var crossTenantRead = new NpgsqlCommand(
                "SELECT count(*) FROM public.branches WHERE id = @branch_id", app, transaction))
            {
                crossTenantRead.Parameters.AddWithValue("branch_id", branchB);
                Assert.Equal(0L, (long)(await crossTenantRead.ExecuteScalarAsync())!);
            }

            await using (var crossTenantUpdate = new NpgsqlCommand(
                "UPDATE public.branches SET name = 'Tampered' WHERE id = @branch_id", app, transaction))
            {
                crossTenantUpdate.Parameters.AddWithValue("branch_id", branchB);
                Assert.Equal(0, await crossTenantUpdate.ExecuteNonQueryAsync());
            }

            await using (var crossTenantInsert = new NpgsqlCommand("""
                INSERT INTO public.branches
                  (id, created_at, updated_at, version, tenant_id, name, code, time_zone_id, is_active)
                VALUES
                  (@id, now(), now(), 1, @tenant_id, 'Forbidden Branch', 'FORBIDDEN', 'UTC', true)
                """, app, transaction))
            {
                crossTenantInsert.Parameters.AddWithValue("id", Guid.NewGuid());
                crossTenantInsert.Parameters.AddWithValue("tenant_id", tenantB);
                var exception = await Assert.ThrowsAsync<PostgresException>(
                    () => crossTenantInsert.ExecuteNonQueryAsync());
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
            }

            await transaction.RollbackAsync();
        }
        finally
        {
            await using var cleanup = new NpgsqlConnection(setupConnectionString);
            await cleanup.OpenAsync();
            await using var command = new NpgsqlCommand("""
                DELETE FROM public.branches WHERE id IN (@branch_a, @branch_b);
                DELETE FROM public.tenants WHERE id IN (@tenant_a, @tenant_b);
                """, cleanup);
            command.Parameters.AddWithValue("branch_a", branchA);
            command.Parameters.AddWithValue("branch_b", branchB);
            command.Parameters.AddWithValue("tenant_a", tenantA);
            command.Parameters.AddWithValue("tenant_b", tenantB);
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Runtime_roles_cannot_access_tables_outside_their_granted_scope()
    {
        var appConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnectionString))
            return;

        var workerConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__NotificationWorker");
        var platformConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Platform");
        Assert.False(string.IsNullOrWhiteSpace(workerConnectionString));
        Assert.False(string.IsNullOrWhiteSpace(platformConnectionString));

        await AssertTableAccessDenied(appConnectionString, "public.platform_audit_entries");
        await AssertTableAccessDenied(workerConnectionString!, "public.employees");
        await AssertTableAccessDenied(platformConnectionString!, "public.attendance_records");
    }


    [Fact]
    public async Task Tenant_session_does_not_leak_when_a_pooled_connection_is_reused_by_a_new_scope()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var pooled = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = true,
            MinPoolSize = 0,
            MaxPoolSize = 1,
            ApplicationName = "AurqythGuard-TenantPoolIsolation-" + Guid.NewGuid().ToString("N")
        }.ConnectionString;

        try
        {
            var firstTenant = new TenantContext();
            var firstOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(pooled)
                .AddInterceptors(new TenantSessionInterceptor(firstTenant))
                .Options;

            await using (var firstScope = new AppDbContext(firstOptions))
            {
                await firstTenant.ApplyAsync(firstScope, Guid.NewGuid(), CancellationToken.None);
                var installed = await firstScope.Database
                    .SqlQuery<string>($"SELECT current_setting('app.tenant_id', true) AS \"Value\"")
                    .SingleAsync();
                Assert.Equal(firstTenant.TenantId!.Value.ToString("D"), installed);
            }

            // A fresh request scope has no tenant. On the next pool checkout the
            // interceptor must overwrite any previous session value with empty.
            var secondTenant = new TenantContext();
            var secondOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(pooled)
                .AddInterceptors(new TenantSessionInterceptor(secondTenant))
                .Options;

            await using var secondScope = new AppDbContext(secondOptions);
            var cleared = await secondScope.Database
                .SqlQuery<string>($"SELECT current_setting('app.tenant_id', true) AS \"Value\"")
                .SingleAsync();
            Assert.Equal(string.Empty, cleared);
        }
        finally
        {
            await using var poolConnection = new NpgsqlConnection(pooled);
            NpgsqlConnection.ClearPool(poolConnection);
        }
    }

    private static async Task AssertTableAccessDenied(string connectionString, string tableName)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT * FROM {tableName} LIMIT 0", connection);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }
}
