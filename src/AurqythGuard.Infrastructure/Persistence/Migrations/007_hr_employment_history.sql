CREATE TABLE IF NOT EXISTS employee_employment_events (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    employee_id uuid NOT NULL REFERENCES employees(id),
    event_type varchar(32) NOT NULL,
    effective_date date NOT NULL,
    reason varchar(1000) NOT NULL,
    performed_by_user_id uuid NOT NULL REFERENCES users(id),
    CONSTRAINT ck_employee_employment_events_type
        CHECK (event_type IN ('Hired', 'Reinstated', 'Suspended', 'Terminated'))
);

CREATE INDEX IF NOT EXISTS ix_employee_employment_events_scope_date
    ON employee_employment_events (tenant_id, employee_id, effective_date DESC, created_at DESC);

-- Seed HR permissions only when this is an already-bootstrapped database.
-- Fresh databases are bootstrapped by the API, which creates the complete permission catalogue.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM tenants) THEN
        INSERT INTO permissions (id, created_at, updated_at, version, code, description)
        VALUES
            (gen_random_uuid(), now(), now(), 1, 'hr.read', 'Read employee HR profiles and employment history.'),
            (gen_random_uuid(), now(), now(), 1, 'hr.manage', 'Manage employee employment lifecycle.')
        ON CONFLICT (code) DO NOTHING;

        INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
        SELECT gen_random_uuid(), now(), now(), 1, role.id, permission.id
        FROM roles AS role
        JOIN permissions AS permission ON permission.code IN ('hr.read', 'hr.manage')
        WHERE role.normalized_name = 'OWNER'
        ON CONFLICT (role_id, permission_id) DO NOTHING;
    END IF;
END $$;
