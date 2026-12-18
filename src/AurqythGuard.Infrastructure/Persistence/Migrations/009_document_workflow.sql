CREATE TABLE IF NOT EXISTS document_templates (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    code varchar(64) NOT NULL,
    title varchar(200) NOT NULL,
    version_number integer NOT NULL CHECK (version_number > 0),
    content text NOT NULL CHECK (length(content) BETWEEN 1 AND 100000),
    retention_days integer NOT NULL CHECK (retention_days BETWEEN 1 AND 36500),
    requires_signature boolean NOT NULL DEFAULT false,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT uq_document_templates_tenant_code_version UNIQUE (tenant_id, code, version_number)
);

CREATE TABLE IF NOT EXISTS employee_document_assignments (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE RESTRICT,
    template_id uuid NOT NULL REFERENCES document_templates(id) ON DELETE RESTRICT,
    template_code varchar(64) NOT NULL,
    title varchar(200) NOT NULL,
    template_version integer NOT NULL,
    content_snapshot text NOT NULL,
    requires_signature boolean NOT NULL,
    assigned_at timestamptz NOT NULL,
    due_at timestamptz NULL,
    retention_until timestamptz NOT NULL,
    state varchar(24) NOT NULL CHECK (state IN ('Assigned','Acknowledged','Archived')),
    acknowledged_at timestamptz NULL,
    acknowledged_by_user_id uuid NULL REFERENCES users(id) ON DELETE RESTRICT,
    signatory_name varchar(160) NULL,
    signature_evidence_hash varchar(64) NULL,
    acknowledgement_text varchar(1000) NULL,
    archived_at timestamptz NULL,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    CONSTRAINT ck_document_assignment_acknowledgement CHECK (
        (state <> 'Acknowledged' AND acknowledged_at IS NULL AND acknowledged_by_user_id IS NULL AND signature_evidence_hash IS NULL)
        OR (state = 'Acknowledged' AND acknowledged_at IS NOT NULL AND acknowledged_by_user_id IS NOT NULL AND signature_evidence_hash IS NOT NULL)
        OR state = 'Archived'
    )
);

CREATE INDEX IF NOT EXISTS ix_document_templates_tenant_active ON document_templates(tenant_id, is_active, code);
CREATE INDEX IF NOT EXISTS ix_document_assignments_tenant_employee_state ON employee_document_assignments(tenant_id, employee_id, state, assigned_at DESC);
CREATE INDEX IF NOT EXISTS ix_document_assignments_retention ON employee_document_assignments(tenant_id, retention_until) WHERE state <> 'Archived';

-- Add document permissions to already-bootstrapped tenants and their owner roles.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM tenants) THEN
        INSERT INTO permissions (id, created_at, updated_at, version, code, description)
        VALUES
            (gen_random_uuid(), now(), now(), 1, 'documents.read', 'Read document templates and employee document assignments.'),
            (gen_random_uuid(), now(), now(), 1, 'documents.manage', 'Manage document templates, assignments and retention.')
        ON CONFLICT (code) DO NOTHING;

        INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
        SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
        FROM roles AS role
        JOIN permissions AS permission ON permission.code IN ('documents.read', 'documents.manage')
        WHERE role.normalized_name = 'OWNER'
        ON CONFLICT (role_id, permission_id) DO NOTHING;
    END IF;
END $$;
