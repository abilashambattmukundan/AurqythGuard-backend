-- 029: tenant- and branch-scoped statutory payroll deduction configuration.
INSERT INTO permissions (id, created_at, updated_at, version, code, description)
VALUES (gen_random_uuid(), now(), now(), 1, 'payroll.tax.manage',
        'Create, view and deactivate effective statutory payroll deduction configurations.')
ON CONFLICT (code) DO NOTHING;

INSERT INTO role_permissions (id, created_at, updated_at, version, role_id, permission_id)
SELECT gen_random_uuid(), now(), now(), 1, rp.role_id, p_new.id
FROM role_permissions rp
JOIN permissions p_old ON p_old.id = rp.permission_id AND p_old.code = 'payroll.manage'
JOIN permissions p_new ON p_new.code = 'payroll.tax.manage'
ON CONFLICT (role_id, permission_id) DO NOTHING;

CREATE TABLE IF NOT EXISTS payroll_tax_configurations (
    id uuid PRIMARY KEY,
    created_at timestamptz NOT NULL,
    updated_at timestamptz NOT NULL,
    version bigint NOT NULL DEFAULT 1,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    branch_id uuid NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
    name varchar(120) NOT NULL,
    effective_from date NOT NULL,
    effective_to date NULL,
    components_json jsonb NOT NULL CHECK (jsonb_typeof(components_json) = 'array'),
    created_by uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    CONSTRAINT ck_payroll_tax_configuration_dates CHECK (effective_to IS NULL OR effective_to >= effective_from)
);
CREATE INDEX IF NOT EXISTS ix_payroll_tax_configurations_lookup
    ON payroll_tax_configurations(tenant_id, branch_id, effective_from DESC)
    WHERE is_active = true;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE payroll_tax_configurations TO aurqythguard_app;
ALTER TABLE payroll_tax_configurations ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope_app ON payroll_tax_configurations;
CREATE POLICY tenant_scope_app ON payroll_tax_configurations
    FOR ALL TO aurqythguard_app
    USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
