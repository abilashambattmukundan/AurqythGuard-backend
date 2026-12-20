CREATE TABLE IF NOT EXISTS notification_inbox (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    outbox_id uuid NULL REFERENCES notification_outbox(id) ON DELETE RESTRICT,
    category varchar(64) NOT NULL,
    title varchar(160) NOT NULL,
    body varchar(1000) NOT NULL,
    read_at timestamptz NULL,
    archived_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_notification_inbox_outbox ON notification_inbox(outbox_id) WHERE outbox_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_notification_inbox_user_feed
    ON notification_inbox(tenant_id,user_id,archived_at,created_at DESC);
CREATE INDEX IF NOT EXISTS ix_notification_inbox_unread
    ON notification_inbox(tenant_id,user_id,created_at DESC)
    WHERE read_at IS NULL AND archived_at IS NULL;

CREATE TABLE IF NOT EXISTS notification_delivery_receipts (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    outbox_id uuid NOT NULL UNIQUE REFERENCES notification_outbox(id) ON DELETE RESTRICT,
    user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    channel varchar(40) NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Pending','Processing','Accepted','Delivered','Failed')),
    attempt_count integer NOT NULL DEFAULT 0 CHECK (attempt_count >= 0),
    last_attempt_at timestamptz NULL,
    delivered_at timestamptz NULL,
    last_error varchar(2000) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS ix_notification_receipts_tenant_status_attempt
    ON notification_delivery_receipts(tenant_id,status,last_attempt_at DESC);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM tenants) THEN
        INSERT INTO permissions (id, created_at, updated_at, version, code, description)
        VALUES
            (gen_random_uuid(), now(), now(), 1, 'notifications.read', 'Read and manage the current user notification inbox.'),
            (gen_random_uuid(), now(), now(), 1, 'notifications.manage', 'Read tenant notification delivery receipts.')
        ON CONFLICT (code) DO NOTHING;

        INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
        SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
        FROM roles AS role
        JOIN permissions AS permission ON permission.code IN ('notifications.read','notifications.manage')
        WHERE role.normalized_name = 'OWNER'
        ON CONFLICT (role_id, permission_id) DO NOTHING;
    END IF;
END $$;
