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
        await AssertTableAccessDenied(appConnectionString, "public.billing_payments");
        await AssertTableAccessDenied(appConnectionString, "public.razorpay_payment_orders");
        await AssertTableAccessDenied(appConnectionString, "public.razorpay_webhook_events");
        await AssertTableAccessDenied(workerConnectionString!, "public.employees");
        await AssertTableAccessDenied(workerConnectionString!, "public.razorpay_webhook_events");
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

    [Fact]
    public async Task Runtime_database_roles_are_non_privileged_and_have_no_role_memberships()
    {
        var setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if (string.IsNullOrWhiteSpace(setupConnectionString))
            return;

        await using var connection = new NpgsqlConnection(setupConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand("""
            SELECT r.rolname, r.rolcanlogin, r.rolsuper, r.rolinherit,
                   r.rolcreatedb, r.rolcreaterole, r.rolbypassrls,
                   EXISTS (
                       SELECT 1 FROM pg_catalog.pg_auth_members m
                       WHERE m.member = r.oid
                   ) AS has_parent_role
            FROM pg_catalog.pg_roles r
            WHERE r.rolname IN (
                'aurqythguard_app',
                'aurqythguard_worker',
                'aurqythguard_platform'
            )
            ORDER BY r.rolname;
            """, connection);

        await using var reader = await command.ExecuteReaderAsync();
        var roles = new Dictionary<string, (bool CanLogin, bool Superuser, bool Inherit,
            bool CreateDb, bool CreateRole, bool BypassRls, bool HasParentRole)>();
        while (await reader.ReadAsync())
        {
            roles.Add(reader.GetString(0), (
                reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3),
                reader.GetBoolean(4), reader.GetBoolean(5), reader.GetBoolean(6),
                reader.GetBoolean(7)));
        }

        Assert.Equal(3, roles.Count);
        foreach (var roleName in new[] { "aurqythguard_app", "aurqythguard_worker", "aurqythguard_platform" })
        {
            Assert.True(roles.TryGetValue(roleName, out var role), $"Missing runtime role {roleName}.");
            Assert.True(role.CanLogin, $"{roleName} must be LOGIN.");
            Assert.False(role.Superuser, $"{roleName} must not be SUPERUSER.");
            Assert.False(role.Inherit, $"{roleName} must be NOINHERIT.");
            Assert.False(role.CreateDb, $"{roleName} must be NOCREATEDB.");
            Assert.False(role.CreateRole, $"{roleName} must be NOCREATEROLE.");
            Assert.False(role.BypassRls, $"{roleName} must be NOBYPASSRLS.");
            Assert.False(role.HasParentRole, $"{roleName} must not inherit membership in another role.");
        }
    }


    [Fact]
    public async Task Runtime_roles_have_no_unexpected_public_table_or_sequence_privileges()
    {
        var setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if (string.IsNullOrWhiteSpace(setupConnectionString))
            return;

        await using var connection = new NpgsqlConnection(setupConnectionString);
        await connection.OpenAsync();

        await using (var command = new NpgsqlCommand("""
            SELECT role_name, relation_name
            FROM (
                SELECT roles.role_name, c.relname AS relation_name,
                       EXISTS (
                           SELECT 1
                           FROM pg_catalog.pg_attribute a
                           WHERE a.attrelid = c.oid
                             AND a.attname = 'tenant_id'
                             AND NOT a.attisdropped
                       ) AS is_tenant_table
                FROM (VALUES
                    ('aurqythguard_app'),
                    ('aurqythguard_worker'),
                    ('aurqythguard_platform')
                ) AS roles(role_name)
                CROSS JOIN pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public'
                  AND c.relkind IN ('r', 'p')
                  AND (
                      has_table_privilege(roles.role_name, c.oid, 'SELECT')
                      OR has_table_privilege(roles.role_name, c.oid, 'INSERT')
                      OR has_table_privilege(roles.role_name, c.oid, 'UPDATE')
                      OR has_table_privilege(roles.role_name, c.oid, 'DELETE')
                      OR has_table_privilege(roles.role_name, c.oid, 'TRUNCATE')
                      OR has_table_privilege(roles.role_name, c.oid, 'REFERENCES')
                      OR has_table_privilege(roles.role_name, c.oid, 'TRIGGER')
                  )
            ) privileges
            WHERE NOT (
                (role_name = 'aurqythguard_app' AND
                    (is_tenant_table OR relation_name IN (
                        'tenants', 'role_permissions', 'permissions', 'subscription_plans'
                    )))
                OR
                (role_name = 'aurqythguard_worker' AND
                    relation_name IN (
                        'notification_outbox',
                        'notification_delivery_receipts',
                        'notification_inbox',
                        'employee_documents'
                    ))
                OR
                (role_name = 'aurqythguard_platform' AND
                    relation_name IN (
                        'tenant_subscriptions', 'branches', 'employees', 'users',
                        'roles', 'employee_employment_events', 'user_roles',
                        'role_permissions', 'tenants', 'permissions',
                        'subscription_plans', 'platform_audit_entries', 'tenant_onboarding_applications',
                        'support_tickets', 'support_ticket_messages', 'billing_invoices', 'billing_payments', 'razorpay_payment_orders', 'razorpay_webhook_events'
                    ))
            )
            ORDER BY role_name, relation_name;
            """, connection))
        {
            await using var reader = await command.ExecuteReaderAsync();
            var unexpected = new List<string>();
            while (await reader.ReadAsync())
                unexpected.Add($"{reader.GetString(0)}: public.{reader.GetString(1)}");

            Assert.Empty(unexpected);
        }

        await using (var command = new NpgsqlCommand("""
            SELECT has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'SELECT')
                       AND has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'DELETE'),
                   has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'INSERT')
                       OR has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'UPDATE')
                       OR has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'TRUNCATE')
                       OR has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'REFERENCES')
                       OR has_table_privilege('aurqythguard_worker', 'public.employee_documents', 'TRIGGER');
            """, connection))
        {
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.True(reader.GetBoolean(0), "Document retention worker requires SELECT and DELETE only.");
            Assert.False(reader.GetBoolean(1), "Document retention worker must not insert, update, truncate or alter document rows.");
        }

        await using (var command = new NpgsqlCommand("""
            SELECT r.rolname, s.relname
            FROM (VALUES
                ('aurqythguard_app'),
                ('aurqythguard_worker'),
                ('aurqythguard_platform')
            ) AS r(rolname)
            CROSS JOIN pg_catalog.pg_class s
            JOIN pg_catalog.pg_namespace n ON n.oid = s.relnamespace
            WHERE n.nspname = 'public'
              AND s.relkind = 'S'
              AND (
                  has_sequence_privilege(r.rolname, s.oid, 'USAGE')
                  OR has_sequence_privilege(r.rolname, s.oid, 'SELECT')
                  OR has_sequence_privilege(r.rolname, s.oid, 'UPDATE')
              );
            """, connection))
        {
            await using var reader = await command.ExecuteReaderAsync();
            var unexpected = new List<string>();
            while (await reader.ReadAsync())
                unexpected.Add($"{reader.GetString(0)}: public.{reader.GetString(1)}");

            Assert.Empty(unexpected);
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
