-- 020: isolate the cross-tenant notification dispatcher.
-- Run after provisioning aurqythguard_app and aurqythguard_worker as separate
-- LOGIN, non-owner, non-superuser, NOBYPASSRLS roles. The worker role must not be
-- granted to the API role. This migration deliberately does not create logins
-- or manage passwords; credentials are provisioned by deployment automation.

DO $$
DECLARE
    app_role record;
    worker_role record;
    table_name text;
    table_owner text;
BEGIN
    SELECT rolname, rolsuper, rolbypassrls, rolcreatedb, rolcreaterole
      INTO app_role
      FROM pg_roles WHERE rolname = 'aurqythguard_app';

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Required runtime role aurqythguard_app does not exist.';
    END IF;
    IF app_role.rolsuper OR app_role.rolbypassrls OR app_role.rolcreatedb OR app_role.rolcreaterole THEN
        RAISE EXCEPTION 'aurqythguard_app must be NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE.';
    END IF;

    SELECT rolname, rolcanlogin, rolsuper, rolbypassrls, rolcreatedb, rolcreaterole, rolinherit
      INTO worker_role
      FROM pg_roles WHERE rolname = 'aurqythguard_worker';

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Provision aurqythguard_worker as a separate LOGIN NOBYPASSRLS role before applying migration 020.';
    END IF;
    IF NOT worker_role.rolcanlogin OR worker_role.rolsuper OR worker_role.rolbypassrls OR worker_role.rolcreatedb OR worker_role.rolcreaterole OR worker_role.rolinherit THEN
        RAISE EXCEPTION 'aurqythguard_worker must be LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOINHERIT.';
    END IF;

    IF pg_has_role('aurqythguard_app', 'aurqythguard_worker', 'MEMBER') THEN
        RAISE EXCEPTION 'aurqythguard_app must not be a member of aurqythguard_worker.';
    END IF;

    FOREACH table_name IN ARRAY ARRAY['notification_outbox', 'notification_delivery_receipts', 'notification_inbox']
    LOOP
        SELECT r.rolname INTO table_owner
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_roles r ON r.oid = c.relowner
        WHERE n.nspname = 'public' AND c.relname = table_name AND c.relkind = 'r';

        IF table_owner IS NULL THEN
            RAISE EXCEPTION 'Required notification table public.% does not exist.', table_name;
        END IF;
        IF table_owner IN ('aurqythguard_app', 'aurqythguard_worker') THEN
            RAISE EXCEPTION 'Runtime roles must not own notification table public.%', table_name;
        END IF;
    END LOOP;
END $$;

GRANT USAGE ON SCHEMA public TO aurqythguard_app, aurqythguard_worker;

-- API operations remain tenant-scoped by the request GUC.
GRANT SELECT, INSERT, UPDATE, DELETE
    ON TABLE public.notification_outbox,
              public.notification_delivery_receipts,
              public.notification_inbox
    TO aurqythguard_app;

-- Exact worker operations: claim/update outbox rows; create/update receipts;
-- read for idempotency and insert inbox items. No DELETE or unrelated tables.
GRANT SELECT, UPDATE ON TABLE public.notification_outbox TO aurqythguard_worker;
GRANT SELECT, INSERT, UPDATE ON TABLE public.notification_delivery_receipts TO aurqythguard_worker;
GRANT SELECT, INSERT ON TABLE public.notification_inbox TO aurqythguard_worker;

ALTER TABLE public.notification_outbox ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.notification_delivery_receipts ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.notification_inbox ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS notification_outbox_tenant_scope ON public.notification_outbox;
CREATE POLICY notification_outbox_tenant_scope
    ON public.notification_outbox
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

DROP POLICY IF EXISTS notification_receipts_tenant_scope ON public.notification_delivery_receipts;
CREATE POLICY notification_receipts_tenant_scope
    ON public.notification_delivery_receipts
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

DROP POLICY IF EXISTS notification_inbox_tenant_scope ON public.notification_inbox;
CREATE POLICY notification_inbox_tenant_scope
    ON public.notification_inbox
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

-- This is the only cross-tenant policy. It applies only to the dedicated
-- worker role and only to these three notification tables.
DROP POLICY IF EXISTS notification_outbox_worker_access ON public.notification_outbox;
CREATE POLICY notification_outbox_worker_access
    ON public.notification_outbox
    FOR ALL TO aurqythguard_worker
    USING (true)
    WITH CHECK (true);

DROP POLICY IF EXISTS notification_receipts_worker_access ON public.notification_delivery_receipts;
CREATE POLICY notification_receipts_worker_access
    ON public.notification_delivery_receipts
    FOR ALL TO aurqythguard_worker
    USING (true)
    WITH CHECK (true);

DROP POLICY IF EXISTS notification_inbox_worker_access ON public.notification_inbox;
CREATE POLICY notification_inbox_worker_access
    ON public.notification_inbox
    FOR ALL TO aurqythguard_worker
    USING (true)
    WITH CHECK (true);

COMMENT ON POLICY notification_outbox_tenant_scope ON public.notification_outbox IS
    'API role can access rows only for the tenant installed in app.tenant_id.';
COMMENT ON POLICY notification_receipts_tenant_scope ON public.notification_delivery_receipts IS
    'API role can access rows only for the tenant installed in app.tenant_id.';
COMMENT ON POLICY notification_inbox_tenant_scope ON public.notification_inbox IS
    'API role can access rows only for the tenant installed in app.tenant_id.';
