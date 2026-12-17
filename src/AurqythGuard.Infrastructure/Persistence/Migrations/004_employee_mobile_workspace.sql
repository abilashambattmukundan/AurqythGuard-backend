-- Additive employee mobile workspace records. Employee identity is always derived from the authenticated session.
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
