-- 028: versioned, tenant- and branch-scoped salary structures.

-- Make the new capability assignable and preserve access for roles that already manage payroll.
INSERT INTO permissions (id, created_at, updated_at, version, code, description)
VALUES (gen_random_uuid(), now(), now(), 1, 'payroll.structure.manage',
        'Create, view and deactivate branch and employee salary structures.')
ON CONFLICT (code) DO NOTHING;

INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
SELECT gen_random_uuid(), now(), now(), 1, rp.role_id, p_new.id
FROM role_permissions rp
JOIN permissions p_old ON p_old.id = rp.permission_id AND p_old.code = 'payroll.manage'
JOIN permissions p_new ON p_new.code = 'payroll.structure.manage'
ON CONFLICT (role_id, permission_id) DO NOTHING;

CREATE TABLE IF NOT EXISTS payroll_salary_structures (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    employee_id uuid NULL REFERENCES employees(id) ON DELETE RESTRICT,
    name varchar(120) NOT NULL,
    monthly_basic numeric(18,2) NOT NULL CHECK (monthly_basic >= 0),
    currency varchar(3) NOT NULL CHECK (currency ~ '^[A-Z]{3}$'),
    effective_from date NOT NULL,
    effective_to date NULL,
    components_json jsonb NOT NULL DEFAULT '[]'::jsonb CHECK (jsonb_typeof(components_json) = 'array'),
    created_by uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    CONSTRAINT ck_payroll_salary_structure_dates CHECK (effective_to IS NULL OR effective_to >= effective_from)
);
CREATE INDEX IF NOT EXISTS ix_payroll_salary_structures_lookup
    ON payroll_salary_structures(tenant_id, branch_id, employee_id, effective_from DESC)
    WHERE is_active = true;
CREATE INDEX IF NOT EXISTS ix_payroll_salary_structures_active
    ON payroll_salary_structures(tenant_id, branch_id, is_active);
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE payroll_salary_structures TO aurqythguard_app;
ALTER TABLE payroll_salary_structures ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope_app ON payroll_salary_structures;
CREATE POLICY tenant_scope_app ON payroll_salary_structures
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
