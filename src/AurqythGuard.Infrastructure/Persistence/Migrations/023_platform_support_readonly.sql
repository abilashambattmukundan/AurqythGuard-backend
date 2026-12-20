-- 023: expose tenant support tickets to the separately credentialed platform role.
-- Read-only by design. Internal tenant notes and investigation evidence remain inaccessible.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'aurqythguard_platform') THEN
        RAISE EXCEPTION 'Required role aurqythguard_platform does not exist.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relname = 'support_tickets'
          AND c.relkind = 'r' AND c.relrowsecurity
    ) THEN
        RAISE EXCEPTION 'public.support_tickets must exist with row-level security enabled.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relname = 'support_ticket_messages'
          AND c.relkind = 'r' AND c.relrowsecurity
    ) THEN
        RAISE EXCEPTION 'public.support_ticket_messages must exist with row-level security enabled.';
    END IF;
END $$;

GRANT SELECT ON TABLE public.support_tickets, public.support_ticket_messages TO aurqythguard_platform;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER
    ON TABLE public.support_tickets, public.support_ticket_messages FROM aurqythguard_platform;

DROP POLICY IF EXISTS platform_support_ticket_read ON public.support_tickets;
CREATE POLICY platform_support_ticket_read ON public.support_tickets
    FOR SELECT TO aurqythguard_platform USING (true);

DROP POLICY IF EXISTS platform_support_message_read ON public.support_ticket_messages;
CREATE POLICY platform_support_message_read ON public.support_ticket_messages
    FOR SELECT TO aurqythguard_platform USING (true);

COMMENT ON POLICY platform_support_ticket_read ON public.support_tickets IS
    'Platform administrators may read tenant support tickets through the separately credentialed, Entra-authorized platform API.';
COMMENT ON POLICY platform_support_message_read ON public.support_ticket_messages IS
    'Platform administrators may read ticket messages; API projections exclude tenant-internal messages.';
