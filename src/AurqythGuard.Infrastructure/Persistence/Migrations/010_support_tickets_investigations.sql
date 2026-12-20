CREATE TABLE IF NOT EXISTS support_tickets (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    requester_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    requester_employee_id uuid NULL REFERENCES employees(id) ON DELETE RESTRICT,
    assigned_to_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    subject varchar(180) NOT NULL,
    description varchar(5000) NOT NULL,
    category varchar(64) NOT NULL,
    priority varchar(16) NOT NULL CHECK (priority IN ('Low','Normal','High','Urgent')),
    status varchar(24) NOT NULL CHECK (status IN ('Open','InProgress','Resolved','Reopened','Closed')),
    resolved_at timestamptz NULL,
    closed_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS support_ticket_messages (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    ticket_id uuid NOT NULL REFERENCES support_tickets(id) ON DELETE RESTRICT,
    author_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    body varchar(5000) NOT NULL,
    is_internal boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS support_investigations (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    ticket_id uuid NOT NULL REFERENCES support_tickets(id) ON DELETE RESTRICT,
    opened_by_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    title varchar(180) NOT NULL,
    summary varchar(5000) NOT NULL,
    status varchar(24) NOT NULL CHECK (status IN ('Open','InProgress','Closed')),
    closed_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS support_investigation_entries (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    investigation_id uuid NOT NULL REFERENCES support_investigations(id) ON DELETE RESTRICT,
    author_user_id uuid NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    entry_type varchar(16) NOT NULL CHECK (entry_type IN ('Note','Evidence','Finding')),
    body varchar(5000) NOT NULL,
    evidence_reference varchar(512) NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT ck_support_evidence_reference CHECK (entry_type <> 'Evidence' OR evidence_reference LIKE 'storage://%')
);
CREATE INDEX IF NOT EXISTS ix_support_tickets_tenant_status_updated ON support_tickets(tenant_id,status,updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_support_tickets_tenant_requester ON support_tickets(tenant_id,requester_user_id,created_at DESC);
CREATE INDEX IF NOT EXISTS ix_support_tickets_tenant_branch_priority ON support_tickets(tenant_id,branch_id,priority);
CREATE INDEX IF NOT EXISTS ix_support_messages_tenant_ticket_created ON support_ticket_messages(tenant_id,ticket_id,created_at);
CREATE INDEX IF NOT EXISTS ix_support_investigations_tenant_status_updated ON support_investigations(tenant_id,status,updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_support_investigations_tenant_ticket ON support_investigations(tenant_id,ticket_id);
CREATE INDEX IF NOT EXISTS ix_support_investigation_entries_tenant_investigation_created ON support_investigation_entries(tenant_id,investigation_id,created_at);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM tenants) THEN
        INSERT INTO permissions (id, created_at, updated_at, version, code, description)
        VALUES
            (gen_random_uuid(), now(), now(), 1, 'support.read', 'Read tenant support tickets and conversations.'),
            (gen_random_uuid(), now(), now(), 1, 'support.manage', 'Manage ticket assignments, priorities, messages and status.'),
            (gen_random_uuid(), now(), now(), 1, 'support.investigate', 'Create and manage support investigations and evidence metadata.')
        ON CONFLICT (code) DO NOTHING;

        INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
        SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
        FROM roles AS role
        JOIN permissions AS permission ON permission.code IN ('support.read','support.manage','support.investigate')
        WHERE role.normalized_name = 'OWNER'
        ON CONFLICT (role_id, permission_id) DO NOTHING;
    END IF;
END $$;
