-- Additive migration for tenant-scoped work-mode policies.
CREATE TABLE IF NOT EXISTS work_mode_policies (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL,
    tenant_id uuid NOT NULL REFERENCES tenants(id),
    branch_id uuid NULL REFERENCES branches(id),
    employee_id uuid NULL REFERENCES employees(id),
    mode varchar(16) NOT NULL CHECK (mode IN ('OnSite', 'Remote', 'Hybrid')),
    remote_days_per_week integer NOT NULL CHECK (remote_days_per_week BETWEEN 0 AND 7),
    effective_from date NOT NULL,
    effective_to date NULL,
    reason varchar(1000) NOT NULL,
    created_by uuid NOT NULL REFERENCES users(id),
    CHECK (effective_to IS NULL OR effective_to >= effective_from),
    CHECK ((mode = 'OnSite' AND remote_days_per_week = 0)
        OR (mode = 'Remote' AND remote_days_per_week = 7)
        OR (mode = 'Hybrid' AND remote_days_per_week BETWEEN 1 AND 6))
);
CREATE INDEX IF NOT EXISTS ix_work_mode_policies_tenant_effective
    ON work_mode_policies(tenant_id, effective_from, effective_to);
CREATE INDEX IF NOT EXISTS ix_work_mode_policies_tenant_employee
    ON work_mode_policies(tenant_id, employee_id);
