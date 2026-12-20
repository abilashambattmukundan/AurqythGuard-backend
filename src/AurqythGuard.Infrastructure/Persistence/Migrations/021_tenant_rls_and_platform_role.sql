-- 021: complete tenant RLS and isolate platform administration.
-- Apply as the schema owner after provisioning aurqythguard_platform as a separate
-- NOINHERIT, NOBYPASSRLS login. Never grant this role to the tenant API or worker.

DO $$
DECLARE
    app_role record;
    worker_role record;
    platform_role record;
    table_record record;
    global_table_name text;
    global_table_owner text;
    tenant_table_count integer;
BEGIN
    SELECT * INTO app_role FROM pg_roles WHERE rolname = 'aurqythguard_app';
    IF NOT FOUND THEN RAISE EXCEPTION 'Required role aurqythguard_app does not exist.'; END IF;
    IF NOT app_role.rolcanlogin OR app_role.rolsuper OR app_role.rolbypassrls OR app_role.rolcreatedb OR app_role.rolcreaterole OR app_role.rolinherit THEN
        RAISE EXCEPTION 'aurqythguard_app must be LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT.';
    END IF;

    SELECT * INTO worker_role FROM pg_roles WHERE rolname = 'aurqythguard_worker';
    IF NOT FOUND THEN RAISE EXCEPTION 'Required role aurqythguard_worker does not exist.'; END IF;
    IF worker_role.rolsuper OR worker_role.rolbypassrls OR worker_role.rolcreatedb OR worker_role.rolcreaterole OR worker_role.rolinherit THEN
        RAISE EXCEPTION 'aurqythguard_worker must be NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT.';
    END IF;

    SELECT * INTO platform_role FROM pg_roles WHERE rolname = 'aurqythguard_platform';
    IF NOT FOUND THEN RAISE EXCEPTION 'Provision aurqythguard_platform as a separate NOINHERIT NOBYPASSRLS role before applying migration 021.'; END IF;
    IF platform_role.rolsuper OR platform_role.rolbypassrls OR platform_role.rolcreatedb OR platform_role.rolcreaterole OR platform_role.rolinherit OR NOT platform_role.rolcanlogin THEN
        RAISE EXCEPTION 'aurqythguard_platform must be LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT.';
    END IF;

    IF pg_has_role('aurqythguard_app', 'aurqythguard_platform', 'MEMBER')
       OR pg_has_role('aurqythguard_worker', 'aurqythguard_platform', 'MEMBER')
       OR pg_has_role('aurqythguard_platform', 'aurqythguard_app', 'MEMBER')
       OR pg_has_role('aurqythguard_platform', 'aurqythguard_worker', 'MEMBER')
       OR pg_has_role('aurqythguard_app', 'aurqythguard_worker', 'MEMBER')
       OR pg_has_role('aurqythguard_worker', 'aurqythguard_app', 'MEMBER') THEN
        RAISE EXCEPTION 'API, worker and platform roles must not be members of one another.';
    END IF;

    -- A runtime login must not inherit privileges from any other database role.
    -- NOINHERIT alone is not enough protection against accidental SET ROLE paths.
    IF EXISTS (
        SELECT 1
        FROM pg_auth_members membership
        WHERE membership.member IN (
            app_role.oid,
            worker_role.oid,
            platform_role.oid
        )
    ) THEN
        RAISE EXCEPTION 'Runtime roles must not be members of any other PostgreSQL role.';
    END IF;

    SELECT count(*) INTO tenant_table_count
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
    WHERE n.nspname = 'public' AND c.relkind = 'r';

    IF tenant_table_count <> 48 THEN
        RAISE EXCEPTION 'Expected 48 public tables with tenant_id, found %. Review schema before applying RLS.', tenant_table_count;
    END IF;

    FOR table_record IN
        SELECT c.relname, pg_get_userbyid(c.relowner) AS owner_name,
               format_type(a.atttypid, a.atttypmod) AS tenant_id_type
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
        WHERE n.nspname = 'public' AND c.relkind = 'r'
    LOOP
        IF table_record.owner_name IN ('aurqythguard_app', 'aurqythguard_worker', 'aurqythguard_platform') THEN
            RAISE EXCEPTION 'Runtime role must not own public.%', table_record.relname;
        END IF;
        IF table_record.tenant_id_type <> 'uuid' THEN
            RAISE EXCEPTION 'public.%.tenant_id must be uuid, found %.', table_record.relname, table_record.tenant_id_type;
        END IF;
    END LOOP;

    FOREACH global_table_name IN ARRAY ARRAY['tenants', 'role_permissions', 'platform_audit_entries']
    LOOP
        SELECT pg_get_userbyid(c.relowner) INTO global_table_owner
        FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relname = global_table_name AND c.relkind = 'r';

        IF global_table_owner IS NULL THEN
            RAISE EXCEPTION 'Required global table public.% does not exist.', global_table_name;
        END IF;
        IF global_table_owner IN ('aurqythguard_app', 'aurqythguard_worker', 'aurqythguard_platform') THEN
            RAISE EXCEPTION 'Runtime role must not own public.%', global_table_name;
        END IF;
    END LOOP;
END $$;

GRANT USAGE ON SCHEMA public TO aurqythguard_app, aurqythguard_platform;

-- Every direct tenant_id table is protected by the same fail-closed tenant predicate.
DO $$
DECLARE
    table_name text;
BEGIN
    FOR table_name IN
        SELECT c.relname
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
        WHERE n.nspname = 'public' AND c.relkind = 'r'
        ORDER BY c.relname
    LOOP
        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.%I TO aurqythguard_app', table_name);
        EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', table_name);
        EXECUTE format('DROP POLICY IF EXISTS tenant_scope_app ON public.%I', table_name);
        EXECUTE format(
            'CREATE POLICY tenant_scope_app ON public.%I FOR ALL TO aurqythguard_app USING (tenant_id = NULLIF(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting(''app.tenant_id'', true), '''')::uuid)',
            table_name
        );

        -- Platform administration is limited to the tenant tables its handlers require.
        IF table_name IN ('tenant_subscriptions', 'branches', 'employees', 'users',
                          'roles', 'employee_employment_events', 'user_roles') THEN
            EXECUTE format('DROP POLICY IF EXISTS platform_scope_all ON public.%I', table_name);
            EXECUTE format(
                'CREATE POLICY platform_scope_all ON public.%I FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true)',
                table_name
            );
            IF table_name = 'tenant_subscriptions' THEN
                EXECUTE format('GRANT SELECT, INSERT, UPDATE ON TABLE public.%I TO aurqythguard_platform', table_name);
            ELSIF table_name IN ('users', 'roles', 'employee_employment_events', 'user_roles') THEN
                -- EF may request the client-generated primary key via INSERT RETURNING;
                -- grant SELECT on that column only, not on sensitive row contents.
                EXECUTE format('GRANT SELECT (id), INSERT ON TABLE public.%I TO aurqythguard_platform', table_name);
            ELSE
                EXECUTE format('GRANT SELECT, INSERT ON TABLE public.%I TO aurqythguard_platform', table_name);
            END IF;
        END IF;
    END LOOP;
END $$;

-- role_permissions has no tenant_id. Its owning role determines the tenant;
-- the roles table itself is protected by the tenant RLS policy above.
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.role_permissions TO aurqythguard_app;
GRANT SELECT (id), INSERT ON TABLE public.role_permissions TO aurqythguard_platform;
ALTER TABLE public.role_permissions ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS role_permissions_tenant_scope ON public.role_permissions;
CREATE POLICY role_permissions_tenant_scope ON public.role_permissions
    FOR ALL TO aurqythguard_app
    USING (EXISTS (
        SELECT 1 FROM public.roles r
        WHERE r.id = role_permissions.role_id
          AND r.tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
    ))
    WITH CHECK (EXISTS (
        SELECT 1 FROM public.roles r
        WHERE r.id = role_permissions.role_id
          AND r.tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
    ));
DROP POLICY IF EXISTS role_permissions_platform_scope ON public.role_permissions;
CREATE POLICY role_permissions_platform_scope ON public.role_permissions
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

-- tenants has no tenant_id; its primary key is the tenant scope.
GRANT SELECT ON TABLE public.tenants TO aurqythguard_app;
GRANT SELECT, INSERT ON TABLE public.tenants TO aurqythguard_platform;
ALTER TABLE public.tenants ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenants_tenant_scope ON public.tenants;
CREATE POLICY tenants_tenant_scope ON public.tenants
    FOR ALL TO aurqythguard_app
    USING (id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
DROP POLICY IF EXISTS tenants_platform_scope ON public.tenants;
CREATE POLICY tenants_platform_scope ON public.tenants
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

-- Global catalogues are read-only to tenant API requests.
GRANT SELECT ON TABLE public.permissions, public.subscription_plans TO aurqythguard_app;
GRANT SELECT, INSERT ON TABLE public.permissions TO aurqythguard_platform;
GRANT SELECT, INSERT, UPDATE ON TABLE public.subscription_plans TO aurqythguard_platform;

-- Platform audit is available only through the separately credentialed platform context.
GRANT SELECT, INSERT ON TABLE public.platform_audit_entries TO aurqythguard_platform;
REVOKE ALL ON TABLE public.platform_audit_entries FROM aurqythguard_app, aurqythguard_worker;
ALTER TABLE public.platform_audit_entries ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS platform_audit_platform_scope ON public.platform_audit_entries;
CREATE POLICY platform_audit_platform_scope ON public.platform_audit_entries
    FOR ALL TO aurqythguard_platform USING (true) WITH CHECK (true);

-- Resolve a tenant code before tenant-scoped access without exposing the global tenant directory.
CREATE OR REPLACE FUNCTION public.app_resolve_tenant_code(p_tenant_code text)
RETURNS uuid
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $$
    SELECT id
    FROM public.tenants
    WHERE code = upper(btrim(p_tenant_code))
      AND is_active
    LIMIT 1
$$;
REVOKE ALL ON FUNCTION public.app_resolve_tenant_code(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.app_resolve_tenant_code(text) TO aurqythguard_app;

-- Platform tenant provisioning needs only a yes/no Entra identity collision check,
-- not read access to tenant user records or password/security columns.
CREATE OR REPLACE FUNCTION public.app_platform_entra_identity_exists(p_entra_tenant_id text, p_object_id text)
RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $platform_fn$
    SELECT EXISTS (
        SELECT 1 FROM public.users
        WHERE entra_tenant_id = p_entra_tenant_id
          AND entra_object_id = p_object_id
    )
$platform_fn$;
REVOKE ALL ON FUNCTION public.app_platform_entra_identity_exists(text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.app_platform_entra_identity_exists(text, text) TO aurqythguard_platform;

COMMENT ON POLICY tenant_scope_app ON public.users IS
    'Tenant API access is restricted to the validated app.tenant_id set for the request.';
COMMENT ON POLICY tenants_tenant_scope ON public.tenants IS
    'Tenant API can read its own tenant row only after tenant code resolution.';
COMMENT ON POLICY platform_scope_all ON public.users IS
    'Only the separately credentialed platform context may perform cross-tenant administration.';
