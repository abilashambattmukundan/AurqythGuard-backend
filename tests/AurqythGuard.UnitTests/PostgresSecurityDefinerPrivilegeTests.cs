using Npgsql;

namespace AurqythGuard.UnitTests;

public sealed class PostgresSecurityDefinerPrivilegeTests
{
    [Fact]
    public async Task Security_definer_functions_are_not_public_and_are_granted_only_to_intended_runtime_roles()
    {
        var setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if (string.IsNullOrWhiteSpace(setupConnectionString))
            return;

        await using var connection = new NpgsqlConnection(setupConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand("""
            SELECT p.proname,
                   pg_get_function_identity_arguments(p.oid) AS identity_arguments,
                   pg_get_userbyid(p.proowner) AS owner_name,
                   COALESCE(p.proconfig, ARRAY[]::text[]) AS function_config,
                   EXISTS (
                       SELECT 1
                       FROM pg_catalog.aclexplode(
                           COALESCE(p.proacl, pg_catalog.acldefault('f', p.proowner))
                       ) acl
                       WHERE acl.grantee = 0
                         AND acl.privilege_type = 'EXECUTE'
                   ) AS public_execute,
                   has_function_privilege('aurqythguard_app', p.oid, 'EXECUTE') AS app_execute,
                   has_function_privilege('aurqythguard_worker', p.oid, 'EXECUTE') AS worker_execute,
                   has_function_privilege('aurqythguard_platform', p.oid, 'EXECUTE') AS platform_execute
            FROM pg_catalog.pg_proc p
            JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
              AND p.prosecdef
            ORDER BY p.proname, identity_arguments;
            """, connection);

        await using var reader = await command.ExecuteReaderAsync();
        var expected = new Dictionary<string, (bool App, bool Worker, bool Platform)>(StringComparer.Ordinal)
        {
            ["app_resolve_tenant_code(p_tenant_code text)"] = (true, false, false),
            ["app_resolve_refresh_tenant(p_token_hash text)"] = (true, false, false),
            ["app_resolve_customer_refresh_tenant(p_token_hash text)"] = (true, false, false),
            ["app_resolve_invitation_tenant(p_token_hash text)"] = (true, false, false),
            ["app_resolve_password_reset_tenant(p_token_hash text)"] = (true, false, false),
            ["app_resolve_customer_challenge_tenant(p_challenge_id uuid, p_method text)"] = (true, false, false),
            ["app_resolve_entra_tenant(p_entra_tenant_id text, p_object_id text)"] = (true, false, false),
            ["app_platform_entra_identity_exists(p_entra_tenant_id text, p_object_id text)"] = (false, false, true)
        };
        var found = new HashSet<string>(StringComparer.Ordinal);

        while (await reader.ReadAsync())
        {
            var functionName = reader.GetString(0);
            var identityArguments = reader.GetString(1);
            var signature = $"{functionName}({identityArguments})";
            var owner = reader.GetString(2);
            var config = reader.GetFieldValue<string[]>(3);
            var publicExecute = reader.GetBoolean(4);
            var appExecute = reader.GetBoolean(5);
            var workerExecute = reader.GetBoolean(6);
            var platformExecute = reader.GetBoolean(7);

            Assert.True(expected.TryGetValue(signature, out var allowed),
                $"Unexpected SECURITY DEFINER function found: public.{signature}");
            Assert.True(found.Add(signature), $"Duplicate SECURITY DEFINER signature: {signature}");
            Assert.DoesNotContain(owner, new[]
            {
                "aurqythguard_app", "aurqythguard_worker", "aurqythguard_platform"
            });
            Assert.False(publicExecute, $"PUBLIC must not execute public.{signature}.");
            Assert.Equal(allowed.App, appExecute);
            Assert.Equal(allowed.Worker, workerExecute);
            Assert.Equal(allowed.Platform, platformExecute);
            Assert.Contains("search_path=pg_catalog, public", config);
        }

        Assert.Equal(expected.Count, found.Count);
        Assert.True(expected.Keys.All(found.Contains),
            "One or more expected tenant-resolution SECURITY DEFINER functions are missing.");
    }

    [Fact]
    public async Task Platform_role_has_no_select_privilege_on_sensitive_columns_of_limited_insert_tables()
    {
        var setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if (string.IsNullOrWhiteSpace(setupConnectionString))
            return;

        await using var connection = new NpgsqlConnection(setupConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand("""
            SELECT c.relname, a.attname
            FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
            WHERE n.nspname = 'public'
              AND c.relname IN ('users', 'roles', 'employee_employment_events', 'user_roles', 'role_permissions')
              AND a.attnum > 0
              AND NOT a.attisdropped
              AND a.attname <> 'id'
              AND has_column_privilege('aurqythguard_platform', c.oid, a.attnum, 'SELECT')
            ORDER BY c.relname, a.attnum;
            """, connection);

        await using var reader = await command.ExecuteReaderAsync();
        var unexpected = new List<string>();
        while (await reader.ReadAsync())
            unexpected.Add($"public.{reader.GetString(0)}.{reader.GetString(1)}");

        Assert.Empty(unexpected);
    }

}
