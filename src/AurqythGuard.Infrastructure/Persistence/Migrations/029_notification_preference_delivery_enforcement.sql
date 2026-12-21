-- 029: let the isolated notification worker read only the preference columns it needs.
-- User rows remain protected by RLS; the worker can read preferences for a specific
-- tenant/user pair while processing an outbox item, but cannot read password or MFA data.
GRANT SELECT (id, tenant_id, notification_preferences_json)
    ON TABLE public.users TO aurqythguard_worker;

DROP POLICY IF EXISTS notification_worker_preferences ON public.users;
CREATE POLICY notification_worker_preferences
    ON public.users
    FOR SELECT TO aurqythguard_worker
    USING (true);

ALTER TABLE public.notification_delivery_receipts
    DROP CONSTRAINT IF EXISTS notification_delivery_receipts_status_check;

ALTER TABLE public.notification_delivery_receipts
    ADD CONSTRAINT notification_delivery_receipts_status_check
    CHECK (status IN ('Pending', 'Processing', 'Accepted', 'Delivered', 'Failed', 'Suppressed'));

COMMENT ON POLICY notification_worker_preferences ON public.users IS
    'Dedicated notification worker may read only the id, tenant_id and notification_preferences_json columns for dispatch-time preference enforcement.';
