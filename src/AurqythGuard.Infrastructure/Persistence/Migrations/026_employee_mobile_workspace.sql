-- 026: tenant-scoped employee mobile workspace records.
CREATE TABLE IF NOT EXISTS employee_workspace_items (
 id uuid PRIMARY KEY,
 created_at timestamptz NOT NULL,
 updated_at timestamptz NOT NULL,
 version bigint NOT NULL DEFAULT 1,
 tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
 employee_id uuid NOT NULL REFERENCES employees(id) ON DELETE CASCADE,
 branch_id uuid REFERENCES branches(id) ON DELETE SET NULL,
 category varchar(48) NOT NULL,
 title varchar(180) NOT NULL,
 description varchar(4000) NOT NULL DEFAULT '',
 payload_json jsonb NOT NULL DEFAULT '{}'::jsonb,
 status varchar(24) NOT NULL DEFAULT 'Submitted',
 completed_at timestamptz NULL,
 CONSTRAINT ck_employee_workspace_status CHECK (status IN ('Submitted','Assigned','InProgress','Acknowledged','Completed','Cancelled'))
);
CREATE INDEX IF NOT EXISTS ix_employee_workspace_employee_category_created
 ON employee_workspace_items(tenant_id,employee_id,category,created_at DESC);
CREATE INDEX IF NOT EXISTS ix_employee_workspace_branch_category
 ON employee_workspace_items(tenant_id,branch_id,category);
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE employee_workspace_items TO aurqythguard_app;
ALTER TABLE employee_workspace_items ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_scope_app ON employee_workspace_items;
CREATE POLICY tenant_scope_app ON employee_workspace_items
 FOR ALL TO aurqythguard_app
 USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
 WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
