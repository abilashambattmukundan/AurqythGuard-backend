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
